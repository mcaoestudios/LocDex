using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{
    const string MigrationPage="Imports & migration";
    static readonly string[] ImportSources=["Codex","Claude Code","ChatGPT","Claude"];
    static bool CodeHistory(string source)=>source is "Codex" or "Claude Code";
    string? HistoryHome(string source)
    {
        try{
            if(library.HistoryFolders.TryGetValue(source,out var custom))return custom;
            return source=="Codex"?ArchiveStore.CodexHome():ArchiveStore.ClaudeHome();
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return null;}
    }

    string? ChooseHistoryFolder(string source)
    {
        string? path=desktop.PickFolders(this,new OpenFolderDialog{
            Title=source=="Codex"?"Choose your .codex folder":"Choose your .claude folder or its projects folder"
        }).FirstOrDefault();
        if(path==null)return null;
        if(source=="Claude Code" && Path.GetFileName(path).Equals("projects",StringComparison.OrdinalIgnoreCase))
            path=Path.GetDirectoryName(path);
        if(path==null || !ArchiveStore.ValidCodeHome(source,path)){
            desktop.Notice(this,source=="Codex"?"Select a local folder containing both Codex history databases.":
                "Select a local Claude Code folder containing projects.",source+" history");
            return null;
        }
        return path;
    }

    void RememberHistoryFolder(string source,string path)
    {
        var previous=library.HistoryFolders.GetValueOrDefault(source);
        if(previous==path)return;
        library.HistoryFolders[source]=path;
        if(Save())return;
        if(previous==null)library.HistoryFolders.Remove(source);
        else library.HistoryFolders[source]=previous;
    }

    void MigrationOptions()
    {
        Option(PolicyPage,library.MigrationDefaults.Mode+" by default · Manage global permissions and individual projects.","Manage",()=>{policyScope="";Page(PolicyPage);});
        HistorySyncSettings();
        Option("History sources","Choose a folder to use its history immediately. Use Live project access to review projects before saving a copy. Connect a trusted working folder under Migration permissions.");
        foreach(string source in ImportSources){
            bool local=CodeHistory(source);
            string? home=local?HistoryHome(source):null;
            bool ready=home!=null && ArchiveStore.ValidCodeHome(source,home);
            if(local){
                string hint=source=="Codex"?"Choose the .codex folder containing both history databases.":
                    "Choose your .claude folder or its projects folder.";
                var browse=new Button{Content=ready?"Change folder…":"Add folder…",IsEnabled=!syncing && !exporting,
                    Background=Paint("#303030"),Padding=new(12,0,12,0),ToolTip="Choose and import "+source+" history"};
                browse.Click+=async (_,_)=>await ImportHistory(source,chooseFolder:true);
                Option(source+" folder",ready?home!:hint,controlButton:browse);
            }
            string info=source=="Claude"?"Select a Claude export from Settings → Privacy. Original uploads aren’t included.":
                "Choose a ChatGPT data export ZIP or a conversations JSON file.";
            string count;
            try{
                var index=ArchiveFor(source).Index();
                count=index.Chats.Count==0?"No chats saved yet.":$"{index.Chats.Count:N0} chats · Last imported {index.LastSync:g}";
                if(index.Chats.Keys.Any(ArchiveFor(source).IsLive))count+=" · Includes live history";
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException){
                count="Could not read this archive.";
            }
            if(local && ready)count+=library.HistoryFolders.ContainsKey(source)?" · Connected":" · Select Refresh to connect for automatic sync";
            if(local && syncStatus.TryGetValue(source,out var status))count+=" · "+status;
            var actions=new WrapPanel();
            void ActionButton(string label,Action action){
                var button=new Button{Content=label,Margin=new(0,6,8,0),Padding=new(10,0,10,0),
                    IsEnabled=!syncing && !exporting,ToolTip=label+" · "+source};
                button.Click+=(_,_)=>action();
                actions.Children.Add(button);
            }
            if(!local || ready || importingSource==source)ActionButton(importingSource==source?"Importing…":local?"Refresh":"Import ZIP or JSON…",()=>_=ImportHistory(source));
            ActionButton("View history",()=>{ReturnToChat(this,new());OpenArchive(source);});
            Option(source,local?count:info+"\n"+count,extra:actions);
            RemovalOptions(source);
        }
    }

    async Task ImportHistory(string source,string? selected=null,bool chooseFolder=false,bool fromPicker=false)
    {
        if(syncing || exporting)return;
        if(autoSyncRun!=null)await autoSyncRun;
        if(syncing || exporting)return;
        string? path=selected;
        if(path==null && CodeHistory(source)){
            path=chooseFolder?null:HistoryHome(source);
            if(path==null || !ArchiveStore.ValidCodeHome(source,path))path=selected=ChooseHistoryFolder(source);
        }else if(path==null){
            var dialog=new OpenFileDialog{Title=$"Open local {source} export",Filter=$"{source} export|*.zip;*.json"};
            path=desktop.PickFiles(this,dialog).FirstOrDefault();
        }
        if(path==null)return;
        var archive=ArchiveFor(source);
        importingSource=source;
        SyncHistory.IsEnabled=false;
        if(source==archiveSource)ArchiveStatus.Text="Reading local history…";
        if(inSettings && PageTitle.Text==MigrationPage)Page(MigrationPage);
        try{
            if(fromPicker && CodeHistory(source) && library.HistoryFolders.GetValueOrDefault(source)==path &&
                library.MigrationDefaults.Get(MigrationPolicy.Chats)==MigrationPolicy.On &&
                !library.MigrationOverrides.Any(p=>p.Key.StartsWith(source+"/",StringComparison.Ordinal) && p.Value.Get(MigrationPolicy.Chats)==MigrationPolicy.Ask)){
                using var cancel=syncCancel=new CancellationTokenSource();
                try{
                    await SyncConnected(source,cancel.Token);
                    if(archiveSource==source)ArchiveStatus.Text=syncStatus[source];
                    else desktop.Notice(this,source+" · "+syncStatus[source],"History updated");
                }catch(OperationCanceledException) when(cancel.IsCancellationRequested){}
                finally{syncCancel=null;}
                return;
            }
            RecoverOrigins(source,archive.Index());
            var saved=await ApplyMigration(source,path,archive);
            if(saved==null)return;
            if(source==archiveSource){
                if(fromPicker && reading!=null && saved.Chats.TryGetValue(reading.Id,out var current) && current.Group==reading.Group &&
                    Policy(HistoryScope(source,current.Group)).Get(MigrationPolicy.Chats)==MigrationPolicy.On)
                    RefreshOpenHistory(saved,archive.Lines(current.Id));
                else UseIndex(saved);
            }
            syncStatus.Remove(source);
            if(CodeHistory(source))RememberHistoryFolder(source,path);
            NotifySourceChanges(source,saved);
            if(fromPicker && archiveSource!=source)desktop.Notice(this,$"{source} · {saved.Chats.Count:N0} conversations available.","History updated");
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            string error=CodeHistory(source)?$"Check your {source} folder and its conversation files.":
                $"Choose a {source} export ZIP or conversations JSON file.";
            error+=" The retained copy is unchanged.";
            if(source==archiveSource)ArchiveStatus.Text=error;
            else desktop.Notice(this,error,source+" import failed");
        }finally{
            importingSource=null;
            SyncHistory.IsEnabled=true;
            if(inSettings && PageTitle.Text==MigrationPage)Page(MigrationPage);
        }
    }

    async Task ImportSetupSelections(string? file=null)
    {
        file??=Path.Combine(AppContext.BaseDirectory,"LocDex.imports.txt");
        if(!File.Exists(file))return;
        try{
            var paths=File.ReadAllLines(file);
            if(paths.Length!=ImportSources.Length)return;
            var choices=ImportSources.Zip(paths).Where(p=>p.Second.Length!=0).ToArray();
            if(choices.Length==0)return;
            var summary=string.Join("\n",choices.Select(p=>p.First+" · "+p.Second));
            bool confirmed=desktop.Confirm(this,"Save local copies of the histories selected during setup?\n\n"+summary+
                "\n\nYou can also import later from Settings → Imports & migration.","Import history");
            File.Delete(file);
            if(!confirmed)return;
            Page(MigrationPage);
            foreach(var (source,path) in choices){
                if(!IsLoaded)break;
                await ImportHistory(source,path);
            }
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            desktop.Notice(this,"Open Settings → Imports & migration to choose your sources.","Setup imports unavailable");
        }
    }
}
