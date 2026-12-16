using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace LocDex;
public partial class Shell
{
    readonly Dictionary<Chat,Action> popoutRefresh=new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Chat,(string text,string[] files)> popoutDrafts=new(ReferenceEqualityComparer.Instance);
    readonly HashSet<Chat> windowSends=new(ReferenceEqualityComparer.Instance);
    void RefreshPopout(Chat chat)=>popoutRefresh.GetValueOrDefault(chat)?.Invoke();

    Window BuildChatWindow(Chat chat)
    {
        var panel=new DockPanel {Margin=new(20)};
        var window=new Window {Title=chat.Title,Width=740,Height=680,MinWidth=380,MinHeight=320,
            Background=Paint("#181818"),Foreground=Paint("#EEE"),Content=panel,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        window.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/LocDex;component/src/UI/DialogControls.xaml",UriKind.Relative)});
        var bottom=new StackPanel();
        DockPanel.SetDock(bottom,Dock.Bottom);
        panel.Children.Add(bottom);
        var status=new TextBlock {Foreground=Paint("#AAA"),TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,8)};
        var queued=new StackPanel();
        bottom.Children.Add(new ScrollViewer{Content=queued,MaxHeight=125,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var attachments=new WrapPanel();
        var prompt=new TextBox {TextWrapping=TextWrapping.Wrap,MinHeight=65,MaxHeight=160,AcceptsReturn=true,
            Background=Paint("#252525"),Padding=new(12),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontSize=15,ToolTip="Message"};
        var bar=new DockPanel {Margin=new(0,8,0,0),LastChildFill=false};
        var send=new Button {Content="Send",MinWidth=72,Background=Paint("#363636")};
        var add=new Button {Content="Attach files…"};
        var main=new Button {Content="Open in main window"};
        DockPanel.SetDock(send,Dock.Right);
        bar.Children.Add(send);bar.Children.Add(add);bar.Children.Add(main);
        bottom.Children.Add(status);bottom.Children.Add(attachments);bottom.Children.Add(prompt);bottom.Children.Add(bar);
        var view=ChatMessage("");
        view.Style=(Style)FindResource("ChatText");
        view.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        panel.Children.Add(view);
        view.Loaded+=(_,_)=>{view.ApplyTemplate();if(view.Template.FindName("PART_ContentHost",view) is ScrollViewer scroll)EnablePan(scroll);};
        var files=new List<string>();
        if(popoutDrafts.Remove(chat,out var draft)){prompt.Text=draft.text;files.AddRange(draft.files);}
        var composer=new FollowComposer(new(chat),prompt,send,files,Chips);
        void UpdateButton()=>send.Content=ShowStop(Active(chat.Turns),prompt,files)?"Stop":"Send";
        prompt.TextChanged+=(_,_)=>UpdateButton();
        void Chips()
        {
            UpdateButton();
            attachments.Children.Clear();
            foreach(var path in files)
            {
                var chip=new Button {Content=Path.GetFileName(path)+"  ×",ToolTip=path};
                chip.Click+=(_,_)=>{files.Remove(path);Chips();};
                attachments.Children.Add(chip);
            }
        }
        Chips();
        add.Click+=(_,_)=>{
            if(!library.AllowFiles){desktop.Notice(window,"Enable file attachments in Settings → Chat & files.","Attachments");return;}
            foreach(var path in desktop.PickFiles(window,new OpenFileDialog {Multiselect=true,Title="Attach files"}))
                if(!files.Any(p=>Path.GetFileName(p).Equals(Path.GetFileName(path),StringComparison.OrdinalIgnoreCase)))files.Add(path);
            Chips();
        };
        int count=-1,streamed=0;
        Job? last=null;
        void Refresh()
        {
            var job=Active(chat.Turns);
            bool changed=count!=chat.Turns.Count || job!=last;
            bool follow=changed || view.VerticalOffset+view.ViewportHeight>=view.ExtentHeight-3;
            if(changed)
            {
                count=chat.Turns.Count;
                last=job;
                streamed=0;
                view.Text=Transcript(chat)+(job==null?"":"\n\n"+job.Model+"\n");
            }
            if(job!=null && job.Reply.Text.Length>streamed)
            {
                view.AppendText(job.Reply.Text[streamed..]);
                streamed=job.Reply.Text.Length;
            }
            if(follow)view.ScrollToEnd();
            window.Title=chat.Title;
            UpdateButton();
            ShowQueue(composer.Target,queued);
            main.Content=job?.Return!=null?"Continue in workspace":"Open in main window";
            status.Text=job?.Return!=null?"This request needs the main workspace.":job?.Status??(failures.TryGetValue(chat.Turns,out var failure)?failure.Split('\n')[0]:selected??"Local chat");
            send.IsEnabled=job!=null || (Available(chat) && !windowSends.Contains(chat));
        }
        popoutRefresh.Add(chat,Refresh);
        main.Click+=(_,_)=>{
            if(!Available(chat)){desktop.Notice(window,"Restore this chat or project to continue.","Chat unavailable");return;}
            if(pendingReview!=null || copying)return;
            if(archiveSource!=null)CloseArchive(this,new());
            if(inSettings)ReturnToChat(this,new());
            OpenFromTray();Open(chat);RevealComposer();
        };
        send.Click+=async(_,_)=>{
            if(Active(chat.Turns) is {} active){SendOrStop(composer,active);return;}
            if(!Available(chat) || copying || connecting || stoppingEngine || (files.Count==0 && string.IsNullOrWhiteSpace(prompt.Text)) || !windowSends.Add(chat))return;
            bottom.IsEnabled=false;
            try
            {
                if(useBasalt && selected==null){await Connect();if(selected==null){status.Text=connection;return;}}
                var turn=await SaveTurn(chat,prompt.Text,files.ToArray());
                if(turn==null)return;
                if(!Available(chat) || !library.Chats.Contains(chat) || Active(chat.Turns)!=null){RollbackCopies(turn);return;}
                chat.Turns.Add(turn);
                if(!Save()){chat.Turns.RemoveAt(chat.Turns.Count-1);RollbackCopies(turn);return;}
                prompt.Clear();files.Clear();Chips();
                if(Current==chat)ShowChat(position);
                else RefreshHistory();
            }
            finally{windowSends.Remove(chat);bottom.IsEnabled=true;Refresh();}
            await Generate(chat.Turns,owner:chat);
            Refresh();
        };
        prompt.PreviewKeyDown+=(_,e)=>{
            if(FollowUpKey(e,composer))return;
            if(e.Key!=Key.Enter || Keyboard.Modifiers!=(NeedsControl(prompt.Text)?ModifierKeys.Control:ModifierKeys.None))return;
            e.Handled=true;
            if(send.IsEnabled && Active(chat.Turns)==null)send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        window.Closing+=(_,e)=>{
            if(windowSends.Contains(chat)){e.Cancel=true;return;}
            if(prompt.Text.Length>0 || files.Count>0)popoutDrafts[chat]=(prompt.Text,files.ToArray());
        };
        window.Activated+=(_,_)=>Refresh();
        window.Loaded+=(_,_)=>prompt.Focus();
        return window;
    }
}
