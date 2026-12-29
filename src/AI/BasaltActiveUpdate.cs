using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LocDex;
public partial class Shell
{
#if FLOW_TEST
    static Func<BasaltRelease,EngineProfile,string,CancellationToken,Task>? testBasaltStage;
    static Func<string,string[],Task>? testBasaltSetup;
    Action? testBasaltRestart;
#endif
    bool updatingBasalt;
    string BasaltJournal=>storage+".basalt-update.json";
    sealed record BasaltSwap(string Root,string Staged,string Backup,EngineProfile Previous,bool WasRunning,string? ResumeModel=null);

    static void RemoveUpdateDirectory(string path){
        if(!Directory.Exists(path))return;
        AppPaths.CheckParents(path);
        foreach(var item in Directory.EnumerateFileSystemEntries(path)){
            AppPaths.NoLink(item);
            if(Directory.Exists(item))RemoveUpdateDirectory(item);
            else File.Delete(item);
        }
        Directory.Delete(path);
    }

    // Copy user assets and custom profiles into the replacement. Release-owned code comes from the verified archive.
    internal static void PreserveBasaltFiles(string previous,string next){
        string[] code=[".venv","bin","serve","tools","source","build","docs",".git","pyproject.toml","uv.lock",".locdex-rollback-marker"];
        foreach(var item in Directory.EnumerateFileSystemEntries(previous)){
            AppPaths.NoLink(item);
            string name=Path.GetFileName(item);
            if(code.Contains(name,StringComparer.OrdinalIgnoreCase))continue;
            CopyMissing(item,Path.Combine(next,name));
        }
        static void CopyMissing(string source,string destination){
            AppPaths.NoLink(source);
            if(Directory.Exists(source)){
                Directory.CreateDirectory(destination);
                foreach(var child in Directory.EnumerateFileSystemEntries(source))
                    CopyMissing(child,Path.Combine(destination,Path.GetFileName(child)));
            }else if(!File.Exists(destination))File.Copy(source,destination);
        }
    }

    static void RestoreBasaltFiles(BasaltSwap swap){
        if(!SameLocation(swap.Root,EngineSetup.Root(swap.Previous.Program)))throw new IOException("Recovery installation mismatch.");
        var parent=Directory.GetParent(swap.Root)?.FullName??throw new IOException("Missing installation parent.");
        if(!SameLocation(swap.Backup,Path.Combine(parent,".locdex-rollback")) ||
           !SameLocation(Path.GetDirectoryName(swap.Staged)??"",parent) ||
           SameLocation(swap.Root,swap.Staged))throw new IOException("Invalid update recovery paths.");
        AppPaths.CheckParents(swap.Root);
        AppPaths.CheckParents(swap.Staged);
        AppPaths.CheckParents(swap.Backup);
        if(Directory.Exists(swap.Backup)){
            // Restore the original path, including its Python environment and approval.
            RemoveUpdateDirectory(swap.Staged);
            if(Directory.Exists(swap.Root))Directory.Move(swap.Root,swap.Staged);
            Directory.Move(swap.Backup,swap.Root);
        }
        RemoveUpdateDirectory(swap.Staged);
    }

    async Task<bool> RecoverBasaltUpdate(){
        if(!File.Exists(BasaltJournal))return false;
        AppPaths.CheckParents(BasaltJournal);
        var swap=JsonSerializer.Deserialize<BasaltSwap>(await File.ReadAllBytesAsync(BasaltJournal))
            ??throw new IOException("Invalid Basalt update recovery record.");
        // A crash can leave the new listener alive. Pin and stop that listener before restoring its files.
        int listener=await Task.Run(()=>ExternalServer.Listener(swap.Previous.Port));
        if(listener!=0){
            using var server=await Task.Run(()=>ExternalServer.OpenForUpdate(swap.Previous));
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if(!await Basalt.ServerIdle(timeout.Token))
                throw new IOException("Basalt is busy. Recovery will retry when LocDex opens again.");
            if(!await Basalt.IdleUnload(timeout.Token))throw new IOException("Could not unload Basalt for recovery.");
            server.Kill(true);
            await server.WaitForExitAsync(timeout.Token);
        }
        await Task.Run(()=>RestoreBasaltFiles(swap));
        library.Engines.Basalt=swap.Previous;
        if(!Save())throw new IOException("Could not save the recovered Basalt settings.");
        File.Delete(BasaltJournal);
        ConfigureEngine();
        return swap.WasRunning;
    }

    async Task UpdateActiveBasalt(BasaltRelease release,EngineProfile saved,string relative){
        var root=EngineSetup.Root(saved.Program);
        AppPaths.CheckParents(root);
        var parent=Directory.GetParent(root)!.FullName;
        var target=Path.Combine(parent,release.Version.ToString());
        var backup=Path.Combine(parent,".locdex-rollback");
        if(SameLocation(root,target))throw new IOException("The update version is already installed.");
        if(File.Exists(BasaltJournal))throw new IOException("Restart LocDex to finish the previous update recovery.");
        if(jobs.Count!=0 || running!=null || copying || windowSends.Count!=0)
            throw new IOException("Finish active work before updating Basalt.");
        if(Signature(saved)!=saved.Fingerprint)throw new IOException("Review the current profile in Models before updating.");
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(12));
        var ct=timeout.Token;
        bool wasRunning=await Task.Run(()=>ExternalServer.Listener(saved.Port))!=0;
        string? resumeModel=null;
        if(wasRunning){
            var before=await Basalt.Health(ct);
            if(before.Loaded)resumeModel=before.Name;
            bool stopped=Owned?await StopSelected(false,espRestart:true):await StopExternal(forUpdate:true);
            if(!stopped)throw new IOException("Basalt could not stop safely. Retry when it is idle.");
        }
        installing=true;
        var swap=new BasaltSwap(root,target,backup,saved,wasRunning,resumeModel);
        bool journal=false,committed=false,staged=false;
        try{
            await StageBasalt(release,saved,relative,ct);
            staged=true;
            // This path is owned exclusively by the updater. Refuse an unmarked directory.
            if(Directory.Exists(backup)){
                if(!File.Exists(Path.Combine(backup,".locdex-rollback-marker")))
                    throw new IOException("The rollback directory is unrecognised.");
                await Task.Run(()=>RemoveUpdateDirectory(backup),ct);
            }
            var bytes=JsonSerializer.SerializeToUtf8Bytes(swap);
            await File.WriteAllBytesAsync(BasaltJournal+".tmp",bytes,ct);
            File.Move(BasaltJournal+".tmp",BasaltJournal,true);
            journal=true;
            Directory.Move(root,backup);
            File.WriteAllText(Path.Combine(backup,".locdex-rollback-marker"),"LocDex rollback");
            // Windows Python environments contain absolute paths. Recreate the staged environment at the active path.
            await Task.Run(()=>RemoveUpdateDirectory(Path.Combine(target,".venv")),ct);
            Directory.Move(target,root);
            await Task.Run(()=>PreserveBasaltFiles(backup,root),ct);
            string uv=FindUv();
            await RunBasaltSetup(uv,root,ct,"sync","--locked");
            var next=saved.Copy();
            next.InstalledVersion=release.Version.ToString();
            EngineSetup.Runtime("Basalt",next);
            await RunBasaltSetup(next.Program,root,ct,"config","check",next.Config);
            next.Fingerprint=Signature(next);
            library.Engines.Basalt=next;
            if(!Save())throw new IOException("Could not save the updated Basalt configuration.");
            ConfigureEngine();
            pendingProfile=null;
            await StartEngine(ct);
            var health=await Basalt.Health(ct);
            var ids=await Basalt.Models(ct);
            if(health.Loading || ids.Length==0)throw new IOException("Updated Basalt did not become ready.");
            if(resumeModel!=null){
                if(!ids.Contains(resumeModel,StringComparer.Ordinal))throw new IOException("Updated Basalt is missing the previously loaded model.");
                await Basalt.Load(resumeModel,ct);
                health=await Basalt.Health(ct);
            }
            ApplyCatalog(health,ids);
            if(!Save())throw new IOException("Could not save the updated workspace.");
            File.Delete(BasaltJournal);
            committed=true;
        }catch{
            if(journal){
                if(Owned){
                    stoppingEngine=true;
                    try{
                        ownedEngine!.Kill(true);
                        await ownedEngine.WaitForExitAsync();
                        ownedEngine.Dispose();ownedEngine=null;
                    }finally{stoppingEngine=false;}
                }
                await Task.Run(()=>RestoreBasaltFiles(swap));
                library.Engines.Basalt=saved;
                if(!Save())throw new IOException("Basalt was restored, but settings could not be saved. Restart LocDex for recovery.");
                ConfigureEngine();
                File.Delete(BasaltJournal);
            }else if(staged && Directory.Exists(target))await Task.Run(()=>RemoveUpdateDirectory(target));
            if(wasRunning){
                installing=false;
                using var recoveryTimeout=new CancellationTokenSource(TimeSpan.FromMinutes(7));
                await StartEngine(recoveryTimeout.Token);
                if(resumeModel!=null)await Basalt.Load(resumeModel,recoveryTimeout.Token);
            }
            throw;
        }finally{
            installing=false;
            if(committed){
                basaltRelease=null;
                basaltReleaseStatus=$"Basalt {release.Version} updated. Restarting LocDex…";
            }
        }
        if(committed){
#if FLOW_TEST
            if(testBasaltRestart!=null){testBasaltRestart();return;}
#endif
            var restart=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
            restart.ArgumentList.Add("--restart-after");
            restart.ArgumentList.Add(Environment.ProcessId.ToString());
            _=Process.Start(restart)??throw new IOException("Could not restart LocDex.");
            updatingBasalt=false;
            Close();
        }
    }

    static string FindUv()=>(Environment.GetEnvironmentVariable("PATH")??"").Split(';')
        .Select(p=>p.Trim('"')).Where(PcSetup.Local)
        .Select(p=>Path.Combine(p,"uv.exe")).FirstOrDefault(File.Exists)
        ??throw new InvalidDataException("Install uv before updating Basalt.");
}
