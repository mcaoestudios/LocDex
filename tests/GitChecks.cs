#if FLOW_TEST
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace LocDex;
public partial class Shell
{
    sealed class GitHubFixture:HttpMessageHandler{
        internal int Writes;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            var uri=request.RequestUri!;
            if(uri.Host!="api.github.com" || !uri.AbsolutePath.StartsWith("/repos/test/demo/"))throw new IOException("Wrong target");
            string reply="{}";
            if(request.Method==HttpMethod.Get && uri.Query!="")reply="""[{"number":1,"title":"First"},{"number":2,"title":"Second","pull_request":{}}]""";
            else if(request.Method!=HttpMethod.Get){
                using var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                string expected=new[]{"issues","pulls","issues/1/comments","issues/1","issues/1"}[Writes];
                if(uri.AbsolutePath!="/repos/test/demo/"+expected || request.Method!=(Writes<3?HttpMethod.Post:HttpMethod.Patch) ||
                    Writes==1 && json.RootElement.GetProperty("base").GetString()!="main" ||
                    Writes>=3 && json.RootElement.GetProperty("state").GetString()!=(Writes==3?"closed":"open"))throw new IOException("Wrong write");
                Writes++;
                reply="""{"html_url":"fixture"}""";
            }
            return new(System.Net.HttpStatusCode.OK){Content=new StringContent(reply)};
        }
    }
    static async Task<int> GitChecks(){
        var dir=Directory.CreateTempSubdirectory("LocDex-git-check-");
        GitClient.AllowTestFiles=true;
        try{
            var ct=CancellationToken.None;
            var bare=Path.Combine(dir.FullName,"origin.git");
            var root=Path.Combine(dir.FullName,"work");
            var copy=Path.Combine(dir.FullName,"copy");
            const string file="a [bracket].txt";
            Task<string> Run(params string[] args)=>GitClient.Run(root,args);
            Task<string> Commit()=>Run("-c","user.name=Fixture","-c","user.email=test@example.invalid","-c","commit.gpgsign=false","commit","-m","test");
            async Task Sync(string folder,string action)=>await GitClient.Sync(folder,action,"origin","main",bare,await GitClient.Run(folder,["rev-parse","HEAD"]),ct);
            await GitClient.Run(dir.FullName,["init","--bare","-b","main",bare],setup:true);
            await GitClient.Run(dir.FullName,["init","-b","main",root],setup:true);
            File.WriteAllText(Path.Combine(root,file),"first");
            await GitClient.Stage(root,file,false,ct);
            await GitClient.Stage(root,file,true,ct);
            if(await Run("ls-files")!="")throw new IOException("Unstage");
            await GitClient.Stage(root,file,false,ct);
            await Commit();
            await Run("remote","add","origin",bare);
            await Sync(root,"Push");
            await GitClient.Run(dir.FullName,["clone","--no-recurse-submodules","--",bare,copy],setup:true);
            File.WriteAllText(Path.Combine(root,file),"second");
            await GitClient.Stage(root,file,false,ct);
            await GitClient.Stage(root,file,true,ct);
            if(await Run("diff","--cached","--name-only")!="")throw new IOException("Restore");
            await GitClient.Stage(root,file,false,ct);
            await Commit();
            await Sync(root,"Push");
            await Sync(copy,"Fetch");
            await Sync(copy,"Pull");
            if(File.ReadAllText(Path.Combine(copy,file))!="second")throw new IOException("Pull");
            File.WriteAllText(Path.Combine(copy,file),"dirty");
            try{await Sync(copy,"Pull");return 2;}catch(IOException e) when(e.Message.Contains("set aside")){}
            foreach(string url in new[]{"file:///test","https://x:y@github.com/test/demo","--option","https://github.com/test/demo?key=x"})
                try{GitClient.Url(url);return 3;}catch(IOException){}
            var handler=new GitHubFixture();
            using var api=new GitHubClient(handler);
            string repo=GitHubClient.Repository("git@github.com:test/demo.git");
            if((await api.List(repo,false,ct)).Contains("Second") || !(await api.List(repo,true,ct)).Contains("Second"))return 4;
            foreach(var action in new[]{"New issue","Create PR","Comment","Close issue","Reopen issue"})
                if(await api.Submit(repo,action,1,"title","body","feature","main",ct)!="fixture")return 5;
            if(handler.Writes!=5)return 6;
            Console.WriteLine("PASS isolated init, stage/unstage, commits, push, clone, fetch, pull, dirty refusal, URL checks and simulated GitHub requests");
            return 0;
        }finally{
            GitClient.AllowTestFiles=false;
            foreach(var file in dir.EnumerateFiles("*",SearchOption.AllDirectories))file.IsReadOnly=false;
            dir.Delete(true);
        }
    }
}
#endif
