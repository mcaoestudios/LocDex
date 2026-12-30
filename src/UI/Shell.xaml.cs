using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace LocDex;

public record Turn(string Text, string[] Files, string? AttachmentId = null,string? Model=null,TokenStats? Stats=null,ReplyWork? Work=null);
public record TaskRecovery(string State,string Model,string[] Requests,ConversationTask[] Tasks,string[] Activity,string Draft,DateTime SavedAt);
public record Chat(string Folder, List<Turn> Turns)
{
    public List<Turn> FollowUps {get;init;}=[];
    // Never run restored or interrupted work without an explicit resume.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool QueuePaused {get;set;}=true;
    public string Folder { get; set; } = Folder;
    public Guid MemoryId {get;init;}=Guid.NewGuid();
    public TaskRecovery? Recovery {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public List<LearnedNote> Learned {get;init;}=[];
    public bool ExcludeLearning {get;set;}
    public HistoryOrigin Origin {get;init;}=new();
    public string? MigrationScope {get;init;}
    public int ImportedCount {get;init;}
    public bool General { get; set; }
    public string? Section {get;set;}
    public bool Unread {get;set;}
    public bool Temporary {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AllowWebForChat { get; set; }
    internal int WebPermissionRevision {get;set;}
    public int? SidebarOrder {get;set;}
    public bool Pinned { get; set; }
    public bool Archived { get; set; }
    public string? CustomTitle { get; set; }
    public ActivityLog Activity { get; init; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public string Title => !string.IsNullOrWhiteSpace(CustomTitle) ? CustomTitle : Turns.FirstOrDefault() is not { } first ? "New chat" :
        string.IsNullOrWhiteSpace(first.Text) ? first.Files.FirstOrDefault() ?? "Attachment" : first.Text.Split('\n')[0].Trim();
}
public record Library(List<string> Projects, List<Chat> Chats)
{
    public Dictionary<string,ProjectInfo> Details {get;set;} = new();
    public HashSet<string> Hidden {get;set;}=[];
    public HistorySyncOptions HistorySync {get;init;}=new();
    public MigrationPolicy MigrationDefaults {get;set;}=new();
    public Dictionary<string,MigrationPolicy> MigrationOverrides {get;set;}=[];
    public Dictionary<string,string> MigrationRoots {get;set;}=[];
    public Dictionary<string,string> HistoryFolders {get;set;}=[];
    public Dictionary<string,List<string>> HistoryOrder {get;set;}=[];
    public Dictionary<string,string> ProjectSections {get;set;}=[];
    public List<string> Pins { get; set; } = [];
    public List<string> TabShortcuts {get;set;}=["Side chat","Terminal","Page","Files"];
    public bool SummaryPinned {get;set;}

    public bool StartChat { get; set; }
    public bool AllowResearchRequests { get; set; }
    public string LongResearch {get;set;}="Ask";
    public bool AllowAutomationRequests { get; set; }
    public bool AllowFiles { get; set; } = true;
    public int TimeoutMinutes {get;set;}=15;
    public int ToolActionLimit {get;set;}=32;
    public bool TrayMinimise {get;set;}
    public bool TaskNotifications {get;set;}=true;
    public bool SaveSound { get; set; }
    public bool Contrast { get; set; }
    public bool ShowBranch { get; set; }
    public bool CtrlMultiline {get;set;}
    public string FollowUpAction {get;set;}="Ask every time";
    public bool CtrlEnter { get; set; }
    public bool Indicators { get; set; } = true;
    public bool ShowMenu { get; set; } = true;
    public bool Compact { get; set; }
    public int Zoom { get; set; } = 100;
    public double SidebarWidth { get; set; } = 260;
    public string Accent { get; set; } = "Violet";
    public HashSet<string> MemoryScopes {get;set;}=[];
    public Guid MemoryStore {get;init;}=Guid.NewGuid();
    public EngineChoices Engines {get;set;}=new();
    public string ReleaseFolder {get;set;}="";
    public bool CheckUpdates {get;set;}
    public bool SemanticRecall {get;set;}=true;
    public bool SmartCompaction {get;set;}=true;
    public bool PauseSharedRecall {get;set;}
    public string SpeechVoice {get;set;}="";
    public string NoiseSuppression {get;set;}="Standard";
    public HashSet<string> LearningProjects {get;set;}=[];
    public Dictionary<string,string> ProjectNotes {get;set;}=[];
    public string Instructions { get; set; } = "";
}

public partial class Shell : Window
{
    readonly string storage;
    DesktopActions desktop = new();
    readonly Library library;
    readonly List<Chat> trail = [];
    readonly Dictionary<Chat, (string text, string[] files)> drafts = new(ReferenceEqualityComparer.Instance);
    readonly List<string> pending = [];
    int position = -1;
    Chat Current => trail[position];

    static SolidColorBrush Paint(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    [STAThread]
    public static int Main(string[] args)
    {
        if(args is ["--command-host",var sessionId])return CommandSessions.RunHost(sessionId);
        if (args is ["--supervised-web"])
            return SupervisedWeb.Run();
        if(args is ["--restart-after",var previous] && int.TryParse(previous,out int previousId) && previousId!=Environment.ProcessId){
            try{using var process=System.Diagnostics.Process.GetProcessById(previousId);if(!process.WaitForExit(30000))return 1;}
            catch(ArgumentException){}
            args=[];
        }

        var app = new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/LocDex;component/src/UI/Scrollbars.xaml",UriKind.Relative)});
        app.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/LocDex;component/src/UI/PopupStyles.xaml",UriKind.Relative)});
#if FLOW_TEST
        if(args.Contains("--task-scope-check"))return CheckTaskScope();
        if(args is ["--live-conversation-check",var conversationRoot])return CheckLiveWorkflow(app,conversationRoot,true);
        if(args is ["--complete-workflow-check",var workflowRoot])return CheckCompleteWorkflow(app,workflowRoot);
        if(args is ["--forty-job-check",var stressRoot])return CheckFortyJobs(app,stressRoot);
        if(args is ["--live-workflow-check",var liveRoot])return CheckLiveWorkflow(app,liveRoot);
        if(args.Contains("--desktop-fixture"))return ComputerCheck.Fixture(app);
        if(args.Contains("--project-tools-check"))return CheckProjectTools(app);
        if(args.Contains("--update-card-check"))return CheckUpdateCards(app);
        if(args.Contains("--splash-check"))return CheckStartupLogo(app);
        if(args.Contains("--esp-restart-check"))return EspRestartCheck(app);
        if(args.Contains("--config") && Environment.GetEnvironmentVariable("LOCDEX_ESP_FIXTURE")=="1")
            return EspBackendFixture(args);
        if(args.Contains("--portability-check"))return CheckPortability();
        if(args.Contains("--path-check"))return CheckPaths();
        if(args.Contains("--git-check"))return Task.Run(GitChecks).GetAwaiter().GetResult();
        if(args.Contains("--followup-check"))return CheckFollowUps(app);
        if(args.Contains("--conversation-task-check"))return Task.Run(CheckConversationTasks).GetAwaiter().GetResult();
        if(args is ["--basalt-release-check",var fixture])return CheckBasaltReleaseInstall(fixture).GetAwaiter().GetResult();
        if(args.Contains("--basalt-active-check"))return CheckActiveBasalt(app);
        if(args.Contains("--basalt-swap-check"))return CheckBasaltSwap().GetAwaiter().GetResult();
        if(args.Contains("--backend-version-check"))return CheckBackendVersions(app);
        if(args.Contains("--upgrade-check"))return CheckUpgrade(app);
        if(args.Contains("--engine-check"))return CheckEngines(app);
        if(args.Contains("--memory-check"))return Task.Run(CheckLocalRecall).GetAwaiter().GetResult();
        if(args.Contains("--speech-check"))return CheckSpeech();
        if(args.Contains("--research-check"))return ResearchCheck(app);
        if(args.Contains("--research-permission-check"))return ResearchPermissionCheck(app);
        if (args.Contains("--basalt-test")) return TestBasalt(app);
        if(args.Contains("--standalone-check"))return CheckStandalone();
        if (args.Contains("--flows")) return CheckFlows();
#endif
        if(args is ["--setup-pc",var root])return PcSetup.Configure(root);
        if(args.Contains("--retain-codex"))return ArchiveStore.Retain();
        if (args.Contains("--check")) return Check();
        if (args.Contains("--measure")) return MeasureIdle(app);
        using var instance = new Mutex(true, @"Local\LocDex.UI", out bool first);
        if (!first)
        {
            ShowMessage(null,"LocDex is already running.", "LocDex");
            return 0;
        }
        using var icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        using var tray = new System.Windows.Forms.NotifyIcon {Icon=icon,Text="LocDex"};
        return RunWithLogo(app,()=>{
            var workspaceDir=WorkspaceBackup.Active(WorkspaceHome);
            var window=new Shell(Path.Combine(workspaceDir,"workspace.json"),workspaceDir==WorkspaceHome?PcSetup.MemoryPath():null){useBasalt=true};
            window.ConnectAlerts(tray);
            window.ConfigureEngine();
            window.Loaded+=async(_,_)=>{
                tray.Visible=true;
                _=window.CheckGitHubAtStartup();
                _=window.CheckBasaltRelease();
                if(workspaceDir==WorkspaceHome){
                    window.ApplySetupFolders(AppContext.BaseDirectory);
                    await window.ImportSetupSelections();
                }
                window.StartHistorySync();
                await window.InitialEngine();
                await window.CheckLocalRelease(true);
            };
            return window;
        });
    }

    static int RunWithLogo(Application app,Func<Shell> prepare)
    {
        var logo=new Image{Source=new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/LocDex.png"))};
        RenderOptions.SetBitmapScalingMode(logo,BitmapScalingMode.HighQuality);
        var splash=new Window {
            Title="LocDex",WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
            Width=208,Height=208,WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,Content=logo
        };
        splash.ContentRendered+=OpenWorkspace;
        return app.Run(splash);

        async void OpenWorkspace(object? sender,EventArgs args)
        {
            splash.ContentRendered-=OpenWorkspace;
            // Count from the first frame and use the display time to prepare the workspace.
            var duration=Task.Delay(TimeSpan.FromSeconds(3));
            Shell window;
            try{window=prepare();}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){
                splash.Hide();
                ShowMessage(null,ex.Message,"LocDex could not open the workspace");
                app.Shutdown(1);
                return;
            }
            await duration;
            if(!splash.IsVisible){app.Shutdown();return;}
            app.MainWindow=window;
            splash.Close();
            logo.Source=null;
            window.Show();
        }
    }

    public Shell(string path,string? memoryPath=null)
    {
        AppPaths.CheckParents(path);
        storage = Path.GetFullPath(path);
        library = File.Exists(path)
            ? JsonSerializer.Deserialize<Library>(File.ReadAllText(path)) ?? throw new JsonException("Invalid workspace")
            : new([InitialFolder(path)], []);
        memoryRoot=memoryPath??Path.Combine(Path.GetDirectoryName(storage)!,"Memory");
        RestoreLearning(library);
        if(library.TabShortcuts.SequenceEqual(new[]{"Open file…","Conversation","Summary"})) library.TabShortcuts=["Side chat","Terminal","Page","Files"];
        InitializeComponent();
        EnablePan(Conversation);
        Deactivated+=(_,_)=>{StopPan();StopVoice();};
        Closed+=(_,_)=>{
            StopHistorySync();
            engineStart?.Cancel();
            StopVoice();
            StopPan();
            CancelAll();
            research?.Dispose();
            foreach(var state in panes.Values)foreach(var page in state.Items)page.Browser?.Dispose();
        };
        InitMonitor();
        Nav.Children.Add(Row("\uE70F", "New chat", NewCurrent, "Ctrl+N"));
        Nav.Children.Add(Row("\uE721", "Search", Search, "Ctrl+K"));
        SetupMenus();
        SetRail(true);
        Root.SizeChanged += (_,_) => Rail.MaxWidth = Math.Clamp(Root.ActualWidth - 360, 180, 600);
        Desk.SizeChanged += (_,_) => {
            Hero.MaxWidth = Math.Max(260, Desk.ActualWidth - 60);
            SizeSummary();
        };
        Start(library.StartChat);
        if(library.SummaryPinned) ToggleSummary();
        Loaded += (_, _) => Prompt.Focus();
        StateChanged += (_, _) => {
            Max.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            Padding = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        };
        SizeChanged += (_, _) => {
            Responsive();
            if (ActualWidth < 880 && Rail.Width.Value > 0) SetRail(false);
        };
    }

    static string InitialFolder(string workspace)
    {
        return Directory.CreateDirectory(AppPaths.Child(Path.GetDirectoryName(workspace)!,"Projects")).FullName;
    }

    bool Save()
    {
        try
        {
            AppPaths.CheckParents(storage);
            Directory.CreateDirectory(Path.GetDirectoryName(storage)!);
            var temp=storage+"."+Guid.NewGuid().ToString("N")+".tmp";
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))JsonSerializer.Serialize(stream,library);
            File.Move(temp,storage,true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            desktop.Notice(this,ex.Message,"Could not save locally");
            return false;
        }
    }

    Button Row(string glyph, string label, Action action, string? tip = null)
    {
        var panel = new DockPanel();
        if (glyph.Length > 0)
            panel.Children.Add(new TextBlock { Text = glyph, FontFamily = new("Segoe Fluent Icons"),
                FontSize = 16, Width = 27, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button { Content = panel, ToolTip = tip ?? label, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        button.Click += (_, _) => action();
        return button;
    }

    static TextBox ChatMessage(string text)
    {
        var box = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
        box.SetResourceReference(StyleProperty, "ChatText");
        return box;
    }

    void RefreshHistory()
    {
        if(archiveSource!=null){DrawArchiveList();return;}
        History.Children.Clear();
        SidebarTabs();
        if (Current.General) AddThreads(null);
        else foreach (var group in OrderedProjects.GroupBy(k=>library.ProjectSections.GetValueOrDefault(k)).OrderBy(g=>g.Key!=null))
        {
            SectionHeading(group.Key,false);
            foreach(var folder in group)
            {
                bool pinned = library.Pins.Contains(folder);
                var row = new DockPanel();
                bool closed=collapsedProjects.Contains(folder);
                var toggle=new Button {Style=(Style)FindResource("Icon"),Content=closed?"\uE76C":"\uE70D",
                    ToolTip=closed?"Expand folder":"Collapse folder",FontSize=10,Width=20,Opacity=.75};
                toggle.Click+=(_,_)=>{if(!collapsedProjects.Remove(folder))collapsedProjects.Add(folder);RefreshHistory();};
                row.Children.Add(toggle);
                var pin = new Button { Style=(Style)FindResource("Icon"), Content = pinned ? "\uE77A" : "\uE718",
                    ToolTip = pinned ? "Unpin project" : "Pin project", Opacity=pinned ? 1 : .65 };
                pin.Click += (_,_) => Pin(folder);
                DockPanel.SetDock(pin,Dock.Right);
                row.Children.Add(pin);
                var project = Row("\uE8B7", NameOf(folder), () => New(folder), Primary(folder));
                WireContext(row,()=>ProjectMenuFor(folder));
                if (folder == Current.Folder && Current.Turns.Count == 0) project.Background = Paint("#303030");
                row.Children.Add(project);
                WireReorder(row,folder,null);
                History.Children.Add(row);
                if(!closed)AddThreads(folder);
            }
        }
    }

    void AddThreads(string? folder)
    {
        var chats=OrderedChatRows(library.Chats.Where(c=>!c.Archived && c.General==(folder==null) && (folder==null || c.Folder==folder)));
        foreach(var group in chats.GroupBy(c=>c.Section).OrderBy(g=>g.Key!=null))
        {
            SectionHeading(group.Key,folder!=null);
            foreach(var chat in group)
            {
                var item=Row(chat.Unread?"\uE915":"",chat.Title,()=>Open(chat));
                if(chat.Unread)item.FontWeight=FontWeights.SemiBold;
                var row=new DockPanel();
                WireContext(row,()=>ChatMenuFor(chat));
                var tools=new StackPanel {Orientation=Orientation.Horizontal};
                var pin=QuickAction(chat.Pinned?"\uE77A":"\uE718",chat.Pinned?"Unpin chat":"Pin chat",()=>Change(()=>chat.Pinned=!chat.Pinned));
                var archive=QuickAction("\uE7B8","Archive chat",()=>Archive(chat));
                tools.Children.Add(pin);
                tools.Children.Add(archive);
                DockPanel.SetDock(tools,Dock.Right);
                row.Children.Add(tools);
                void Hover(bool over)
                {
                    pin.Visibility=over || chat.Pinned?Visibility.Visible:Visibility.Collapsed;
                    archive.Visibility=over?Visibility.Visible:Visibility.Collapsed;
                }
                Hover(false);
                row.MouseEnter+=(_,_)=>Hover(true);
                row.MouseLeave+=(_,_)=>Hover(false);
                row.Children.Add(item);
                item.Height=library.Compact ? 26 : 32;
                item.Padding=new Thickness(folder == null ? 10 : 35,0,8,0);
                if (chat == Current) item.Background=Paint("#303030");
                WireReorder(row,folder??"",chat);
                History.Children.Add(row);
            }
        }
    }
    IEnumerable<string> OrderedProjects => OrderedProjectRows(library.Projects.Where(k=>!library.Hidden.Contains(k)));
    void Pin(string folder) => Change(() => { if (!library.Pins.Remove(folder)) library.Pins.Add(folder); });
    void New(string folder) => Open(new(folder, []));
    void Start(bool general)
    {
        if (general || !OrderedProjects.Any()) Open(new("",[]) { General=true });
        else New(OrderedProjects.First());
    }
    void NewCurrent() { if (Current.General) Start(true); else New(Current.Folder); }
    void Open(Chat chat)
    {
        MarkRead(chat);
        if (position >= 0 && Current == chat) { RevealComposer(); return; }
        trail.RemoveRange(position + 1, trail.Count - position - 1);
        trail.Add(chat);
        ShowChat(trail.Count - 1);
    }
    bool Available(Chat c) => !c.Archived && (c.General || !library.Hidden.Contains(c.Folder));
    int Destination(int step)
    {
        for (int n=position+step; n>=0 && n<trail.Count; n+=step)
            if(Available(trail[n])) return n;
        return -1;
    }
    void UpdateNavigation()
    {
        if(archiveSource!=null){Back.IsEnabled=Forward.IsEnabled=false;return;}
        Back.IsEnabled=Destination(-1)>=0;
        Forward.IsEnabled=Destination(1)>=0;
    }
    void Navigate(object sender,RoutedEventArgs e)
    {
        int next=Destination(sender==Back?-1:1);
        if(next>=0) ShowChat(next);
    }
    bool AtLatest => Conversation.ScrollableHeight-Conversation.VerticalOffset <= 2;

    void ConversationScrolled(object sender,ScrollChangedEventArgs e)
    {
        if(e.OriginalSource!=Conversation || JumpToBottom==null)return;
        if(e.VerticalChange<0 && e.VerticalOffset<400 && firstBubble>0)
            Dispatcher.InvokeAsync(()=>{if(Conversation.VerticalOffset<400 && firstBubble>0)LoadEarlier(60);});
        FitConversationLines();
        JumpToBottom.Visibility=Conversation.Visibility==Visibility.Visible && !AtLatest
            ? Visibility.Visible : Visibility.Collapsed;
    }

    void JumpToLatest(object sender,RoutedEventArgs e)
    {
        Conversation.ScrollToEnd();
        Prompt.Focus();
    }

    int firstBubble;
    void LoadEarlier(int amount)
    {
        int start=Math.Max(0,firstBubble-amount);
        var height=Messages.ActualHeight;
        var offset=Conversation.VerticalOffset;
        while(firstBubble>start)Messages.Children.Insert(0,TurnBubble(Current.Turns[--firstBubble],null));
        Conversation.UpdateLayout();
        Conversation.ScrollToVerticalOffset(offset+Messages.ActualHeight-height);
    }

    Border TurnBubble(Turn turn,Turn? expandedReply)
    {
        var text=new StackPanel();
        if(turn.Model!=null)text.Children.Add(new WorkPanel(turn.Model,turn.Work,turn.Stats,expand:ReferenceEquals(turn,expandedReply)));
        if(turn.Text.Length>0)text.Children.Add(ChatMessage(turn.Text));
        if(turn.Work?.Sources is {Length:>0} sources)
        {
            text.Children.Add(new TextBlock {Text="Sources",FontWeight=FontWeights.SemiBold,Margin=new(0,10,0,4)});
            foreach(var link in sources)
                if(Uri.TryCreate(link.Url,UriKind.Absolute,out var url) && ResearchView.Allowed(url))
                    text.Children.Add(Row("\uE774",link.Title+" · "+url.Host,()=>OpenWebsite(url),url.AbsoluteUri));
        }
        foreach(var name in turn.Files)text.Children.Add(SavedFile(turn,name));
        return new Border { Background=turn.Model==null?Paint("#2C2C2C"):Brushes.Transparent, Padding=new(16,10,16,10),
            CornerRadius=new(18), HorizontalAlignment=turn.Model==null?HorizontalAlignment.Right:HorizontalAlignment.Stretch, Child=text,
            MaxWidth=turn.Model==null?600:double.PositiveInfinity, Margin=new(0,8,0,12) };
    }

    void ShowChat(int next,double? readingOffset=null,Turn? expandedReply=null)
    {
        if(voiceChat!=null && !ReferenceEquals(voiceChat,trail[next]))StopVoice();
        if(position!=next)StopPan();
        if (position >= 0)
        {
            if (Prompt.Text.Length > 0 || pending.Count > 0) drafts[Current] = (Prompt.Text, pending.ToArray());
            else drafts.Remove(Current);
        }
        if(position!=next && SummaryPane.Visibility==Visibility.Visible && (!library.SummaryPinned || Desk.ActualWidth<820)) HideSummaryForNavigation();
        CloseFind(this,new());
        bool switched=position!=next;
        position = next;
        Active(Current.Turns)?.Return?.TrySetResult();
        MarkRead(Current);
        UpdateNavigation();
        UpdateMode();
        Folder.ToolTip = Current.General ? null : Primary(Current.Folder);
        Responsive();
        if (!Current.General) collapsedProjects.Remove(Current.Folder);
        pending.Clear();
        drafts.TryGetValue(Current, out var draft);
        pending.AddRange(draft.files ?? []);
        Prompt.Text = draft.text ?? "";
        Prompt.CaretIndex = Prompt.Text.Length;
        RefreshFiles();
        bool empty = Current.Turns.Count == 0;
        Hero.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        Conversation.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(Home, empty ? 0 : 1);
        Home.Margin = new Thickness(24,0,24,empty ? 68 : 0);
        Messages.Clip=null;
        Messages.Children.Clear();
        if(readingOffset==null)firstBubble=Current.ImportedCount>0?Math.Max(0,Current.Turns.Count-80):0;
        for(int i=firstBubble;i<Current.Turns.Count;i++)
            Messages.Children.Add(TurnBubble(Current.Turns[i],expandedReply));
        if (!empty && Current.Temporary) Messages.Children.Add(new TextBlock { Text="Temporary chat · Kept in memory until you close LocDex.",
            Foreground = Paint("#A5A5A5"), Margin = new(0,8,0,16), TextWrapping = TextWrapping.Wrap });
        RenderReplyState();
        ShowSourceUpdate(switched);
        JumpToBottom.Visibility=empty || readingOffset==null ? Visibility.Collapsed : Visibility.Visible;
        if(readingOffset is double offset)Conversation.ScrollToVerticalOffset(offset);
        else Conversation.ScrollToEnd();
        RenderSummary();
        RefreshHistory();
        Prompt.Focus();
    }

    void Edited(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Prompt.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Send != null) UpdateSend();
    }
    bool NeedsControl(string text)=>library.CtrlEnter || (library.CtrlMultiline && text.Contains('\n'));
    string SendLabel=>library.CtrlEnter?"Ctrl+Enter always":library.CtrlMultiline?"Ctrl+Enter for multiline prompts":"Enter";
    void Enter(object sender, KeyEventArgs e)
    {
        if(e.Key!=Key.Enter || FollowUpKey(e,MainComposer()))return;
        if (Keyboard.Modifiers != (NeedsControl(Prompt.Text) ? ModifierKeys.Control : ModifierKeys.None)) return;
        e.Handled = true;
        if(Active(Current.Turns)==null)Submit(sender, e);
    }
    bool copying;
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if(updatingBasalt){e.Cancel=true;return;}
        if(transferringWorkspace){e.Cancel=true;desktop.Notice(this,"Wait for the workspace transfer to finish.","Workspace");}
        else if(espSaving){e.Cancel=true;desktop.Notice(this,"Wait for the ESP change to finish before closing LocDex.","ESP");}
        else if(stoppingEngine){e.Cancel=true;desktop.Notice(this,"Wait for Stop AI to finish before closing LocDex.","Stop AI");}
        else if(copying || windowSends.Count!=0) e.Cancel=true;
        else if(jobs.Count>0 && !desktop.Confirm(this,"Exit LocDex and stop active tasks? Minimise to keep them running.","Exit LocDex"))e.Cancel=true;
        else CancelAll();
    }
    async void Submit(object sender, RoutedEventArgs e) => await SubmitAsync();
    async Task SubmitAsync(bool spoken=false)
    {
        if(!spoken && voiceChat!=null){StopVoice();return;}
        if(Active(Current.Turns) is {} job){SendOrStop(MainComposer(),job);return;}
        if(windowSends.Contains(Current))return;
        if (copying || connecting || stoppingEngine || !Send.IsEnabled) return;
        if(useBasalt && selected==null)
        {
            var original=Current;
            await Connect();
            if(Current!=original || !Send.IsEnabled)return;
            if(selected==null){Model(ModelButton,new());return;}
        }
        Turn? saved;
        try
        {
            if(pending.Count>0)
            {
                copying=true;
                Root.IsEnabled=false;
                Cursor=Cursors.Wait;
                Title="LocDex · Saving attachments…";
            }
            saved = await SaveTurn();
        }
        finally
        {
            copying=false;
            Root.IsEnabled=true;
            Cursor=null;
            Title="LocDex";
            Prompt.Focus();
        }
        if (saved == null) return;
        if(Current.Temporary)
        {
            Current.Turns.Add(saved);Prompt.Clear();ShowChat(position);await Generate(Current.Turns,spoken:spoken);return;
        }
        int old = library.Chats.IndexOf(Current);
        if (old >= 0) library.Chats.RemoveAt(old);
        library.Chats.Insert(0, Current);
        Current.Turns.Add(saved);
        if (!Save())
        {
            RollbackCopies(saved);
            Current.Turns.RemoveAt(Current.Turns.Count - 1);
            library.Chats.RemoveAt(0);
            if (old >= 0) library.Chats.Insert(old, Current);
            return;
        }
        if (library.SaveSound && !spoken) System.Media.SystemSounds.Asterisk.Play();
        Prompt.Clear();
        pending.Clear();
        ShowChat(position);
        RefreshPopout(Current);
        await Generate(Current.Turns,spoken:spoken);
    }

    void AddProject(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Add project" };
        var chosen=desktop.PickFolders(this,dialog).FirstOrDefault();
        if (chosen==null) return;
        var path = library.Projects.Find(p => string.Equals(p, chosen, StringComparison.OrdinalIgnoreCase));
        if (path == null)
        {
            library.Projects.Add(chosen);
            if (!Save()) { library.Projects.RemoveAt(library.Projects.Count - 1); return; }
        }
        if (path!=null && library.Hidden.Contains(path)) SetProjectHidden(path,false);
        if(sender==ProjectPicker) ChangeProject(path??chosen); else New(path ?? chosen);
    }
    void Shortcut(object sender, KeyEventArgs e)
    {
        if(e.Key==Key.D && Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && !inSettings && archiveSource==null && Composer.IsVisible)
        {
            e.Handled=true;
            if(!e.IsRepeat && voice?.Conversation!=true)DictateClick(DictateButton,new());
            return;
        }
        if(voiceChat!=null && e.Key==Key.Escape){StopVoice(true);e.Handled=true;return;}
        if(panViewer!=null && e.Key==Key.Escape){StopPan();e.Handled=true;return;}
        if (copying) { e.Handled=true; return; }
        if(archiveSource!=null && !inSettings)
        {
            if(e.Key==Key.Escape){if(RangePanel.Visibility==Visibility.Visible)ClearRange();else CloseArchive(this,new());e.Handled=true;}
            else if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.K){ArchiveQuery.Focus();e.Handled=true;}
            else if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.B){Toggle(sender,e);e.Handled=true;}
            return;
        }
        if(HandlePickerKey(e)) return;
        if (e.Key==Key.Escape && !inSettings && SummaryPane.IsVisible) { ToggleSummary(); e.Handled=true; return; }
        if (HandleMenuKey(e)) { e.Handled = true; return; }
        if (Preferences.IsVisible) return;
        if (e.Key == Key.Escape) { Prompt.Focus(); }
        else if (Keyboard.Modifiers != ModifierKeys.Control) return;
        else if (e.Key == Key.N) NewCurrent();
        else if (e.Key == Key.K) Search();
        else if (e.Key == Key.B) Toggle(sender,e);
        else return;
        e.Handled = true;
    }
    void SetRail(bool visible)
    {
        Rail.MinWidth = visible ? 180 : 0;
        Rail.Width = new(visible ? Math.Clamp(library.SidebarWidth, 180, 600) : 0);
        Responsive();
        Sidebar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }
    void RememberSidebarWidth()
    {
        if (Rail.Width.Value == 0 || Rail.Width.Value == library.SidebarWidth) return;
        library.SidebarWidth = Rail.Width.Value;
        Save();
    }
    void SidebarResizeCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (!e.Canceled) RememberSidebarWidth();
    }
    void SidebarResizeKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right) RememberSidebarWidth();
    }
    void Toggle(object sender, RoutedEventArgs e) => SetRail(Rail.Width.Value == 0);
    void TasksClick(object sender,RoutedEventArgs e)=>ShowTasks();
    void Minimise(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximise(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void ExitApp(object sender, RoutedEventArgs e) => Close();
}




