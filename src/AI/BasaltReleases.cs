using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace LocDex;

public partial class Shell
{
    const string BasaltRepo="jesdga95/basalt";
    sealed record BasaltRelease(Version Version,Uri Download,string Digest,long Size);
    BasaltRelease? basaltRelease;
    bool checkingBasaltRelease;
    string basaltReleaseStatus="Check for a Windows release.";

    async Task CheckBasaltRelease(){
        if(checkingBasaltRelease || installing)return;
        var saved=library.Engines.Basalt;
        var current=Baseline(saved);
        if(current==null)return;
        checkingBasaltRelease=true;
        try{
            using var http=new HttpClient(){Timeout=TimeSpan.FromSeconds(15)};
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LocDex");
            using var doc=JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{BasaltRepo}/releases/latest"));
            var release=ReadBasaltRelease(doc.RootElement,current);
            if(!ReferenceEquals(saved,library.Engines.Basalt))return;
            basaltRelease=release;
            if(release!=null)ShowBasaltRelease(release);
            basaltReleaseStatus=release==null?"No newer verified Windows release found.":$"Basalt {release.Version} is available.";
        }catch(Exception ex) when(ex is FormatException or HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException){
            basaltReleaseStatus="Could not check Basalt releases.";
        }finally{
            checkingBasaltRelease=false;
            if(!closing && inSettings && PageTitle.Text=="Models")Page("Models");
        }
    }

    static BasaltRelease? ReadBasaltRelease(JsonElement release,Version current){
        var tag=release.GetProperty("tag_name").GetString();
        if(tag==null || !Version.TryParse(tag.TrimStart('v'),out var version) || tag!="v"+version || version<=current ||
           release.GetProperty("prerelease").GetBoolean() || release.GetProperty("draft").GetBoolean())return null;
        string name=$"basalt-{tag}-windows-x64.zip";
        foreach(var asset in release.GetProperty("assets").EnumerateArray()){
            if(asset.GetProperty("name").GetString()!=name)continue;
            var digest=asset.TryGetProperty("digest",out var hash)?hash.GetString():null;
            var size=asset.GetProperty("size").GetInt64();
            if(digest==null || !digest.StartsWith("sha256:",StringComparison.Ordinal) || digest.Length!=71 ||
                !digest[7..].All(Uri.IsHexDigit) || size is <=0 or >512L*1024*1024)return null;
            return new(version,new($"https://github.com/{BasaltRepo}/releases/download/{tag}/{name}"),digest[7..],size);
        }
        return null;
    }

    static Version? Baseline(EngineProfile p){
        if(!PcSetup.Local(p.Program) || !PcSetup.Local(p.Config) ||
            !SameLocation(Path.GetFileName(p.Program),"basalt.exe"))return null;
        var root=EngineSetup.Root(p.Program);
        return SameLocation(Directory.GetParent(root)?.Name??"","Basalt")?EngineSetup.VersionOf(root,"Basalt"):null;
    }

    async Task InstallBasaltRelease(){
        if(EngineBusy || checkingBasaltRelease || basaltRelease is not {} release)return;
        var saved=Profile;
        var current=Baseline(saved);
        if(Basalt.Engine!="Basalt" || current==null || current>=release.Version)return;
        var root=EngineSetup.Root(saved.Program);
        var relative=Path.GetRelativePath(root,saved.Config);
        if(Path.IsPathRooted(relative) || relative.StartsWith(@"..\",StringComparison.Ordinal) || relative==".."){
            desktop.Notice(this,"This update requires a profile stored inside the version folder. Configure this custom installation manually.","Basalt update");
            return;
        }
        installing=true;
        RefreshEngineControls();
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(8));
            await StageBasalt(release,saved,relative,timeout.Token);
            basaltRelease=null;
            basaltReleaseStatus=$"Basalt {release.Version} installed. Review its profile before switching.";
            await DiscoverUpdate();
        }catch(Exception ex){
            basaltReleaseStatus="Installation failed. Your current Basalt installation is still selected.";
            if(!closing)desktop.Notice(this,ex is InvalidDataException or IOException?ex.Message:basaltReleaseStatus,"Basalt update");
        }finally{
            installing=false;
            RefreshEngineControls();
            if(!closing && inSettings && PageTitle.Text=="Models")Page("Models");
        }
    }

    static async Task StageBasalt(BasaltRelease release,EngineProfile saved,string relative,CancellationToken ct){
        var parent=Directory.GetParent(EngineSetup.Root(saved.Program))!.FullName;
        AppPaths.CheckParents(saved.Config);
        var target=Path.Combine(parent,release.Version.ToString());
        if(Directory.Exists(target) || File.Exists(target))
            throw new IOException("That version folder already exists. Review the installed profile in Models.");
        var stage=Directory.CreateDirectory(Path.Combine(parent,".locdex-update-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var archive=Path.Combine(stage,"release.zip");
            using var http=new HttpClient();
            using var response=await http.GetAsync(release.Download,HttpCompletionOption.ResponseHeadersRead,ct);
            response.EnsureSuccessStatusCode();
            await using(var input=await response.Content.ReadAsStreamAsync(ct))
            await using(var output=File.Create(archive)){
                byte[] buffer=new byte[65536];
                long total=0;
                int n;
                while((n=await input.ReadAsync(buffer,ct))!=0){
                    total+=n;
                    if(total>release.Size)throw new InvalidDataException("Basalt download exceeds the published size.");
                    await output.WriteAsync(buffer.AsMemory(0,n),ct);
                }
                if(total!=release.Size)throw new InvalidDataException("The Basalt download is incomplete.");
            }
            await using(var input=File.OpenRead(archive)){
                var hash=Convert.ToHexString(await SHA256.HashDataAsync(input,ct));
                if(!SameLocation(hash,release.Digest))throw new InvalidDataException("The Basalt download failed its SHA-256 check.");
            }
            await Task.Run(()=>ZipFile.ExtractToDirectory(archive,stage),ct);
            var extracted=Path.Combine(stage,$"basalt-v{release.Version}-windows-x64");
            var exe=Path.Combine(extracted,"bin","basalt.exe");
            if(!File.Exists(exe) || !File.Exists(Path.Combine(extracted,"uv.lock")))
                throw new InvalidDataException("The Basalt archive layout is unsupported.");
            var config=Path.Combine(extracted,relative+".locdex-pending.json");
            Directory.CreateDirectory(Path.GetDirectoryName(config)!);
            await File.WriteAllBytesAsync(config,MigrateBasaltVectors(await File.ReadAllBytesAsync(saved.Config,ct),saved.Config,release.Version),ct);
            using(var profile=JsonDocument.Parse(await File.ReadAllBytesAsync(config,ct)))
                if(EngineSetup.ProfilePort("Basalt",profile.RootElement,saved.Port)!=saved.Port)
                    throw new InvalidDataException("The Basalt profile must keep its current loopback port.");
            // uv embeds absolute paths in its environment. Build it in the final folder.
            Directory.Move(extracted,target);
            bool complete=false;
            try{
                var uv=(Environment.GetEnvironmentVariable("PATH")??"").Split(';')
                    .Select(p=>p.Trim('"')).Where(PcSetup.Local)
                    .Select(p=>Path.Combine(p,"uv.exe")).FirstOrDefault(File.Exists)
                    ??throw new InvalidDataException("Install uv before updating Basalt.");
                await RunBasaltSetup(uv,target,ct,"sync","--locked");
                var next=saved.Copy();
                next.Program=Path.Combine(target,"bin","basalt.exe");
                next.Config=Path.Combine(target,relative);
                EngineSetup.Runtime("Basalt",next);
                await RunBasaltSetup(next.Program,target,ct,"config","check",next.Config+".locdex-pending.json");
                File.Move(next.Config+".locdex-pending.json",next.Config);
                complete=true;
            }finally{
                if(!complete)Directory.Move(target,Path.Combine(stage,"failed"));
            }
        }finally{
            Directory.Delete(stage,true);
        }
    }

    static async Task RunBasaltSetup(string program,string directory,CancellationToken ct,params string[] arguments){
        var command=new ProcessStartInfo(program){WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true};
        foreach(var argument in arguments)command.ArgumentList.Add(argument);
        using var process=Process.Start(command)??throw new IOException("Could not start Basalt validation.");
        try{await process.WaitForExitAsync(ct);}
        catch(OperationCanceledException){
            if(!process.HasExited)process.Kill(true);
            await process.WaitForExitAsync();
            throw;
        }
        if(process.ExitCode!=0)throw new InvalidDataException($"Basalt setup failed during {arguments[0]} (exit {process.ExitCode}).");
    }
}
