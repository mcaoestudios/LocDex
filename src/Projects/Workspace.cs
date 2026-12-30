using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{

    void ModeMenu(object sender,RoutedEventArgs e)
    {
        Dismiss();
        var list=new StackPanel{MinWidth=264};
        list.Children.Add(new TextBlock{Text="Show in sidebar",FontSize=12,Margin=new(9,6,9,9),Foreground=Paint("#ACACAC")});
        Button Add(string name,bool selected,Action action,string? source=null){
            var row=new DockPanel();
            if(source!=null){
                var sync=new Button{Content="\uE895",Style=(Style)FindResource("Icon"),Width=34,
                    ToolTip=CodeHistory(source)?"Sync "+source+" history":"Import newer "+source+" export",IsEnabled=!syncing && !exporting};
                System.Windows.Automation.AutomationProperties.SetName(sync,(string)sync.ToolTip);
                sync.Click+=async (_,_)=>{Dismiss();await ImportHistory(source,fromPicker:true);};
                DockPanel.SetDock(sync,Dock.Right);
                row.Children.Add(sync);
            }
            var body=new DockPanel();
            if(selected){
                var check=new TextBlock{Text="✓",Foreground=Paint("#AAAAAA"),Margin=new(10,0,0,0)};
                DockPanel.SetDock(check,Dock.Right);body.Children.Add(check);
            }
            body.Children.Add(new TextBlock{Text=name});
            var item=new Button{Content=body,HorizontalContentAlignment=HorizontalAlignment.Stretch,Style=(Style)FindResource(typeof(Button))};
            item.Click+=(_,_)=>{Dismiss();action();};
            row.Children.Add(item);
            list.Children.Add(row);
            return item;
        }
        var first=Add("LocDex Code",archiveSource==null && !Current.General,()=>SwitchMode(false));
        Add("LocDex Chat",archiveSource==null && Current.General,()=>SwitchMode(true));
        list.Children.Add(new Border{Background=Paint("#414141"),Height=1,Margin=new(4,5,4,5)});
        foreach(var source in ImportSources)Add(source+" history",archiveSource==source,()=>OpenArchive(source),source);
        ShowPicker((UIElement)sender,list);
        first.Focus();
    }
    void SwitchMode(bool general)
    {
        if(archiveSource!=null)CloseArchive(this,new());
        if (Current.General==general) return;
        if (!general && !OrderedProjects.Any()) {ProjectDialog(); return;}

        var last=trail.Take(position+1).LastOrDefault(t=>t.General==general && (general || !library.Hidden.Contains(t.Folder)) && !t.Archived);
        if(last==null) Start(general); else Open(last);
    }
    static string Branch(string folder)
    {
        try
        {
            var file=Path.Combine(folder,".git","HEAD");
            if (File.Exists(file) && new FileInfo(file).Length<1024)
            {
                string head=File.ReadAllText(file).Trim();
                if(head.StartsWith("ref: refs/heads/")) return " · "+head[16..];
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        return "";
    }
    void UpdateMode()
    {
        if(queuedModel is {} next && (!ReferenceEquals(Current,next.chat) || Current.Folder!=next.folder))ClearQueuedModel();
        RefreshAccess();
        bool general=Current.General;
        if(archiveSource!=null)return;
        ModeText.Text=general?"LocDex Chat":"LocDex Code";
        ModeIcon.Text=general?"\uE8BD":"\uE943";
        HistoryTitle.Text=general ? "Chats" : "Projects";
        Heading.Text=Current.Temporary?"Temporary chat":general ? "What can I help with?" : "What should we build in";
        Hint.Text=general ? "Ask anything" : "Ask LocDex to do anything";
        AddFolder.Visibility=ProjectPicker.Visibility=Access.Visibility=general ? Visibility.Collapsed : Visibility.Visible;
        Project.Text=Folder.Text=general ? "" : NameOf(Current.Folder);
        if (!general && library.ShowBranch) Folder.Text+=Branch(Primary(Current.Folder));
        ConversationTitle.Text=Current.Temporary?"Temporary chat":Current.Turns.Count==0?"":Current.Title;
        DrawTabs();
        Responsive();
    }
    static string Transcript(Chat chat)=>string.Join("\n\n",chat.Turns.Select(t=>
        string.Join("\n",new[]{t.Model==null?t.Text:t.Model+"\n"+t.Text}.Concat(t.Files.Select(f=>"[Attachment: "+f+"]")).Where(x=>x.Length>0))));
    static string Digest(Chat chat)
    {
        var excerpts=chat.Turns.Select(t=>t.Text.Split(['\n','.','?','!'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if(excerpts.Count>5) excerpts=[excerpts[0],..excerpts.TakeLast(4)];
        var files=chat.Turns.SelectMany(t=>t.Files).ToList();
        return $"{(chat.General?"Chat":"Code")} · {chat.Turns.Count} messages · {files.Count} attachments\n\n"+
            string.Join("\n\n",excerpts.Select(x=>"• "+(x.Length>200 ? x[..197]+"…" : x)))+
            (files.Count>0 ? "\n\nFiles\n"+string.Join("\n",files) : "");
    }
    void SummaryClick(object sender,RoutedEventArgs e)=>ToggleSummary();
    void ShareClick(object sender,RoutedEventArgs e)=>ShareConversation();
    void ShareConversation()
    {
        if(Current.Turns.Count==0) { desktop.Notice(this,"Save a message first. Drafts stay private.","Share"); return; }
        Export("Share chat",Transcript(Current),"Review before sharing. Includes filenames only. Nothing is uploaded.",Current);
    }
    void RefreshWebButton()
    {
        if(position<0)return;
        bool allowed=library.AllowResearchRequests && Current.AllowWebForChat;
        WebButton.Content=!library.AllowResearchRequests?"Web · Off":allowed?"Web · Allowed":
            accessMode==2?"Web · Full":accessMode==1?"Web · Review":"Web · Ask";
        WebButton.ToolTip="Web research · "+(allowed?"Allowed for this chat":library.AllowResearchRequests?"On":"Off")+
            "\nBrowser automation · "+(library.AllowAutomationRequests?"On":"Off")+"\nChange web permissions";
    }

    void SetChatWeb(Chat chat,bool allow)
    {
        if(!ReferenceEquals(chat,Current) || !library.AllowResearchRequests)return;
        chat.WebPermissionRevision++;
        chat.AllowWebForChat=allow;
        if(!chat.Temporary && library.Chats.Contains(chat) && !Save() && allow)chat.AllowWebForChat=false;
        RefreshWebButton();
    }

    void BrowserSettings(object sender,RoutedEventArgs e)
    {
        var chat=Current;
        bool enabled=library.AllowResearchRequests;
        string normal=accessMode==0?"Ask for approval":"Use project permissions";
        Popup(sender,[
            (normal+(enabled && !chat.AllowWebForChat?"\t✓":""),enabled?()=>SetChatWeb(chat,false):null),
            ("Allow for this chat"+(enabled && chat.AllowWebForChat?"\t✓":""),enabled?()=>SetChatWeb(chat,true):null),
            ("-",null),("Permission settings…",()=>Page(WebSettings))
        ],enabled?"Allow searches and HTTPS page reads across sites without asking again in this chat. Queries and page addresses are sent to providers and websites.":
            "Web research is off. Turn it on in Permission settings to choose access for this chat.");
    }

    void ToggleWebResearch()
    {
        library.AllowResearchRequests=!library.AllowResearchRequests;
        if(library.AllowResearchRequests)return;
        foreach(var chat in library.Chats.Concat(trail).Concat(jobs.Values.Select(j=>j.Chat)).Concat(chatWindows.Keys)
            .Distinct<Chat>(ReferenceEqualityComparer.Instance))
        {
            chat.AllowWebForChat=false;
            chat.WebPermissionRevision++;
        }
        foreach(var job in jobs.Values)job.FinishResearch?.Invoke();
        if(researchChat!=null){
            Active(researchChat.Turns)?.FinishResearch?.Invoke();
            EndResearch();
        }
    }
    void Export(string title,string content,string description,Chat? share=null)
    {
        var panel=new DockPanel {Margin=new(18)};
        var note=new TextBlock {Text=description, TextWrapping=TextWrapping.Wrap, Foreground=Paint("#BBBBBB"), Margin=new(0,0,0,12)};
        DockPanel.SetDock(note,Dock.Top);
        panel.Children.Add(note);
        var bar=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,14,0,0)};
        DockPanel.SetDock(bar,Dock.Bottom);
        panel.Children.Add(bar);
        var area=new TextBox {Text=content, TextWrapping=TextWrapping.Wrap,AcceptsReturn=true, Background=Paint("#242424"),
            Foreground=Brushes.White,CaretBrush=Brushes.White,BorderThickness=new(0),Padding=new(12),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        panel.Children.Add(area);
        var dialog=new Window {Owner=this, Title=title,Width=560,Height=420,MinWidth=400,MinHeight=240,
            Background=Paint("#181818"),WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=panel};
        void Command(string name,Action action)
        {
            var b=new Button {Content=name,Style=(Style)FindResource(typeof(Button)),Background=Paint("#353535"),Margin=new(6,0,0,0)};
            b.Click+=(_,_)=>{
                try { action(); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
                { desktop.Notice(dialog,ex.Message,title); }
            };
            bar.Children.Add(b);
        }
        if(share!=null && share.Turns.Count>1)
        {
            var scope=new ComboBox { ItemsSource=new[]{"Entire conversation","Latest message"}, SelectedIndex=0, Margin=new(0,0,0,10) };
            scope.SelectionChanged+=(_,_)=>{
                area.Text=scope.SelectedIndex==0?content:Transcript(new(share.Folder,[share.Turns.Last()]));
                note.Text=description;
            };
            DockPanel.SetDock(scope,Dock.Top);
            panel.Children.Insert(1,scope);
        }
        Command("Copy",()=>{if(area.Text.Length>0){desktop.Copy(area.Text);note.Text="Copied to clipboard";}});
        Command("Save as…",()=>{
            var save=new SaveFileDialog {Filter="Text file|*.txt|Markdown|*.md",FileName=title};
            if(desktop.SaveAs(dialog,save) is string destination){File.WriteAllText(destination,area.Text);note.Text="Saved to "+destination;}
        });
        Command("Done",dialog.Close);
        StyleDialog(dialog,panel);
        dialog.ShowDialog();
    }
}
