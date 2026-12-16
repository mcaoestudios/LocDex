using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace LocDex;

internal static class WorkspaceBackup
{
    const string Manifest="LocDex-backup-v1.json";
    static string Workspace(string home,string id)
    {
        if(!Guid.TryParseExact(id,"N",out var key) || !id.Equals(key.ToString("N"),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Invalid workspace selection.");
        var root=AppPaths.Child(home,"Workspaces",key.ToString("N"));
        if(!File.Exists(AppPaths.Child(root,"workspace.json")))throw new IOException("Selected workspace is unavailable.");
        return root;
    }

    internal static string Active(string home){
        var marker=AppPaths.Child(home,"active-workspace.txt");
        if(!File.Exists(marker))return home;
        var id=File.ReadAllText(marker);
        if(id=="original")return home;
        return Workspace(home,id);
    }
    internal static void Select(string home,string id){
        if(id!="original")Workspace(home,id);
        var marker=AppPaths.Child(home,"active-workspace.txt");
        string temp=marker+"."+Guid.NewGuid().ToString("N");
        using(var writer=new StreamWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write)))writer.Write(id);
        File.Move(temp,marker,true);
    }
    static void Check(string path){
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Linked files and folders are unsupported. "+path);
    }
    static string Hash(string path){
        using var file=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }
    // Enumerate only known local data directories. Manifest keys are never used as paths.
    internal static void Copy(string source,string memory,string target,bool restore){
        AppPaths.CheckParents(source);
        AppPaths.CheckParents(memory);
        AppPaths.CheckParents(target);
        target=Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        if(Directory.Exists(target) || File.Exists(target))throw new IOException("Choose a new backup location.");
        var path=Path.Combine(source,"workspace.json");
        Check(path);
        var hashes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string,string>? expected=null;
        if(restore){
            string index=Path.Combine(source,Manifest);
            Check(index);
            expected=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(index))??throw new InvalidDataException();
        }
        using var input=File.OpenRead(path);
        var data=JsonSerializer.Deserialize<Library>(input)??throw new InvalidDataException();
        if(data.Chats==null || data.Projects==null || data.HistorySync==null || data.Engines?.Basalt==null || data.Engines.Strata==null)
            throw new InvalidDataException("Invalid workspace.");
        var memoryKey=data.MemoryStore.ToString("N");
        var roots=new[]{(Path.Combine(source,"Attachments"),"Attachments"),(Path.Combine(source,"History"),"History"),
            (Path.Combine(memory,memoryKey),Path.Combine("Memory",memoryKey))};
        foreach(var (folder,_) in roots)
            if(target.Equals(Path.GetFullPath(folder),StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith(Path.GetFullPath(folder)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a destination outside the data being backed up.");
        void Transfer(string file,string relative){
            Check(file);
            var digest=Hash(file);
            if(expected!=null && expected.GetValueOrDefault(relative)!=digest)throw new IOException("Backup verification failed. "+relative);
            var dest=AppPaths.Child(target,relative.Split(Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file,dest);
            if(Hash(dest)!=digest)throw new IOException("Copy verification failed. "+relative);
            hashes.Add(relative,digest);
        }
        void Tree(string folder,string relative){
            Check(folder);
            foreach(var item in Directory.EnumerateFileSystemEntries(folder)){
                Check(item);
                string child=Path.Combine(relative,Path.GetFileName(item));
                if(Directory.Exists(item))Tree(item,child);
                else Transfer(item,child);
            }
        }
        foreach(var (folder,relative) in roots)if(Directory.Exists(folder))Tree(folder,relative);
        Transfer(path,"workspace.json");
        if(expected==null){
            using var output=new FileStream(AppPaths.Child(target,Manifest),FileMode.CreateNew,FileAccess.Write);
            JsonSerializer.Serialize(output,hashes);
            return;
        }
        if(hashes.Count!=expected.Count)throw new IOException("The backup is incomplete.");
        foreach(var engine in new[]{data.Engines.Basalt,data.Engines.Strata}){
            engine.Auto=engine.Restart=false;
            engine.Fingerprint="";
        }
        data.HistorySync.Startup=data.HistorySync.OnChat=data.HistorySync.OnLibrary=false;
        data.HistorySync.Minutes=0;
        data.CheckUpdates=data.CheckGitHub=data.AllowAutomationRequests=data.AllowResearchRequests=false;
        foreach(var chat in data.Chats)chat.AllowWebForChat=false;
        File.WriteAllText(AppPaths.Child(target,"workspace.json"),JsonSerializer.Serialize(data));
    }
}

public partial class Shell
{
    bool transferringWorkspace;
    static string WorkspaceHome=>AppPaths.Home;
    void BackupOptions(){
        Option("Back up workspace","Copy saved chats, settings, attachments, imported history and project memory to a new unencrypted folder. Project files and models are excluded.","Back up…",()=>_=TransferWorkspace(false));
        Option("Restore workspace","Verify a trusted backup and use a separate copy on next launch. Reapprove launchers and review sync and web permissions afterwards.","Restore…",()=>_=TransferWorkspace(true));
        if(Path.GetDirectoryName(storage)!=WorkspaceHome && File.Exists(Path.Combine(WorkspaceHome,"workspace.json")))
            Option("Original workspace","Reopen the original on next launch. Keep this restored copy on disk.","Switch back",()=>{
                if(transferringWorkspace || !desktop.Confirm(this,"Switch to your original workspace at next launch?","Switch workspace"))return;
                try{WorkspaceBackup.Select(WorkspaceHome,"original");desktop.Notice(this,"Restart LocDex when ready.","Workspace");}
                catch(Exception e){desktop.Notice(this,e.Message,"Workspace");}
            });
    }
    async Task TransferWorkspace(bool restore){
        if(transferringWorkspace || jobs.Count>0 || syncing || copying || exporting || autoSyncRun!=null || windowSends.Count>0){
            desktop.Notice(this,"Wait for active tasks or file transfers to finish.","Workspace");return;
        }
        var folder=desktop.PickFolders(this,new OpenFolderDialog{Title=restore?"Choose a trusted LocDex backup":"Choose where to create the private backup"}).FirstOrDefault();
        if(folder==null)return;
        if(!desktop.Confirm(this,restore?"Only restore your own trusted backup. It can contain private data and project paths. Open the restored copy on next launch? Your current workspace stays on disk.":
            "Create an unencrypted backup here? It can contain sensitive history and attachments. Keep it private.\n\n"+folder,"Workspace"))return;
        transferringWorkspace=true;
        try{
            if(!PcSetup.Local(folder))throw new IOException("Choose a local folder on a fixed drive.");
            if(!Save())return;
            var id=Guid.NewGuid().ToString("N");
            string dest=restore?AppPaths.Child(WorkspaceHome,"Workspaces",id):Path.Combine(folder,"LocDex backup "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")+" "+id[..6]);
            var source=restore?folder:Path.GetDirectoryName(storage)!;
            var progress=new System.Windows.Window{
                Title="LocDex workspace",Owner=this,Width=420,Height=120,ResizeMode=System.Windows.ResizeMode.NoResize,
                WindowStartupLocation=System.Windows.WindowStartupLocation.CenterOwner,
                Content=new System.Windows.Controls.TextBlock{Text="Copying and verifying workspace files…",Margin=new(24)}
            };
            var transfer=Task.Run(()=>WorkspaceBackup.Copy(source,restore?Path.Combine(folder,"Memory"):memoryRoot,dest,restore));
            progress.Closing+=(_,e)=>e.Cancel=!transfer.IsCompleted;
            progress.Loaded+=async (_,_)=>{
                await Task.WhenAny(transfer);
                if(progress.IsVisible)progress.Close();
            };
            progress.ShowDialog();
            await transfer;
            if(restore)WorkspaceBackup.Select(WorkspaceHome,id);
            desktop.Notice(this,restore?"Verified. Save your work and restart LocDex when ready.":"Backup verified.\n"+dest,"Workspace");
        }catch(Exception e){desktop.Notice(this,"Transfer failed. The active workspace is unchanged. A partial copy may remain.\n"+e.Message,"Workspace");}
        finally{transferringWorkspace=false;}
    }
}
