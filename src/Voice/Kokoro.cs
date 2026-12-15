using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace LocDex;

internal sealed class Kokoro : IDisposable
{
    internal static readonly Dictionary<string,string> Voices=new(){
        ["bf_emma"]="Emma · British",["bf_alice"]="Alice · British",
        ["bm_george"]="George · British",["bm_daniel"]="Daniel · British",
        ["af_heart"]="Heart · American",["af_bella"]="Bella · American",
        ["am_michael"]="Michael · American",["am_fenrir"]="Fenrir · American"
    };
    static string Id(string name)=>Voices.ContainsKey(name)?name:"bf_emma";
    internal static string Label(string name)=>Voices[Id(name)];
    static string Asset(string file)=>Path.Combine(AppContext.BaseDirectory,"Assets","Kokoro",file);
    readonly Dictionary<char,long> vocab=new();
    readonly Dictionary<string,string> words=new();
    readonly float[] styles=new float[510*256];
    readonly InferenceSession model;


    internal Kokoro(string name)
    {
        var voice=Id(name);
        var data=File.ReadAllBytes(Asset(voice+".bin"));
        if(data.Length!=styles.Length*4)throw new InvalidDataException("Repair LocDex to restore the Kokoro voice pack.");
        Buffer.BlockCopy(data,0,styles,0,data.Length);
        using var tokenizer=JsonDocument.Parse(File.ReadAllBytes(Asset("tokenizer.json")));
        foreach(var pair in tokenizer.RootElement.GetProperty("model").GetProperty("vocab").EnumerateObject())
            if(pair.Name.Length==1)vocab[pair.Name[0]]=pair.Value.GetInt64();
        var locale=voice[0]=='b'?"gb":"us";
        foreach(var tier in new[]{"silver","gold"}){
            using var dict=JsonDocument.Parse(File.ReadAllBytes(Asset($"{locale}_{tier}.json")));
            foreach(var item in dict.RootElement.EnumerateObject()){
                var value=item.Value;
                if(value.ValueKind==JsonValueKind.Object)
                    value=value.TryGetProperty("DEFAULT",out var pronunciation)?pronunciation:
                        value.EnumerateObject().FirstOrDefault(p=>p.Value.ValueKind==JsonValueKind.String).Value;
                if(value.ValueKind==JsonValueKind.String && value.GetString() is {Length:>0} ipa)words[item.Name]=ipa;
            }
        }
        words["locdex"]=locale=="gb"?"lˈɒkdɛks":"lˈɑkdɛks";
        words["codex"]=locale=="gb"?"kˈQdɛks":"kˈOdɛks";
        words["chatgpt"]="ʧˈæt ʤˌi pˌi tˈi";
        using var options=new SessionOptions{
            IntraOpNumThreads=Math.Clamp(Environment.ProcessorCount/2,1,4),
            InterOpNumThreads=1,ExecutionMode=ExecutionMode.ORT_SEQUENTIAL,
            EnableCpuMemArena=false,EnableMemoryPattern=false
        };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning","0");
        model=new InferenceSession(Asset("model_quantized.onnx"),options);
    }

    static readonly string[] Small="zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen".Split();
    static readonly string[] Tens="zero ten twenty thirty forty fifty sixty seventy eighty ninety".Split();
    static string Number(int n)
    {
        if(n<20)return Small[n];
        if(n<100)return Tens[n/10]+(n%10==0?"":" "+Small[n%10]);
        var (scale,label)=n>=1000000?(1000000," million"):n>=1000?(1000," thousand"):(100," hundred");
        return Number(n/scale)+label+(n%scale==0?"":" "+Number(n%scale));
    }
    string Word(string key)
    {
        if(words.TryGetValue(key,out var exact))return exact;
        if(words.TryGetValue(key.ToLowerInvariant(),out var lower))return lower;
        return string.Join(" ",key.ToUpperInvariant().Select(c=>words.GetValueOrDefault(c.ToString(),"")));
    }
    IEnumerable<long[]> Tokens(string text)
    {
        text=Regex.Replace(text,@"\[([^\]]+)\]\([^)]+\)","$1");
        text=Regex.Replace(text,@"https?://\S+","link").Replace('’','\'').Replace("%"," percent ");
        text=Regex.Replace(text,@"(?<=[0-9])\.(?=[0-9])"," point ");
        text=Regex.Replace(text,@"[0-9]+",m=>m.Length<=9 && m.Value[0]!='0'?Number(int.Parse(m.Value)):
            string.Join(" ",m.Value.Select(c=>Small[c-'0'])));
        List<long> ids=[];
        foreach(Match match in Regex.Matches(text,@"[a-zA-Z]+(?:'[a-zA-Z]+)*|[.,;:!?—…]")){
            bool letter=char.IsLetter(match.Value[0]);
            var ipa=letter?Word(match.Value):match.Value;
            if(ids.Count>0 && ids.Count+ipa.Length>260){yield return ids.ToArray();ids.Clear();}
            if(letter && ids.Count>0)ids.Add(vocab[' ']);
            foreach(var c in ipa){
                if(ids.Count==260){yield return ids.ToArray();ids.Clear();}
                if(vocab.TryGetValue(c,out var id))ids.Add(id);
            }
        }
        if(ids.Count>0)yield return ids.ToArray();
    }
    internal IEnumerable<float[]> Render(string text,CancellationToken token)
    {
        foreach(var ids in Tokens(text)){
            token.ThrowIfCancellationRequested();
            using var run=new RunOptions();
            using var cancel=token.Register(()=>run.Terminate=true);
            var inputs=new[]{
                NamedOnnxValue.CreateFromTensor("input_ids",new DenseTensor<long>((long[])[0,..ids,0],new[]{1,ids.Length+2})),
                NamedOnnxValue.CreateFromTensor("style",new DenseTensor<float>(styles.AsMemory((ids.Length-1)*256,256),new[]{1,256})),
                NamedOnnxValue.CreateFromTensor("speed",new DenseTensor<float>(new float[]{1},new[]{1}))
            };
            using var result=model.Run(inputs,model.OutputMetadata.Keys.ToArray(),run);
            yield return result.First().AsTensor<float>().ToArray();
        }
    }
    public void Dispose()=>model.Dispose();
}
