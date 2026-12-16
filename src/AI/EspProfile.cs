using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LocDex;

// Standard engines load vectors at startup. Keep the user's approved profile intact.
internal sealed class EspProfile : IDisposable
{
    const string Source="https://raw.githubusercontent.com/cxfcxf/qwen4-35b-cvec/main/vectors/qwen4-35b-cvec.gguf";
    const string Digest="EBA9E50324261B8769AC177C40E49F6AF7C00C817F61D5835FF956F59F30C515";
    const int Size=214304;
    const string FileName="qwen4-35b-cvec.gguf";
    readonly string path;
    readonly FileStream profile;
    readonly FileStream vector;
    internal EngineProfile Launch {get;}

    internal static bool Matches(string name)=>Regex.IsMatch(name,@"(?:^|[/\\])Qwen4[-_]35B[-_]A3B(?:$|[._-])",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    internal static bool Verified(byte[] bytes)=>bytes.Length==Size && Convert.ToHexString(SHA256.HashData(bytes))==Digest;
    internal static string VectorPath(string home)=>AppPaths.Child(home,"Projections",FileName);

    internal static async Task Fetch(string home,CancellationToken ct)
    {
        var file=VectorPath(home);
        AppPaths.CheckParents(file);
        if(File.Exists(file)){
            if(new FileInfo(file).Length!=Size || !Verified(await File.ReadAllBytesAsync(file,ct)))
                throw new InvalidDataException("The cached Qwen4 projection failed verification. Remove the damaged file and try again.");
            return;
        }
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
            Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=Size};
        var bytes=await client.GetByteArrayAsync(Source,ct);
        if(!Verified(bytes))throw new InvalidDataException("The Qwen4 projection did not match its published SHA-256. Nothing was loaded.");
        var dir=Directory.CreateDirectory(Path.GetDirectoryName(file)!).FullName;
        AppPaths.CheckParents(file);
        var tmp=AppPaths.Child(dir,Guid.NewGuid().ToString("N")+".tmp");
        var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try{
            using(output)output.Write(bytes);
            File.Move(tmp,file);
        }
        finally{File.Delete(tmp);}
    }

    static bool VectorFlag(string value)=>value.TrimStart('-').Replace('_','-').StartsWith("control-vector",StringComparison.OrdinalIgnoreCase)
        || value.TrimStart('-').StartsWith("cvec",StringComparison.OrdinalIgnoreCase);

    internal static byte[] Build(string backend,byte[] original,IEnumerable<string> models,string file)
    {
        if(JsonNode.Parse(original) is not JsonObject root)throw new InvalidDataException("Invalid server profile.");
        var wanted=models.ToHashSet(StringComparer.Ordinal);
        if(wanted.Count==0 || wanted.Any(m=>!Matches(m)) || file.Contains(','))
            throw new InvalidDataException("This projection needs a Qwen4-35B-A3B model and a path without commas.");
        const string conflict="The selected profile already configures a control vector. Manage that projection in the backend.";
        if(backend=="Basalt"){
            if(root["models"] is not JsonArray catalog)throw new InvalidDataException("Missing Basalt model list.");
            if(root["engine"] is JsonObject shared && shared.Any(p=>VectorFlag(p.Key)))throw new InvalidDataException(conflict);
            foreach(string name in wanted){
                var entries=catalog.OfType<JsonObject>().Where(m=>
                    (m["alias"]?.GetValue<string>()??Path.GetFileNameWithoutExtension(m["model"]?.GetValue<string>()))==name).ToList();
                if(entries.Count!=1 || !Matches(Path.GetFileName(entries[0]["model"]?.GetValue<string>()??"")))
                    throw new InvalidDataException("The active model must match a unique Qwen4-35B-A3B entry in your Basalt profile.");
                var entry=entries[0];
                if(entry.Any(p=>VectorFlag(p.Key)))throw new InvalidDataException(conflict);
                entry["control-vector-scaled"]=file+":1.0";
                entry["control-vector-layer-range"]=new JsonArray(8,33);
                entry["cvec-mode"]="project";
            }
        }else if(backend=="Strata"){
            if(root["args"] is not JsonArray args)throw new InvalidDataException("Missing Strata model arguments.");
            if(wanted.Count!=1 || root["model_name"]?.GetValue<string>()!=wanted.Single() ||
                !args.Any(a=>Matches(a?.ToString()??"")))
                throw new InvalidDataException("Select a matching Qwen4-35B-A3B Strata profile with a model name and model path.");
            if(args.Any(a=>VectorFlag(a?.ToString()??"")) || root["sampling"]?["experimental_speed_projection"]!=null)
                throw new InvalidDataException(conflict);
            foreach(string arg in new[]{"--control-vector-scaled",file+":1.0","--control-vector-layer-range","8","33","--cvec-mode","project"})args.Add(arg);
        }else throw new InvalidDataException("Unknown backend.");
        return JsonSerializer.SerializeToUtf8Bytes(root);
    }

    internal EspProfile(EngineProfile source,byte[] generated,string file)
    {
        AppPaths.CheckParents(source.Config);
        AppPaths.CheckParents(file);
        // Sibling location preserves the backend's relative paths. Excluded from profile discovery.
        path=AppPaths.Child(Path.GetDirectoryName(source.Config)!,".locdex-esp-"+Guid.NewGuid().ToString("N")+".json");
        vector=File.OpenRead(file);
        try{
            if(vector.Length!=Size || Convert.ToHexString(SHA256.HashData(vector))!=Digest)
                throw new InvalidDataException("Qwen4 projection verification failed. Start AI without ESP.");
            var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            try{
                using(output)output.Write(generated);
                AppPaths.CheckParents(path);
                profile=File.OpenRead(path);
                if(profile.Length!=generated.Length || !SHA256.HashData(profile).SequenceEqual(SHA256.HashData(generated)))
                    throw new InvalidDataException("The launch profile changed. Check the server configuration.");
                Launch=source.Copy();
                Launch.Config=path;
            }catch{profile?.Dispose();File.Delete(path);throw;}
        }catch{vector.Dispose();throw;}
    }

    public void Dispose()
    {
        profile.Dispose();
        vector.Dispose();
        File.Delete(path);
    }
}
