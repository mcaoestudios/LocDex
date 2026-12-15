using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{
    string? archiveSource;
    ArchiveIndex archiveIndex=new();
    ArchiveEntry? reading;
    List<ArchiveLine> archiveLines=[];
    readonly HashSet<string> expandedGroups=[];
    ScrollViewer ArchiveReader=>(ScrollViewer)ArchiveThread.Template.FindName("Reader",ArchiveThread);
    void ResetReader()
    {
        StopPan();
        ClearRange();
        numbered=[];
        ArchiveThread.ItemsSource=null;
        ArchiveThread.Visibility=Visibility.Collapsed;
        ArchiveScroll.Visibility=Visibility.Visible;
        ArchiveScroll.ScrollToTop();
    }
    string? importingSource;
    bool syncing=>importingSource!=null;
    readonly Dictionary<string,ArchiveStore> historyStores=[];
    ArchiveStore ArchiveFor(string source)
    {
        if(!historyStores.TryGetValue(source,out var store))
            historyStores[source]=store=new(Path.Combine(Path.GetDirectoryName(storage)!,"History"),source);
        return store;
    }

    void OpenArchive(string source)
    {
        StopVoice();
        Dismiss();
        CloseSearch(this,new());
        if(running!=null || copying || connecting){desktop.Notice(this,"Finish the active request first.","History");return;}
        if(archiveSource==null)
        {
            ResetChoices();
            accessMode=0;
            RefreshAccess();
            Desk.Visibility=Nav.Visibility=AddFolder.Visibility=Visibility.Collapsed;
            Back.IsEnabled=Forward.IsEnabled=false;
            MenuBar.IsEnabled=false;
            ArchiveView.Visibility=ArchiveNav.Visibility=Visibility.Visible;
        }
        archiveSource=source;
        ModeText.Text=source+" history";
        ModeIcon.Text="\uE81C";
        HistoryTitle.Text="Projects and chats";
        SyncHistory.Content=source=="Claude Code"?"Refresh Claude Code":source=="Codex"?"Refresh from local Codex":"Import "+source+" ZIP or JSON…";
        ArchiveQuery.Clear();
        expandedGroups.Clear();
        try{UseIndex(ArchiveFor(source).Index());}
        catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            UseIndex(new());ArchiveStatus.Text="Unable to open the retained archive. Original data is unchanged.";
        }
        ArchiveQuery.Focus();
        if(library.HistorySync.OnLibrary)QueueHistorySync(source);
    }
    void CloseArchive(object sender,RoutedEventArgs e)
    {
        if(archiveSource==null)return;
        archiveSource=null;
        reading=null;
        archiveIndex=new();archiveLines=[];
        ResetReader();
        ArchiveMessages.Children.Clear();
        ArchiveView.Visibility=ArchiveNav.Visibility=Visibility.Collapsed;
        Desk.Visibility=Nav.Visibility=Visibility.Visible;
        MenuBar.IsEnabled=true;
        UpdateMode();RefreshHistory();UpdateNavigation();
        Prompt.Focus();
    }
    void UseIndex(ArchiveIndex index)
    {
        archiveIndex=index;
        archiveLines=[];reading=null;
        ArchiveMessages.Children.Clear();
        ContinueCode.Visibility=ContinueHistory.Visibility=Visibility.Collapsed;
        ResetReader();
        ArchiveTitle.Text=archiveSource+" history";
        ArchiveStatus.Text=index.Chats.Count==0?(CodeHistory(archiveSource!)?
            "Refresh to retain local projects and conversations in LocDex.":$"Choose your local {archiveSource} export. This library is separate from LocDex Chat."):
            $"{index.Chats.Count:N0} chats  ·  {index.Chats.Values.Sum(c=>c.Count):N0} messages  ·  {(index.Chats.Keys.Any(ArchiveFor(archiveSource!).IsLive)?"Includes live history":"Saved locally")} {index.LastSync:g}";
        var latest=index.Chats.Values.OrderByDescending(c=>c.Updated).FirstOrDefault();
        if(latest!=null)expandedGroups.Add(latest.Group);
        DrawArchiveList();
        if(latest==null)return;
        ArchiveMessages.Children.Add(new TextBlock {Text="Recently updated",FontSize=18,Margin=new(6,14,0,14)});
        foreach(var entry in index.Chats.Values.OrderByDescending(c=>c.Updated).Take(12))
        {
            var row=Row("\uE8BD",entry.Title,()=>ReadArchive(entry),entry.Title);
            row.Height=40;
            ArchiveMessages.Children.Add(row);
        }
    }
    async void SyncArchive(object sender,RoutedEventArgs e)
    {
        if(archiveSource is {} source)await ImportHistory(source);
    }

    void FilterArchive(object sender,TextChangedEventArgs e)
    {
        HistoryHint.Visibility=ArchiveQuery.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(archiveSource!=null)DrawArchiveList();
    }

    string ArchiveOrderKey(string? group)=>archiveSource+"/"+(group??"");
    int ArchivePositionOf(string? group,string key)=>library.HistoryOrder.GetValueOrDefault(ArchiveOrderKey(group))?.IndexOf(key)??-1;
    void DrawArchiveList()
    {
        History.Children.Clear();
        string term=ArchiveQuery.Text.Trim();
        bool Match(string value)=>value.Contains(term,StringComparison.OrdinalIgnoreCase);
        foreach(var (id,group) in archiveIndex.Projects.OrderByDescending(p=>p.Value.Pinned).ThenBy(p=>ArchivePositionOf(null,p.Key)).ThenBy(p=>p.Value.Name))
        {
            var rows=OrderedHistory(id).Where(c=>Match(group.Name)||Match(c.Title)).ToList();
            if(rows.Count==0 && !Match(group.Name))continue;
            bool expanded=term.Length>0 || expandedGroups.Contains(id);
            var folder=Row(expanded?"\uE70D":"\uE76C",group.Name+"  ·  "+rows.Count,()=>{
                if(!expandedGroups.Remove(id))expandedGroups.Add(id);
                DrawArchiveList();
            },group.Name+"\n"+string.Join("\n",group.Folders));
            AddArchiveRow(folder,id,null);
            if(!expanded)continue;
            foreach(var entry in rows)
            {
                var item=Row(entry.Archived?"\uE7B8":entry.Pinned?"\uE718":"",entry.Title,()=>ReadArchive(entry),
                    (entry.Archived?"Archived · ":"")+entry.Title);
                item.Padding=new(30,0,6,0);
                item.Height=library.Compact?26:32;
                if(reading==entry)item.Background=Paint("#303030");
                AddArchiveRow(item,id,entry);
            }
        }
    }

    void ReadArchive(ArchiveEntry entry)
    {
        if(archiveSource==null || !AllowArchiveRead(archiveSource,entry.Group))return;
        try{archiveLines=ArchiveFor(archiveSource).Lines(entry.Id);}
        catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {ArchiveStatus.Text="Could not open this conversation.";return;}
        reading=entry;
        expandedGroups.Add(entry.Group);
        DrawArchiveList();
        ArchiveTitle.Text=entry.Title;
        ContinueHistory.Visibility=archiveLines.Any(m=>m.Role=="You")?Visibility.Visible:Visibility.Collapsed;
        ContinueCode.Visibility=CodeHistory(archiveSource) && ContinueHistory.Visibility==Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
        StopPan();
        ArchiveScroll.Visibility=Visibility.Collapsed;
        ArchiveThread.Visibility=Visibility.Visible;
        ClearRange();
        BindArchiveRows();
        if(library.HistorySync.OnChat)QueueHistorySync(archiveSource);
    }

    void BindArchiveRows()
    {
        int number=0;
        var rows=archiveLines.Select(line=>new HistoryRow(line,line.Role=="Progress"?0:++number)).ToArray();
        numbered=rows.Where(row=>row.Number>0).ToArray();
        var entry=reading!;
        ArchiveStatus.Text=archiveIndex.Projects[entry.Group].Name+"  ·  "+(entry.Archived?"Archived  ·  ":"")+
            (numbered.Length==0?"No saved messages":$"Read only  ·  {numbered.Length:N0} messages  ·  Drag numbers to select");
        ArchiveThread.ItemsSource=rows;
        ArchiveThread.ApplyTemplate();
        EnablePan(ArchiveReader);
        ArchiveReader.ScrollToEnd();
    }

    void CopyRange(object sender,RoutedEventArgs e)
    {
        if(reading==null || !RangeApply.IsEnabled || RangePanel.Visibility!=Visibility.Visible)return;
        if(archiveSource==null || Policy(HistoryScope(archiveSource,reading.Group)).Get(MigrationPolicy.Chats)==MigrationPolicy.Off)return;
        var recent=numbered[(rangeFirst-1)..rangeLast];
        string? folder=null;
        if(rangeCode)
        {
            var locations=archiveIndex.Projects[reading.Group].Folders;
            folder=OrderedProjects.FirstOrDefault(key=>locations.Contains(Primary(key),StringComparer.OrdinalIgnoreCase));
            if(folder==null)
            {
                var selected=desktop.PickFolders(this,new OpenFolderDialog {Title="Choose a working folder for the new Code chat"}).FirstOrDefault();
                if(selected==null)return;
                folder=selected;
            }
            if(!desktop.Confirm(this,"Continue with project tools in this folder?\n\n"+Primary(folder)+"\n\nOnly continue conversations you trust.","Continue in Code"))return;
        }
        var copy=new Chat(folder??"",recent.Select(m=>new Turn(m.Text,[],Model:m.Role=="You"?null:m.Role)).ToList()){General=folder==null,CustomTitle=reading.Title,Origin=HistoryOrigin.From(archiveSource!,reading.Id,archiveLines),MigrationScope=HistoryScope(archiveSource!,reading.Group),ImportedCount=recent.Length};
        bool added=folder!=null && !library.Projects.Contains(folder);
        bool unhidden=folder!=null && library.Hidden.Remove(folder);
        if(added)library.Projects.Add(folder!);
        library.Chats.Insert(0,copy);
        if(!Save())
        {
            library.Chats.Remove(copy);
            if(added)library.Projects.Remove(folder!);
            if(unhidden)library.Hidden.Add(folder!);
            return;
        }
        CloseArchive(this,new());Open(copy);
    }
}
