#if FLOW_TEST
using System.IO;
namespace LocDex;
public partial class Shell
{
    static async Task<int> CheckLocalRecall(){
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(65));
        var ct=cancel.Token;
        var state=await Basalt.Health(ct);
        if(!state.Loaded)return 2;
        const string question="What did we decide about the cooling system for the laptop?";
        const string passage="Choose dual fans and copper heat pipes with a quieter thermal profile.";
        var related=await Basalt.Related(state.Name,question,ct);
        var root=Directory.CreateTempSubdirectory("LocDexSemantic-");
        try{
            string folder=root.CreateSubdirectory("Studio").FullName;
            File.WriteAllText(Path.Combine(folder,"note.txt"),"Studio\nLocDex shared transcript | Codex | test | 50\n\n[0001] You\n"+passage);
            if(SharedHistory.Search(root.FullName,question,ct)!="" || !SharedHistory.Search(root.FullName,question,ct,related).Contains(passage) ||
                !ProjectEvidence.Search([new("Decision","Studio",passage)],question,related).Contains(passage))return 3;
            Console.WriteLine("PASS Local model paraphrase retrieval in transcripts and evidence");
            Turn[] history=[new("Choose the internal codename Orchid.",[]),new("Confirmed Orchid.",[],Model:"fixture"),new("Next step?",[])];
            var gist=await Basalt.Summarise(state.Name,history,2,state.Context,ct);
            if(!gist.Contains("Orchid",StringComparison.OrdinalIgnoreCase))return 4;
            if(await Basalt.Summarise(state.Name,history,2,state.Context,ct)!=gist)return 5;
            Console.WriteLine("PASS Model summary retains a decision");
            async Task<bool> Probe(string word){
                var answer=new System.Text.StringBuilder();
                await Basalt.Chat(state.Name,[new Turn("Return only the word "+word,[])],root.FullName,false,p=>answer.Append(p),ct);
                return answer.ToString().Contains(word,StringComparison.OrdinalIgnoreCase);
            }
            if(!(await Task.WhenAll(Probe("Orchid"),Probe("Daffodil"))).All(p=>p))return 6;
            Console.WriteLine("PASS Concurrent local requests");
            var replies=new System.Text.StringBuilder();
            await Basalt.Chat(state.Name,[new Turn("Inspect the following code for bugs and identify the cause in one sentence. int Divide(int x) => x / 0;",[])],
                root.FullName,false,p=>replies.Append(p),ct,tools:new ProjectTools(root.FullName,"review",r=>Task.FromResult(
                    r.Description.StartsWith("Read applicable project instructions",StringComparison.Ordinal)?ProjectTools.Grant.Manual:ProjectTools.Grant.Denied)).ReadOnlyChild());
            if(!replies.ToString().Contains("zero",StringComparison.OrdinalIgnoreCase))return 8;
            Console.WriteLine("PASS Live reviewer request with restricted tools");
            if(LocalRelease(Path.GetFullPath("installer"))==null)return 7;
            Console.WriteLine("PASS Installer version check");
            return 0;
        }finally{root.Delete(true);}
    }
}
#endif
