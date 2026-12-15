using System.Windows;

namespace LocDex;

public partial class Shell
{
    void RecoverOrigins(string source,ArchiveIndex before){
        bool changed=false;
        foreach(var chat in library.Chats.Where(c=>c.Origin.Id=="" && c.ImportedCount>0 && c.ImportedCount<=c.Turns.Count &&
            c.MigrationScope?.StartsWith(source+"/",StringComparison.Ordinal)==true)){
            if(Policy(chat.MigrationScope!).Get(MigrationPolicy.Chats)!=MigrationPolicy.On)continue;
            var matches=before.Chats.Values.Where(e=>HistoryScope(source,e.Group)==chat.MigrationScope && e.Title==chat.CustomTitle).Take(2).ToArray();
            if(matches.Length!=1)continue;
            var entry=matches[0];
            var lines=ArchiveFor(source).Lines(entry.Id).Where(l=>l.Role!="Progress").ToArray();
            var copied=chat.Turns.Take(chat.ImportedCount).Select(t=>new ArchiveLine(t.Model??"You",t.Text)).ToArray();
            if(!lines.Select((line,i)=>(line,i)).Any(p=>p.line==copied[0] && lines.Skip(p.i).Take(copied.Length).SequenceEqual(copied)))continue;
            var origin=chat.Origin;
            origin.Source=source;origin.Id=entry.Id;origin.Count=lines.Length;origin.Prefix=HistoryOrigin.Digest(lines);
            changed=true;
        }
        if(changed)Save();
    }

    Chat? checkedChat;
    void NotifySourceChanges(string source,ArchiveIndex saved){
        if(position>=0 && Current.Origin.Source==source)ShowSourceUpdate(false,saved);
    }

    ArchiveLine[]? PendingMessages(Chat chat,ArchiveIndex? index,out bool conflict,out HistoryOrigin? next){
        next=null;
        conflict=false;
        var origin=chat.Origin;
        if(!ImportSources.Contains(origin.Source) || chat.MigrationScope==null ||
            Policy(chat.MigrationScope).Get(MigrationPolicy.Chats)!=MigrationPolicy.On)return null;
        try{
            var store=ArchiveFor(origin.Source);
            index??=store.Index();
            if(!index.Chats.TryGetValue(origin.Id,out var entry) || HistoryScope(origin.Source,entry.Group)!=chat.MigrationScope)return null;
            var visible=store.Lines(origin.Id).Where(l=>l.Role!="Progress").ToArray();
            conflict=origin.Count<0 || visible.Length<origin.Count || HistoryOrigin.Digest(visible.Take(origin.Count))!=origin.Prefix;
            if(!conflict && visible.Length>origin.Count)next=HistoryOrigin.From(origin.Source,origin.Id,visible);
            return conflict?null:visible[origin.Count..];
        }catch(Exception ex) when(ex is not OutOfMemoryException){return null;}
    }

    void ShowSourceUpdate(bool switched,ArchiveIndex? index=null){
        if(position<0)return;
        var chat=Current;
        if(!switched && index==null && ReferenceEquals(checkedChat,chat))return;
        checkedChat=chat;
        SourceUpdate.Visibility=Visibility.Collapsed;
        var source=chat.Origin.Source;
        if(source=="")return;
        if(switched && library.HistorySync.OnChat && CodeHistory(source))QueueHistorySync(source);
        var pending=PendingMessages(chat,index,out var conflict,out _);
        if(!conflict && pending is not {Length:>0})return;
        SourceUpdateText.Text=conflict?$"Earlier messages changed in {source}. Review the original separately.":
            $"{source} has {pending!.Length:N0} new message{(pending.Length==1?"":"s")}.";
        ReviewUpdate.Content=conflict?"View original":"Review";
        SourceUpdate.Visibility=Visibility.Visible;
    }

    void ReviewSourceUpdate(object sender,RoutedEventArgs e){
        var chat=Current;
        bool Busy()=>BusyChat(chat) || windowSends.Contains(chat) || voiceChat!=null || copying || syncing;
        if(Busy()){desktop.Notice(this,"Finish the active request or import first.","History update");return;}
        var origin=chat.Origin;
        var pending=PendingMessages(chat,null,out var conflict,out _);
        if(conflict){
            OpenArchive(origin.Source);
            if(archiveIndex.Chats.TryGetValue(origin.Id,out var entry))ReadArchive(entry);
            return;
        }
        checkedChat=null;
        if(pending is not {Length:>0}){ShowSourceUpdate(false);return;}
        var preview=string.Join("\n\n",pending.Take(3).Select(l=>l.Role+" — "+(l.Text.Length>150?l.Text[..150]+"…":l.Text)));
        if(!desktop.Confirm(this,$"{preview}\n\nAppend all {pending.Length:N0} new messages after your local replies? Your draft and existing messages will stay intact.","Update from "+origin.Source))return;
        if(!ReferenceEquals(chat,Current) || Busy() || PendingMessages(chat,null,out _,out var next) is not {} latest || next==null || !latest.SequenceEqual(pending)){
            ShowSourceUpdate(true);return;
        }
        var oldCount=origin.Count;
        var oldDigest=origin.Prefix;
        chat.Turns.AddRange(pending.Select(l=>new Turn(l.Text,[],Model:l.Role=="You"?null:l.Role)));
        origin.Count=next.Count;origin.Prefix=next.Prefix;
        if(!Save()){
            chat.Turns.RemoveRange(chat.Turns.Count-pending.Length,pending.Length);
            origin.Count=oldCount;origin.Prefix=oldDigest;return;
        }
        checkedChat=null;
        ShowChat(position);
        RefreshPopout(chat);
    }
}
