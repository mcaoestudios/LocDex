#if FLOW_TEST
using System.IO;
using System.Net.Http;
using System.Text.Json;
namespace LocDex;
public partial class Shell
{
    static async Task<int> CheckBasaltReleaseInstall(string source){
        using var http=new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LocDex-test");
        using var release=JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{BasaltRepo}/releases/latest"));
        var update=ReadBasaltRelease(release.RootElement,new Version(0,0))!;
        if(ReadBasaltRelease(release.RootElement,update.Version)!=null)return 1;
        var temp=Directory.CreateTempSubdirectory("LocDex-release-test-");
        try{
            var old=Directory.CreateDirectory(Path.Combine(temp.FullName,"Basalt","0.0")).FullName;
            const string name="profile.json";
            var saved=new EngineProfile{Program=Path.Combine(old,"basalt.exe"),Config=Path.Combine(old,name)};
            File.Copy(source,saved.Config);
            byte[] original=File.ReadAllBytes(saved.Config);
            var sample=System.Text.Encoding.UTF8.GetBytes("""{"models":[{"alias":"same","model":"pack","control-vector-scaled":"vector.gguf:1.0","control-vector-layer-range":[4,44],"cvec-mode":"project"}]}""");
            var migrated=MigrateBasaltVectors(sample,saved.Config,new Version(0,12,0));
            using(var parsed=JsonDocument.Parse(migrated)){
                var m=parsed.RootElement.GetProperty("models")[0];
                var a=m.GetProperty("adapter");
                if(m.GetProperty("alias").GetString()!="same" || a.GetProperty("mode").GetString()!="project" ||
                    a.GetProperty("scale").GetDouble()!=1 || a.GetProperty("layers")[0].GetInt32()!=4 ||
                    a.GetProperty("layers")[1].GetInt32()!=44 || a.GetProperty("decode-only").GetBoolean() ||
                    a.GetProperty("file").GetString()!=Path.Combine(old,"vector.gguf") ||
                    m.TryGetProperty("cvec-mode",out _))throw new Exception("Vector behavior mapping failed.");
            }
            if(!migrated.SequenceEqual(MigrateBasaltVectors(migrated,saved.Config,new Version(0,12,0))))
                throw new Exception("Migration is not idempotent.");
            Console.WriteLine("PASS alias, vector path, scale, layers, project mode, prompt application and repeated migration");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));
            try{
                await StageBasalt(update with{Digest=new string('0',64)},saved,name,timeout.Token);
                throw new Exception("Bad digest was accepted.");
            }catch(InvalidDataException ex) when(ex.Message.Contains("SHA-256")){
                Console.WriteLine("PASS bad digest rejected");
            }
            string parent=Directory.GetParent(old)!.FullName;
            if(Directory.EnumerateDirectories(parent).Count()!=1)throw new Exception("Failed download left files.");
            try{
                await StageBasalt(update,saved,name,timeout.Token);
                string config=Path.Combine(parent,update.Version.ToString(),name);
                if(!MigrateBasaltVectors(original,saved.Config,update.Version).SequenceEqual(File.ReadAllBytes(config)))throw new Exception("Profile copy changed.");
                Console.WriteLine("PASS official archive installed side by side");
            }catch(InvalidDataException ex) when(ex.Message.Contains("setup failed")){
                if(Directory.EnumerateDirectories(parent).Count()!=1)throw;
                Console.WriteLine("PASS failed setup removed its version folder. "+ex.Message);
                return 2;
            }
            if(!original.SequenceEqual(File.ReadAllBytes(saved.Config)))throw new Exception("Original profile changed.");
            return 0;
        }finally{temp.Delete(true);}
    }
}
#endif
