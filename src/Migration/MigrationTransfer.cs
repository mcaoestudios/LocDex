using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static LocDex.MigrationPolicy;

namespace LocDex;

public partial class Shell
{
    readonly Dictionary<string,List<MigrationOriginal>> verifiedOriginals=[];
    static string Space(long size)=>size<1048576?$"{Math.Ceiling(size/1024d):N0} KiB":$"{size/1048576d:N1} MiB";
    int policyVersion;
    async Task<ArchiveIndex?> ApplyMigration(string source,string path,ArchiveStore archive)
    {
        var version=policyVersion;
        if(library.MigrationDefaults.Get(Chats)==Off && !library.MigrationOverrides.Any(p=>
            p.Key.StartsWith(source+"/",StringComparison.Ordinal) && p.Value.Get(Chats)!=Off)){
            desktop.Notice(this,"Enable conversation history under Migration permissions before importing.",source+" history");
            return null;
        }
        var defaults=library.MigrationDefaults.Copy();
        var overrides=library.MigrationOverrides.ToDictionary(pair=>pair.Key,pair=>pair.Value.Copy());
        if(defaults.Get(Chats)==Ask && !desktop.Confirm(this,$"Read {source} history from\n{path}\n\nIndividual project settings still apply.","Read conversation history?"))return null;
        var modes=new Dictionary<string,string>();
        bool Permit(string group){
            if(modes.TryGetValue(group,out string? mode))return mode!=Off;
            string scope=HistoryScope(source,group);
            bool individual=overrides.TryGetValue(scope,out var custom);
            var policy=custom??defaults;
            bool allowed=policy.Get(Chats)!=Off;
            if(individual && policy.Get(Chats)==Ask)
                allowed=Dispatcher.Invoke(()=>desktop.Confirm(this,"Read conversation history for "+MigrationProjects().GetValueOrDefault(scope,scope)+"?","Project history"));
            modes[group]=allowed?policy.Mode:Off;
            return allowed;
        }
        var batch=await Task.Run(()=>archive.Scan(path,Permit));
        if(version!=policyVersion)return null;
        foreach(var denied in modes.Where(pair=>pair.Value==Off).Select(pair=>pair.Key).ToArray())modes.Remove(denied);
        if(modes.Count==0){
            if(archiveSource==source)ArchiveStatus.Text="No permitted conversations selected. Existing copies are unchanged.";
            return null;
        }
        string Mode(string key)=>modes.GetValueOrDefault(key,Off);
        var full=modes.Keys.Where(k=>Mode(k)==Full).ToArray();
        var copies=new List<MigrationOriginal>();
        var snapshots=new List<(string scope,List<Evidence> data)>();
        if(full.Length>0){
            var chats=batch.Index.Chats.Values.Where(c=>Mode(c.Group)==Full).ToArray();
            var pending=full.SelectMany(group=>{
                var scope=HistoryScope(source,group);
                var policy=Policy(scope);
                bool linked=library.MigrationRoots.ContainsKey(scope);
                return Defaults.Keys.Where(name=>policy.Get(Memory)!=Off && policy.Get(name)==Ask &&
                    name is not (Chats or Write or Auto) &&
                    (name is Memory or Decisions or Issues || linked && name is Code or Layout or Status or Git or Diff ||
                     CodeHistory(source) && name is Commands or Agents or Diff));
            }).Distinct().ToArray();
            bool allowOnce=pending.Length>0 && desktop.Confirm(this,
                $"Allow these additional operations once across {full.Length:N0} full-migration projects? Off settings remain blocked. Declining still allows the history copy.\n\n"+string.Join("\n",pending),
                "Allow project data?");
            foreach(string group in full){
                string scope=HistoryScope(source,group);
                if(Policy(scope).Get(Memory)!=Off){
                    var data=await CollectEvidence(scope,Policy(scope).Copy(),false,default,batch,path,allowOnce);
                    if(data!=null)snapshots.Add((scope,data));
                }
            }
            long bytes=await Task.Run(()=>batch.Estimate(k=>Mode(k)==Full)+snapshots.Sum(p=>(long)JsonSerializer.SerializeToUtf8Bytes(p.data).Length));
            var originals=await Task.Run(()=>MigrationOriginal.Candidates(source,path,batch,chats));
            long raw=originals.Sum(o=>o.Size);
            string text=$"Full migration duplicates {chats.Length:N0} conversations for local use.\n\nEstimated local history and approved project data: {Space(bytes)} before compression. Existing archives and temporary files may require extra space.\n\n";
            if(raw>0)text+=$"Estimated total: {Space(bytes+raw)}. Includes a separate exact backup of {originals.Count:N0} source files ({Space(raw)} extra). These private backups can contain attachments and other sensitive data. They are not indexed or sent to the model.\n\n";
            if(originals.Count==0)text+="No individual original is eligible for removal from this import.\n\n";
            text+="Originals are kept. Only verified copies have a separate removal option. Continue?";
            if(!desktop.Confirm(this,text,"Full migration · storage warning"))return null;
            if(version!=policyVersion)return null;
            if(raw>0){
                string target=Path.Combine(Path.GetDirectoryName(storage)!,"History","Originals",Guid.NewGuid().ToString("N"));
                copies=await Task.Run(()=>MigrationOriginal.Backup(originals,target));
            }
        }
        if(version!=policyVersion)return null;
        var saved=await Task.Run(()=>archive.Commit(batch,Mode));
        foreach(var snapshot in snapshots)await SaveEvidence(snapshot.scope,snapshot.data,true);
        verifiedOriginals[source]=copies;
        return saved;
    }

    void RemovalOptions(string source)
    {
        if(!verifiedOriginals.TryGetValue(source,out var choices) || choices.Count==0)return;
        var remove=new Button{Content="⚠  Remove source file…",Foreground=Paint("#FF8188"),IsEnabled=!syncing && !exporting};
        remove.Click+=(_,_)=>Popup(remove,choices.Select<MigrationOriginal,(string,Action?)>(file=>(Path.GetFileName(file.PathName),(Action?)(()=>_=RemoveOriginal(source,file)))),
            "Choose one verified original. This permanently removes it from its original location.");
        Option("Verified originals",$"{choices.Count:N0} exact copies verified this session. Removing an original can break history in {source}. Keep it if you still use that app.",controlButton:remove);
    }

    async Task RemoveOriginal(string source,MigrationOriginal item)
    {
        if(syncing || exporting || !verifiedOriginals.TryGetValue(source,out var list) || !list.Contains(item))return;
        if(!ConfirmOriginal(item,false) || !ConfirmOriginal(item,true))return;
        try{
            await Task.Run(item.RemoveVerified);
            list.Remove(item);
            desktop.Notice(this,"Original removed. Verified copy retained at\n"+item.CopyPath,"Source removed");
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){
            desktop.Notice(this,"Nothing was removed. The original or backup changed, is in use, or could not be verified.","Removal blocked");
        }
        if(inSettings && PageTitle.Text==MigrationPage)Page(MigrationPage);
    }

    bool ConfirmOriginal(MigrationOriginal item,bool final)
    {
        var dialog=new Window{Owner=this,Title=final?"Final confirmation":"Remove original history file?",Width=550,
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};
        var body=new StackPanel();
        body.Children.Add(new TextBlock{Foreground=Paint("#FF8188"),TextWrapping=TextWrapping.Wrap,
            Text=final?"Permanently delete this original now? This cannot be undone.":"This removes one original history file. The source app may lose access to this history. Continue?"});
        body.Children.Add(new TextBox{Text=$"Original\n{item.PathName}\n\nVerified local copy\n{item.CopyPath}",
            IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=200,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new(0,12,0,18)});
        var row=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        var yes=new Button{Content="Yes",Background=Paint("#A62D37"),Foreground=Brushes.White,Margin=new(4)};
        var no=new Button{Content="No",IsCancel=true,Margin=new(4)};
        yes.Click+=(_,_)=>dialog.DialogResult=true;
        no.Click+=(_,_)=>dialog.DialogResult=false;
        row.Children.Add(final?yes:no);row.Children.Add(final?no:yes);
        body.Children.Add(row);
        StyleDialog(dialog,body);
        dialog.Loaded+=async (_,_)=>{
            no.Focus();
            if(final){
                yes.IsEnabled=false;
                await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime);
                if(dialog.IsVisible)yes.IsEnabled=true;
            }
        };
        return dialog.ShowDialog()==true;
    }
}
