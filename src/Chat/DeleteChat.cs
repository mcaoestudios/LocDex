using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace LocDex;

public partial class Shell
{
    bool ConfirmDelete(Chat chat)
    {
        var dialog=new Window {Owner=this,Title="Delete chat?",Width=464,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize};
        var body=new StackPanel();
        body.Children.Add(new TextBlock {Text=chat.Title,FontWeight=FontWeights.SemiBold,
            TextWrapping=TextWrapping.Wrap,MaxHeight=76,TextTrimming=TextTrimming.CharacterEllipsis});
        body.Children.Add(new TextBlock {Text="This chat and its saved attachment copies will be permanently deleted from LocDex. You cannot recover this chat after deletion.",
            Margin=new(0,12,0,10),TextWrapping=TextWrapping.Wrap});
        body.Children.Add(new TextBlock {Text="Original files and separate history archives will remain unchanged.",
            Foreground=Paint("#BBB"),TextWrapping=TextWrapping.Wrap});
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,20,0,0)};
        var cancel=new Button {Content="Cancel",IsCancel=true,MinWidth=78,Style=(Style)FindResource(typeof(Button))};
        var delete=new Button {Content="Delete chat",Background=Paint("#B52B36"),MinWidth=108,
            Margin=new(10,0,0,0),Style=(Style)FindResource(typeof(Button))};
        delete.Click+=(_,_)=>dialog.DialogResult=true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(delete);
        body.Children.Add(buttons);
        StyleDialog(dialog,body);
        dialog.Loaded+=(_,_)=>cancel.Focus();
        return dialog.ShowDialog()==true;
    }

    void DeleteChat(Chat chat)
    {
        bool Busy()=>copying || windowSends.Contains(chat) || BusyChat(chat);
        if(Busy()){desktop.Notice(this,"Finish the current operation or stop it before deleting this chat.","Delete chat");return;}
        if(!ConfirmDelete(chat) || Busy())return;
        int index=library.Chats.FindIndex(c=>ReferenceEquals(c,chat));
        if(index<0)return;
        library.Chats.RemoveAt(index);
        if(!Save()){library.Chats.Insert(index,chat);return;}

        foreach(var scope in chat.Learned.Select(n=>n.Scope).Distinct())
            if(!StoreLearning(scope))desktop.Notice(this,"The chat was deleted but its project memory could not be updated in "+memoryRoot,"Memory cleanup");
        bool current=ReferenceEquals(Current,chat);
        if(current)
        {
            StopPan();
            Prompt.Clear();
            pending.Clear();
            trail[position]=new Chat(chat.Folder,[]){General=chat.General};
        }
        for(int i=trail.Count-1;i>=0;i--)
        {
            if(!ReferenceEquals(trail[i],chat))continue;
            trail.RemoveAt(i);
            if(i<position)position--;
        }
        if(chatWindows.TryGetValue(chat,out var detached))detached.Close();
        recentJobs.RemoveAll(job=>ReferenceEquals(job.Chat,chat));
        if(alerted?.Chat==chat)alerted=null;
        RefreshTasks();
        popoutDrafts.Remove(chat);
        drafts.Remove(chat);
        failures.Remove(chat.Turns);
        if(panes.Remove(chat,out var state))
            foreach(var page in state.Items.Concat(state.Closed)){page.Browser?.Dispose();failures.Remove(page.SideMessages);}
        if(current)ShowChat(position);
        else {RefreshHistory();UpdateNavigation();}
        DrawTabs();
        if(inSettings)Page(PageTitle.Text);
        if(!RemoveChatCopies(chat))
            desktop.Notice(this,"The chat was deleted, but some saved attachment copies could not be removed.","Attachment cleanup");
    }

    bool RemoveChatCopies(Chat chat)
    {
        var retained=library.Chats.SelectMany(c=>c.Turns.Concat(c.FollowUps)).Select(t=>t.AttachmentId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool complete=true;
        foreach(var group in chat.Turns.Concat(chat.FollowUps).Where(t=>t.AttachmentId!=null).GroupBy(t=>t.AttachmentId!,StringComparer.OrdinalIgnoreCase))
        {
            if(retained.Contains(group.Key))continue;
            if(!Guid.TryParseExact(group.Key,"N",out _)){complete=false;continue;}
            var folder=Path.Combine(FileRoot,group.Key);
            try
            {
                if(!Directory.Exists(folder))continue;
                if(File.GetAttributes(FileRoot).HasFlag(FileAttributes.ReparsePoint) ||
                    File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)){complete=false;continue;}
                foreach(string name in group.SelectMany(t=>t.Files))
                {
                    if(string.IsNullOrWhiteSpace(name) || name!=Path.GetFileName(name) || name.EndsWith('.') ||
                       name.EndsWith(' ') || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0){complete=false;continue;}
                    File.Delete(AppPaths.Attachment(FileRoot,group.Key,name));
                }
                // Never remove unlisted files, including work added to the folder later.
                if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){complete=false;}
        }
        return complete;
    }
}
