using System.Windows.Documents;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    static readonly string[] Menus = ["File","Edit","View","Help"];
    static readonly string[] Modes = ["Ask for approval","Approve for me","Full access"];
    Popup? flyout;
    TextBox? editor;
    bool inSettings => Preferences.Visibility == Visibility.Visible;

    void SetupMenus()
    {
        foreach (string name in Menus)
        {
            var b = new Button { Content = name, FontSize = 12 };
            b.Click += (_,_) => ShowMenu(b, name);
            MenuBar.Children.Add(b);
        }
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_,e) => {
            if (e.NewFocus is TextBox box) editor = box;
        }));
        Deactivated += (_,_) => Dismiss();
        Home.SizeChanged += (_,_) => Responsive();
        ApplyOptions();
    }

    void Responsive()
    {
        bool showBar = library.ShowMenu && ActualWidth >= 750 * library.Zoom / 100d;
        MenuBar.Visibility = showBar ? Visibility.Visible : Visibility.Collapsed;
        Hamburger.Visibility = showBar ? Visibility.Collapsed : Visibility.Visible;
        LocalButton.Visibility = position >= 0 && !Current.General && Home.ActualWidth >= 410 ? Visibility.Visible : Visibility.Collapsed;
        FolderButton.Visibility = position >= 0 && !Current.General && (Current.Turns.Count > 0 || library.ShowBranch) && Home.ActualWidth > 540
            ? Visibility.Visible : Visibility.Collapsed;
        Folder.MaxWidth = Math.Clamp(Home.ActualWidth - 450, 60, 260);
    }
    void Dismiss()
    {
        if (flyout != null) flyout.IsOpen = false;
        flyout = null;
    }

    void Popup(object sender, IEnumerable<(string label, Action? action)> options, string? caption = null, bool profile = false)
    {
        Dismiss();
        var list = new StackPanel { MinWidth = profile ? 230 : 252, MaxWidth = 340 };
        if (caption != null) list.Children.Add(new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap,
            FontSize = 12, Margin = new(9,6,9,9), Foreground = Paint("#ACACAC") });
        foreach (var (label, action) in options)
        {
            if (label == "-")
            {
                list.Children.Add(new Border { Background = Paint("#414141"), Height = 1, Margin = new(4,5,4,5) });
                continue;
            }
            var parts = label.Split('\t');
            var panel = new DockPanel();
            if (parts.Length > 1)
            {
                var shortcut = new TextBlock { Text = parts[1], Foreground = Paint("#AAAAAA"), Margin = new(16,0,0,0),
                    FontSize = 12, VerticalAlignment=VerticalAlignment.Center };
                DockPanel.SetDock(shortcut,Dock.Right);
                panel.Children.Add(shortcut);
            }
            string icon=profile ? Pages.First(p=>p.title==(parts[0]=="Settings…"?"General":parts[0])).icon : parts[0] switch {
                "New chat"=>"\uE70F","New project…" or "Add folder"=>"\uE8F4","Open folder…" or "Choose project…"=>"\uE8B7",
                "Add photos…"=>"\uE91B","Attach files…" or "Add photos & files…"=>"\uE723","Paste picture"=>"\uE77F","Browser permissions…"=>"\uE774",
                "Code"=>"\uE943","Chat"=>"\uE8BD","Settings…" or "Permission settings…"=>"\uE713",
                "Allow for this chat"=>"\uE774","Ask for approval" or "Use project permissions"=>"\uEA18",
                "Pin" or "Pin chat"=>"\uE718","Unpin" or "Unpin chat"=>"\uE77A",
                "Edit project…" or "Rename…"=>"\uE70F","Share chat…" or "Share…"=>"\uE72D","Archive chat"=>"\uE7B8","Delete chat"=>"\uE74D",
                "New tab"=>"\uE710","Keyboard shortcuts"=>"\uE765","Help"=>"\uE897",_=>""
            };
            if (icon.Length>0) panel.Children.Add(new TextBlock {FontFamily=new("Segoe Fluent Icons"),Text=icon,
                Width=16,Margin=new(0,0,10,0),TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,FontSize=15});
            panel.Children.Add(new TextBlock { Text = parts[0], VerticalAlignment=VerticalAlignment.Center,TextTrimming = TextTrimming.CharacterEllipsis });
            var item = new Button { Content = panel, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsEnabled = action != null, Style = (Style)FindResource(typeof(Button)) };
            if(profile)
            {
                item.Height=34;
                item.FontSize=14;
                System.Windows.Automation.AutomationProperties.SetName(item,parts[0]);
                if(parts.Length>1)System.Windows.Automation.AutomationProperties.SetAcceleratorKey(item,parts[1]);
            }
            if(parts[0] is "Delete chat" or "Stop AI")item.Foreground=Paint("#FF8188");
            item.Click += (_,_) => { Dismiss(); action?.Invoke(); };
            list.Children.Add(item);
        }
        ShowPicker((UIElement)sender,list,profile?PlacementMode.Top:PlacementMode.Bottom);
        list.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled)?.Focus();
    }

    void ShowPicker(UIElement sender,StackPanel list,PlacementMode placement=PlacementMode.Bottom)
    {
        var surface = new Border { Background = Paint("#252525"), BorderBrush = Paint("#414141"),
            BorderThickness = new(1), CornerRadius = new(13), Padding = new(6),
            Child = new ScrollViewer { Content = list, MaxHeight = Math.Min(540, ActualHeight - 70), VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        // Icon buttons use a symbol font which WPF otherwise propagates to their popups.
        TextElement.SetFontFamily(surface, FontFamily);
        TextElement.SetFontSize(surface, 12);
        TextElement.SetForeground(surface, Brushes.White);
        KeyboardNavigation.SetTabNavigation(surface, KeyboardNavigationMode.Cycle);
        surface.PreviewKeyDown += (_,e) => {
            if (e.Key == Key.Escape) { Dismiss(); ((UIElement)sender).Focus(); e.Handled = true; }
            if (e.Key is Key.Down or Key.Up)
            {
                surface.MoveFocus(new(e.Key == Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
                e.Handled = true;
            }
        };
        flyout = new Popup { PlacementTarget = (UIElement)sender, Placement = placement,
            VerticalOffset=placement==PlacementMode.Top?-4:0,
            AllowsTransparency = true, StaysOpen = false, Child = surface, IsOpen = true };
    }

    void MainMenu(object sender, RoutedEventArgs e)
    {
        var rows = new List<(string,Action?)>();
        foreach (var menu in Menus) rows.Add((menu+"\t›", () => ShowMenu(sender, menu)));
        rows.Add(("-",null));
        rows.Add(("Settings…\tCtrl+,", () => Page("General")));
        Popup(sender, rows);
    }
    void ChatAction(Action action)
    {
        if (inSettings) ReturnToChat(this,new());
        if(archiveSource!=null)CloseArchive(this,new());
        action();
    }
    void ShowMenu(object sender, string name)
    {
        CloseSearch(this,new());
        Popup(sender,MenuActions(name,sender));
    }
    (string,Action?)[] MenuActions(string name,object sender)
    {
        var box = editor is { IsVisible:true } ? editor : inSettings ? null : Prompt;
        Action? Edit(Action<TextBox> exec, bool enabled = true) => box == null || !enabled ? null :
            () => { box.Focus(); exec(box); };
        bool selected = box?.SelectionLength > 0;
        bool writable = box is { IsReadOnly:false };
        (string, Action?)[] items = name switch
        {
            "File" => [
                ("New chat\tCtrl+N", () => ChatAction(NewCurrent)),
                ("New temporary chat\tCtrl+Shift+N",()=>ChatAction(NewTemporary)),
                ("New project…",()=>ChatAction(()=>ProjectDialog())),
                ("-",null),("Open folder…\tCtrl+O", () => ChatAction(() => AddProject(sender,new()))),
                ("-",null), ("Close window\tAlt+F4",Close), ("Exit\tCtrl+Q", Close)],
            "Local actions" => [
                ("New standalone chat\tCtrl+Alt+O",()=>ChatAction(()=>Start(true))),
                ("Archive chat\tCtrl+Shift+A", CanArchive ? ()=>ChatAction(()=>Archive(Current)):null),
                ("Delete chat",CanArchive?()=>ChatAction(()=>DeleteChat(Current)):null),
                ("Rename chat…\tCtrl+Alt+R",CanArchive?()=>RenameChat(Current):null),
                ((Current.Pinned?"Unpin chat":"Pin chat")+"\tCtrl+Alt+P",CanArchive?()=>Change(()=>Current.Pinned=!Current.Pinned):null),
                ("New tab\tCtrl+T",()=>ChatAction(NewTab)), ("Summary",()=>ChatAction(ToggleSummary)),
                ("Share…",()=>ChatAction(ShareConversation)), ("Attach files…\tCtrl+U",()=>ChatAction(()=>Attach(sender,new()))),
                ("Settings…\tCtrl+,",()=>Page("General"))],
            "Edit" => [
                ("Undo\tCtrl+Z", Edit(b => b.Undo(),box?.CanUndo == true)),
                ("Redo\tCtrl+Y", Edit(b => b.Redo(),box?.CanRedo == true)), ("-",null),
                ("Cut\tCtrl+X", Edit(b => {desktop.Copy(b.SelectedText); b.SelectedText="";},selected && writable)), ("Copy\tCtrl+C", Edit(b => desktop.Copy(b.SelectedText),selected)),
                ("Paste\tCtrl+V", Edit(b => { if (b!=Prompt || !PastePicture(false)) desktop.Paste(b); },writable)), ("Paste and match style",Edit(b=>desktop.Paste(b),writable)),
                ("Delete",Edit(b=>b.SelectedText="",writable&&selected)), ("Select all\tCtrl+A", Edit(b => b.SelectAll())),
                ("Copy as Markdown",Current.Turns.Count>0?()=>desktop.Copy(Transcript(Current)):null),
                ("Copy working directory",!Current.General?()=>desktop.Copy(Primary(Current.Folder)):null),
                ("-",null), ("Search chats\tCtrl+K", () => ChatAction(Search))],
            "View" => [
                ("Local job conversations", ShowLocalJobs),
                ("Open command menu\tCtrl+Shift+P",()=>ChatAction(()=>ShowPicker(PickerKind.Commands))),
                ("Find\tCtrl+F",()=>ChatAction(ShowFind)),
                ("Find next\tF3",()=>ChatAction(()=>{if(!FindBar.IsVisible)ShowFind();else MoveMatch(1);})),
                ("Find previous\tShift+F3",()=>ChatAction(()=>{if(!FindBar.IsVisible)ShowFind();else MoveMatch(-1);})),
                ("-",null),
                (TabSwitch.ToolTip.ToString()!, () => ChatAction(()=>TabsClick(sender,new()))),
                ("Full view\tCtrl+Shift+F",()=>ChatAction(ToggleFullView)),
                ("Reopen closed tab\tCtrl+Shift+T",Pane.Closed.Count>0?()=>ChatAction(ReopenTab):null),
                ("Previous tab\tCtrl+Shift+Tab",Pane.Items.Count>1?()=>ChatAction(()=>StepTab(-1)):null),
                ("Next tab\tCtrl+Tab",Pane.Items.Count>1?()=>ChatAction(()=>StepTab(1)):null),
                ("-",null), ("Toggle sidebar\tCtrl+B", () => ChatAction(() => Toggle(sender,new()))),
                ("Back\tCtrl+[",Back.IsEnabled?()=>ChatAction(()=>Navigate(Back,new())):null),
                ("Forward\tCtrl+]",Forward.IsEnabled?()=>ChatAction(()=>Navigate(Forward,new())):null),
                ("Toggle pinned summary",()=>ChatAction(()=>TogglePinned(sender,new()))),
                ("Focus composer\tCtrl+L", () => ChatAction(RevealComposer)),
                ("Usage indicators\t"+(library.Indicators ? "✓" : ""), () => Change(() => library.Indicators = !library.Indicators)),
                ("-",null), ("Zoom in\tCtrl++", () => Zoom(10)), ("Zoom out\tCtrl+−", () => Zoom(-10)),
                ("Actual size\tCtrl+0", () => Zoom(0)), ("Appearance…", () => Page("Appearance")), ("Toggle full screen\tF11",ToggleScreen)],
            _ => [("Documentation",()=>Page("Help")),("What’s new",()=>Page("What’s new")),
                ("Troubleshooting",()=>Page("Troubleshooting")),("System status",()=>Page("System status")),
                ("-",null),("Keyboard shortcuts\tCtrl+/",()=>Page("Keyboard shortcuts")),("About LocDex",()=>Page("About LocDex"))]
        };
        return items;
    }

    void ProfileMenu(object sender, RoutedEventArgs e) => Popup(sender, [
        ("Settings…\tCtrl+,", () => Page("General")), ("Personalization", () => Page("Personalization")),
        ("Usage", () => Page("Usage")), ("Archived chats",()=>Page("Archived chats")), ("Keyboard shortcuts\tCtrl+/", () => Page("Keyboard shortcuts")),
        ("-",null), ("Help\tF1", () => Page("Help")), ("About LocDex", () => Page("About LocDex"))],profile:true);
    void AddMenu(object sender,RoutedEventArgs e)
    {
        var items=new List<(string,Action?)>();
        if (Current.Temporary) items.Add(("Temporary chat · Text only",null));
        else if (library.AllowFiles)
        {
            if(!Current.General) items.Add(("Add photos…",()=>Browse(true)));
            items.Add((Current.General?"Add photos & files…\tCtrl+U":"Attach files…\tCtrl+U",()=>Browse(false)));
            items.Add(("Paste picture",()=>PastePicture(true)));
        }
        else items.Add(("Enable attachments…",()=>Page(ChatSettings)));
        if (library.Instructions.Length>0) items.Add(("Insert custom instructions",()=>{
            Prompt.SelectedText=library.Instructions+"\n"; Prompt.Focus();
        }));
        items.Add(("Browser permissions…",()=>Page(WebSettings)));
        if (!Current.General)
        {
            items.Add(("Choose project…",()=>Pick(sender,e)));
            items.Add(("New project…",()=>ProjectDialog()));
        }
        Popup(sender,items);
    }
    void LocationMenu(object sender,RoutedEventArgs e)=>Popup(sender,[
        ("On your computer\t✓",()=>Prompt.Focus()),
        ("In the cloud\tUnavailable",null)],"Where should this chat run?");
    bool CanArchive=>Current.Turns.Count>0 && !Current.Archived && !Current.Temporary;
    void NewTemporary()=>Open(new("",[]){General=true,Temporary=true});
    void ContextInfo(object sender, RoutedEventArgs e) => Popup(sender, [
        ("Usage details", () => Page("Usage"))], $"Context window\n{ContextText}\nDraft length  ·  {Prompt.Text.Length:N0} characters");
    void CacheInfo(object sender, RoutedEventArgs e) => Popup(sender, [
        ("Usage details", () => Page("Usage"))], $"Prompt cache\n{CacheText}");
    void AccessMenu(object sender, RoutedEventArgs e)
    {
        var items = new List<(string, Action?)>();
        for (int i=0;i<Modes.Length;i++)
        {
            int index=i;
            items.Add((Modes[i]+(accessMode == i ? "\t✓" : ""), () => SetAccess(index)));
        }
        items.Add(("-",null));
        if(accessMode==0)
            items.Add(("Remember my choice"+(rememberScope!=null?"\t✓":""),ToggleRemember));
        items.Add(("Permission settings…", () => Page(AgentSettings)));
        Popup(sender, items, Policies[accessMode]);
    }
    WindowState? beforeScreen;
    ResizeMode beforeResize;
    void ToggleScreen()
    {
        if(beforeScreen==null)
        {
            beforeScreen=WindowState; beforeResize=ResizeMode;
            WindowState=WindowState.Normal;
            ResizeMode=ResizeMode.NoResize;
            WindowState=WindowState.Maximized;
        }
        else
        {
            WindowState=WindowState.Normal;
            ResizeMode=beforeResize;
            WindowState=beforeScreen.Value;
            beforeScreen=null;
        }
    }
    bool HandleMenuKey(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && inSettings) { ReturnToChat(this,e); return true; }
        if (e.Key == Key.F1) { Page("Help"); return true; }
        if (e.Key == Key.F10 && Keyboard.Modifiers!=ModifierKeys.Shift) { MainMenu(MenuBar.IsVisible ? MenuBar.Children[0] : Hamburger,e); return true; }
        if(e.Key==Key.F11){ToggleScreen();return true;}
        if(e.Key==Key.F3){ChatAction(()=>{if(!FindBar.IsVisible)ShowFind();else MoveMatch(Keyboard.Modifiers==ModifierKeys.Shift?-1:1);});return true;}
        if(Keyboard.Modifiers==ModifierKeys.Shift && e.Key==Key.Escape){ChatAction(RevealComposer);return true;}
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Alt))
        {
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key==Key.O)ChatAction(()=>Start(true));
            else if(key==Key.R && CanArchive)RenameChat(Current);
            else if(key==Key.P && CanArchive)Change(()=>Current.Pinned=!Current.Pinned);
            else return false;
            return true;
        }
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift))
        {
            switch(e.Key)
            {
                case Key.N: ChatAction(NewTemporary);break;
                case Key.A: if(CanArchive)ChatAction(()=>Archive(Current));break;
                case Key.P: ChatAction(()=>ShowPicker(PickerKind.Commands));break;
                case Key.F: ChatAction(ToggleFullView);break;
                case Key.T: ChatAction(ReopenTab);break;
                case Key.Tab: ChatAction(()=>StepTab(-1));break;
                case Key.S: ChatAction(()=>Toggle(this,e));break;
                default: return false;
            }
            return true;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return false;
        switch (e.Key)
        {
            case Key.Tab:
                ChatAction(()=>StepTab(1));
                break;
            case Key.U: ChatAction(()=>Attach(this,e));break;
            case Key.F: ChatAction(ShowFind);break;
            case Key.Q: Close();break;
            case Key.OemQuestion: Page("Keyboard shortcuts");break;
            case Key.OemOpenBrackets: ChatAction(()=>Navigate(Back,e));break;
            case Key.OemCloseBrackets: ChatAction(()=>Navigate(Forward,e));break;
            case Key.W: if (!inSettings && Pane.Visible) CloseContent(Pane.Index); break;
            case Key.T: ChatAction(NewTab); break;
            case Key.V: return !inSettings && Prompt.IsKeyboardFocused && PastePicture(false);
            case Key.OemComma: Page("General"); break;
            case Key.O: ChatAction(() => AddProject(this,e)); break;
            case Key.L: ChatAction(RevealComposer); break;
            case Key.Add: case Key.OemPlus: Zoom(10); break;
            case Key.Subtract: case Key.OemMinus: Zoom(-10); break;
            case Key.D0: case Key.NumPad0: Zoom(0); break;
            case Key.N: case Key.K: case Key.B:
                if (inSettings) ReturnToChat(this,e);
                return false;
            default: return false;
        }
        return true;
    }
}


