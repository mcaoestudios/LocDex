using System.IO;
using System.Text.Json;

namespace LocDex;

public partial class Shell
{
    internal sealed record ProfileUpdate(EngineProfile Source,string Program,string Config,int Count);
    ProfileUpdate? pendingProfile;
    ProfileUpdate? CurrentUpdate=>ReferenceEquals(pendingProfile?.Source,Profile) && Profile.Config!=""?pendingProfile:null;

    // Follow only the same relative profile within a version family. Never grant launch approval here.
    internal static ProfileUpdate? FindUpdate(EngineProfile p){
        try{
            if(!PcSetup.Local(p.Program) || !PcSetup.Local(p.Config) || !IsServerProfile(p.Config) ||
               !SameLocation(Path.GetFileName(p.Program),"basalt.exe"))return null;
            string root=EngineSetup.Root(p.Program);
            var parent=Directory.GetParent(root);
            var version=Version.TryParse(p.InstalledVersion,out var installed)?installed:EngineSetup.VersionOf(root,"Basalt");
            var folder=Path.TrimEndingDirectorySeparator(p.InstallFolder);
            var relative=Path.GetRelativePath(root,p.Config);
            if(parent!=null && version!=null && SameLocation(parent.Name,"Basalt") &&
               (folder=="" || SameLocation(folder,root) || SameLocation(folder,Path.GetDirectoryName(p.Program)!) || SameLocation(folder,parent.FullName)) &&
               !Path.IsPathRooted(relative) && !relative.StartsWith(@"..\") &&
               !Path.GetFileName(relative).StartsWith(".locdex-esp-",StringComparison.OrdinalIgnoreCase)){
                AppPaths.CheckParents(parent.FullName);
                foreach(var dir in EngineSetup.Versions(parent.FullName,"Basalt")){
                    if(EngineSetup.VersionOf(dir,"Basalt")<=version)break;
                    if(Read(dir,Path.Combine(dir,relative),true) is {} update)return update;
                }
            }
            return Read(root,p.Config,false);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){return null;}

        ProfileUpdate? Read(string dir,string config,bool upgrade){
            try{
                AppPaths.CheckParents(config);
                string? program=upgrade?EngineSetup.Direct("Basalt",dir):p.Program;
                if(program==null || !File.Exists(program) || new FileInfo(config).Length>8*1024*1024)return null;
                AppPaths.CheckParents(program);
                var bytes=File.ReadAllBytes(config);
                if(!upgrade && Signature(p,bytes)==p.Fingerprint)return null;
                using var json=JsonDocument.Parse(bytes);
                if(EngineSetup.ProfilePort("Basalt",json.RootElement,p.Port)!=p.Port)return null;
                var catalog=json.RootElement.GetProperty("models");
                foreach(var entry in catalog.EnumerateArray())
                    if(!entry.TryGetProperty("model",out var path) || string.IsNullOrWhiteSpace(path.GetString()))return null;
                var next=p.Copy();
                next.Program=program;
                EngineSetup.Runtime("Basalt",next);
                return new(p,program,config,catalog.GetArrayLength());
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or FormatException){return null;}
        }
    }

    async Task DiscoverUpdate(){
        var p=Profile;
        var update=Basalt.Engine=="Basalt"?await Task.Run(()=>FindUpdate(p)):null;
        if(ReferenceEquals(Profile,p))pendingProfile=update;
    }

    string CatalogStatus=>CurrentUpdate is {} update
        ? $"{models.Length} live · {update.Count} for review"
        : EngineRunning?models.Length+" live":"—";

    async Task RefreshCatalog(CancellationToken token=default){
#if FLOW_TEST
        if(testModelLoad!=null)return;
#endif
        if(Basalt.Engine!="Basalt" || EngineBusy || jobs.Count!=0 || running!=null || closing)return;
        int revision=connectionRevision;
        bool Stale()=>revision!=connectionRevision || EngineBusy || jobs.Count!=0 || running!=null || closing || token.IsCancellationRequested;
        await DiscoverUpdate();
        if(Stale())return;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(1200);
        try{
            var health=await Basalt.Health(limit.Token);
            if(Stale())return;
            var ids=await Basalt.Models(limit.Token);
            if(Stale())return;
            var previous=(selected,connection,EngineRunning);
            runningEngines["Basalt"]=Profile.Port;
            ApplyCatalog(health,ids);
            DisplayCatalog();
            if(previous!=(selected,connection,EngineRunning))DisplayModel();
        }catch(System.Net.Http.HttpRequestException ex) when(Basalt.Refused(ex)){
            if(!Stale())ObserveEngine(false,revision);
        }catch(Exception ex) when(ex is System.Net.Http.HttpRequestException or OperationCanceledException or
            InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException){
            // Keep the last successful sample during transient failures. Explicit refresh reports errors.
        }
    }

    async Task ReviewProfileUpdate(){
        await DiscoverUpdate();
        if(CurrentUpdate is {} update)await ChooseEngineFile(false,update.Program,update:update);
    }
}
