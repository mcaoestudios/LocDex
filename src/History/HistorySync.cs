using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace LocDex;

public partial class Shell
{
    readonly DispatcherTimer historyTimer=new(DispatcherPriority.Background);
    readonly HashSet<string> syncQueue=[];
    readonly Dictionary<string,string> syncStatus=[];
    bool syncStarted;
    Task? autoSyncRun;
    CancellationTokenSource? syncCancel;
    void StartHistorySync(){
        if(syncStarted)return;
        syncStarted=true;
        historyTimer.Tick+=(_,_)=>QueueHistorySync();
        SetHistoryInterval();
        if(library.HistorySync.Startup)QueueHistorySync();
        ShowSourceUpdate(false);
    }
    void StopHistorySync(){
        syncStarted=false;
        historyTimer.Stop();
        syncQueue.Clear();
        syncCancel?.Cancel();
    }
    void SetHistoryInterval(){
        historyTimer.Stop();
        if(!syncStarted || library.HistorySync.Minutes<=0)return;
        historyTimer.Interval=TimeSpan.FromMinutes(Math.Clamp(library.HistorySync.Minutes,1,1440));
        historyTimer.Start();
    }
    void HistorySyncSettings(){
        var config=library.HistorySync;
        Option("Automatic history sync","Connected Codex and Claude Code histories only. Ask and Off projects are skipped. ChatGPT and Claude need a newer export. Deleted originals stay in your local archive.",
            config.Minutes==0?"Off":$"Every {config.Minutes} min",picker:b=>Popup(b,new[]{1,5,15,30,60,0}
                .Select<int,(string,Action?)>(n=>(n==0?"Off":$"Every {n} min",()=>Change(()=>{config.Minutes=n;SetHistoryInterval();}))),"Background interval"));
        ToggleOption("Sync on startup","Check connected history folders when LocDex starts.",config.Startup,()=>config.Startup=!config.Startup);
        ToggleOption("Sync when opening history","Check the selected library for updates.",config.OnLibrary,()=>config.OnLibrary=!config.OnLibrary);
        ToggleOption("Sync when opening a chat","Check the original when viewing an imported chat or a local continuation.",config.OnChat,()=>config.OnChat=!config.OnChat);
        ToggleOption("Only process changed conversations","Skip unchanged transcripts. Approved project memory follows Migration permissions.",config.ChangedOnly,()=>config.ChangedOnly=!config.ChangedOnly);
    }

    void QueueHistorySync(string? source=null){
        if(!syncStarted || syncing || exporting || transferringWorkspace)return;
        foreach(var name in ImportSources.Where(CodeHistory)){
            if(source!=null && source!=name)continue;
            if(!library.HistoryFolders.ContainsKey(name))continue;
            syncQueue.Add(name);
        }
        if(syncQueue.Count!=0 && autoSyncRun==null)autoSyncRun=DrainSyncQueue();
    }
    async Task DrainSyncQueue(){
        await Task.Yield();
        try{
            while(syncStarted && syncQueue.Count>0){
                string source=syncQueue.First();syncQueue.Remove(source);
                using var cancel=syncCancel=new CancellationTokenSource();
                try{
                    await SyncConnected(source,cancel.Token);
                }catch(OperationCanceledException) when(cancel.IsCancellationRequested){}
                catch(Exception ex) when(ex is not OutOfMemoryException){
                    syncStatus[source]="Sync unavailable. Retained history is unchanged.";
                    if(archiveSource==source && reading==null)ArchiveStatus.Text=syncStatus[source];
                }finally{syncCancel=null;}
            }
        }finally{autoSyncRun=null;}
    }
    async Task SyncConnected(string source,CancellationToken token)
    {
        var home=HistoryHome(source);
        if(home==null || !ArchiveStore.ValidCodeHome(source,home))throw new DirectoryNotFoundException();
        var store=ArchiveFor(source);
        var defaults=library.MigrationDefaults.Copy();
        var overrides=library.MigrationOverrides.ToDictionary(p=>p.Key,p=>p.Value.Copy());
        string? Mode(string group){
            var policy=overrides.GetValueOrDefault(HistoryScope(source,group),defaults);
            return policy.Get(MigrationPolicy.Chats)==MigrationPolicy.On?policy.Mode:null;
        }
        if(defaults.Get(MigrationPolicy.Chats)!=MigrationPolicy.On &&
            !overrides.Any(p=>p.Key.StartsWith(source+"/") && p.Value.Get(MigrationPolicy.Chats)==MigrationPolicy.On))return;
        var changedOnly=library.HistorySync.ChangedOnly;
        var delta=await Task.Run(()=>store.Delta(home,Mode,changedOnly,token),token);
        token.ThrowIfCancellationRequested();
        if(delta.Lines.Count==0){
            syncStatus[source]=$"Checked {DateTime.Now:t} · no changes";
            return;
        }
        // Link legacy local copies to the old archive before replacing it.
        RecoverOrigins(source,store.Index());
        var saved=await Task.Run(()=>store.ApplyDelta(delta,Mode,token),token);
        token.ThrowIfCancellationRequested();
        syncStatus[source]=$"Updated {delta.Lines.Count:N0} chats at {DateTime.Now:t}";
        if(archiveSource==source)RefreshOpenHistory(saved,delta.Lines.GetValueOrDefault(reading?.Id??""));
        NotifySourceChanges(source,saved);
        foreach(var group in delta.Index.Chats.Values.Select(v=>v.Group).Distinct()){
            string scope=HistoryScope(source,group);
            var policy=Policy(scope).Copy();
            if(policy.Get(MigrationPolicy.Auto)!=MigrationPolicy.On || policy.Get(MigrationPolicy.Memory)!=MigrationPolicy.On ||
                !collecting.Add(scope))continue;
            try{
                var data=await CollectEvidence(scope,policy,true,token);
                token.ThrowIfCancellationRequested();
                if(data!=null)await SaveEvidence(scope,data,policy.Mode!=MigrationPolicy.Live);
            }catch(Exception ex) when(ex is not OutOfMemoryException && !token.IsCancellationRequested){
                syncStatus[source]="History updated. Project memory refresh unavailable.";
            }finally{collecting.Remove(scope);}
        }
    }

    void RefreshOpenHistory(ArchiveIndex saved,List<ArchiveLine>? lines){
        if(reading==null){UseIndex(saved);return;}
        archiveIndex=saved;
        DrawArchiveList();
        if(lines==null || !saved.Chats.TryGetValue(reading.Id,out var refreshed) || refreshed.Group!=reading.Group)return;
        if(RangePanel.IsVisible || anchor>0){
            ArchiveStatus.Text="New messages available. Reopen this chat after finishing your selection.";
            return;
        }
        var scroll=ArchiveReader;
        double offset=scroll.VerticalOffset;
        bool follow=scroll.ScrollableHeight-offset<3;
        reading=refreshed;
        archiveLines=lines;
        ArchiveTitle.Text=reading.Title;
        ContinueHistory.Visibility=lines.Any(m=>m.Role=="You")?Visibility.Visible:Visibility.Collapsed;
        ContinueCode.Visibility=CodeHistory(archiveSource!)?ContinueHistory.Visibility:Visibility.Collapsed;
        BindArchiveRows();
        if(!follow)ArchiveReader.ScrollToVerticalOffset(offset);
    }
}

