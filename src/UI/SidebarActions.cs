using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LocDex;

public partial class Shell
{
    IEnumerable<Chat> ProjectChats(string key)=>library.Chats.Where(c=>!c.General && !c.Archived && c.Folder==key);

    void MarkRead(Chat chat)
    {
        if(!chat.Unread)return;
        chat.Unread=false;
        if(!Save())chat.Unread=true;
        RefreshHistory();
    }

    void ArchiveProject(string key)
    {
        var chats=ProjectChats(key).ToArray();
        if(chats.Length==0){desktop.Notice(this,"There are no active chats in this project.","Archive chats");return;}
        if(chats.Any(BusyChat) || (copying && Current.Folder==key))
        {desktop.Notice(this,"Finish the active request before archiving these chats.","Archive chats");return;}
        if(!desktop.Confirm(this,$"Archive {chats.Length} chats in “{NameOf(key)}”? You can restore them in Settings → Archived chats.","Archive chats"))return;
        foreach(var chat in chats){chat.AllowWebForChat=false;chat.Archived=true;}
        if(!Save()){foreach(var chat in chats)chat.Archived=false;return;}
        if(chats.Contains(Current))New(key);
        RefreshHistory();
        UpdateNavigation();
    }

    void MoveChat(Chat chat,string key)
    {
        if(BusyChat(chat) || copying){desktop.Notice(this,"Finish the active request before moving this chat.","Move to project");return;}
        if(chat.General && !desktop.Confirm(this,$"Move this chat to “{NameOf(key)}” in LocDex Code? Project tools will be available for future requests.","Move to project"))return;
        var prior=(chat.Folder,chat.General,chat.SidebarOrder);
        chat.AllowWebForChat=false;
        chat.Folder=key;
        chat.General=false;
        chat.SidebarOrder=null;
        if(!Save()){(chat.Folder,chat.General,chat.SidebarOrder)=prior;return;}
        collapsedProjects.Remove(key);
        if(ReferenceEquals(chat,Current))
        {
            accessMode=0;
            Folder.ToolTip=Primary(key);
            UpdateMode();
            RenderSummary();
        }
        RefreshHistory();
        UpdateNavigation();
    }

    bool AskSidebar(string title,Control content,string confirm,Func<bool> valid)
    {
        var body=new StackPanel();
        body.Children.Add(content);
        var dialog=new Window {Owner=this,Title=title,Width=450,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,14,0,0)};
        var accept=new Button {Content=confirm,IsDefault=true,Background=Paint("#444"),Style=(Style)FindResource(typeof(Button))};
        buttons.Children.Add(new Button {Content="Cancel",IsCancel=true,Style=(Style)FindResource(typeof(Button))});
        buttons.Children.Add(accept);
        accept.Click+=(_,_)=>{if(valid())dialog.DialogResult=true;else content.Focus();};
        body.Children.Add(buttons);
        StyleDialog(dialog,body);
        dialog.Loaded+=(_,_)=>content.Focus();
        return dialog.ShowDialog()==true;
    }

    void ChooseBranch(Chat chat)
    {
        var list=new ListBox {Height=270,Background=Paint("#242424"),BorderThickness=new(0),
            Foreground=Paint("#EEE"),ItemsSource=chat.Turns.Select((t,i)=>{
                string text=t.Text.Length==0?string.Join(", ",t.Files):t.Text;
                return $"#{i+1}  {t.Model??"You"}   "+text[..Math.Min(100,text.Length)].Replace('\n',' ').Replace('\r',' ');
            }).ToArray(),SelectedIndex=chat.Turns.Count-1};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        list.Loaded+=(_,_)=>list.ScrollIntoView(list.SelectedItem);
        if(AskSidebar("Branch through message",list,"Create branch",()=>list.SelectedIndex>=0))
            BranchChat(chat,list.SelectedIndex+1);
    }

    void BranchChat(Chat chat,int count)
    {
        if(count<1 || count>chat.Turns.Count)return;
        var branch=new Chat(chat.Folder,chat.Turns.Take(count).ToList()){
            General=chat.General,CustomTitle="Branch · "+chat.Title,Section=chat.Section,
            Origin=chat.Origin.Copy(),MigrationScope=chat.MigrationScope,ImportedCount=Math.Min(count,chat.ImportedCount)};
        library.Chats.Insert(0,branch);
        if(!Save()){library.Chats.RemoveAt(0);return;}
        Open(branch);
    }

    readonly Dictionary<Chat,Window> chatWindows=new(ReferenceEqualityComparer.Instance);
    void OpenChatWindow(Chat chat)
    {
        MarkRead(chat);
        if(chatWindows.TryGetValue(chat,out var existing))
        {
            if(existing.WindowState==WindowState.Minimized)existing.WindowState=WindowState.Normal;
            existing.Activate();
            return;
        }
        var window=BuildChatWindow(chat);
        window.Closed+=(_,_)=>{chatWindows.Remove(chat);popoutRefresh.Remove(chat);};
        chatWindows.Add(chat,window);
        window.Show();
        RefreshPopout(chat);
    }
}
