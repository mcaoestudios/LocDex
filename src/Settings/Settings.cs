using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    static readonly (string icon, string title)[] Pages = [
        ("\uE713","General"), ("\uE790","Appearance"), ("\uEA8F","Notifications"),
        ("\uE765","Keyboard shortcuts"), ("\uE776","Accessibility"),
        ("\uE90F","Models"), ("\uE720","Voice"), ("\uE77B","Personalization"),
        ("\uEA18","Permissions"), ("\uE8B7","Projects"), ("\uE8A5","Git"),
        ("\uE896","Imports & migration"), ("\uE945","Memory"), ("\uE7B8","Archived chats"), ("\uE950","Device storage"), ("\uE9D9","Usage"),
        ("\uE897","Help"), ("\uE946","About LocDex")];

    static readonly (string Name,string Hex)[] Accents = [
        ("Default","#686868"), ("Violet","#625095"), ("Blue","#336CB2"), ("Green","#22785C"),
        ("Teal","#137D88"), ("Amber","#AB621C"), ("Rose","#B44166"), ("Orange","#D35618"), ("Cyan","#067FAD"), ("Pink","#C24182"), ("Purple","#8047C8"), ("Yellow","#CE9810")
    ];

    WrapPanel? accentPanel;
    WrapPanel AccentSwatches()
    {
        var choices = new WrapPanel { Margin=new(0,8,0,0) };
        foreach (var (name,hex) in Accents)
        {
            bool selected = library.Accent == name;
            var circle = new Border {
                Width=28, Height=28, CornerRadius=new(14), BorderThickness=new(1.5),
                BorderBrush=selected ? Brushes.White : Brushes.Transparent,
                Child=new Border {
                    Margin=new(2), CornerRadius=new(12), Background=Paint(hex),
                    Child=selected ? new TextBlock { Text="\uE73E", FontFamily=new("Segoe Fluent Icons"),
                        FontSize=11, Foreground=Brushes.White, HorizontalAlignment=HorizontalAlignment.Center,
                        VerticalAlignment=VerticalAlignment.Center } : null
                }
            };
            var button = new Button { Content=circle, ToolTip=name, Padding=new(0), Width=34, Height=34, Margin=new(0,0,3,0) };
            System.Windows.Automation.AutomationProperties.SetName(button, selected ? name+" selected" : name);
            button.Click += (_,_) => {
                if (selected) return;
                Change(() => library.Accent=name);
                accentPanel?.Children.OfType<Button>().First(b => Equals(b.ToolTip,name)).Focus();
            };
            choices.Children.Add(button);
        }
        accentPanel=choices;
        return choices;
    }

    void ApplyOptions()
    {
        Root.LayoutTransform = new ScaleTransform(library.Zoom/100d, library.Zoom/100d);
        Meters.Visibility = library.Indicators ? Visibility.Visible : Visibility.Collapsed;
        if(position>=0)UpdateSend();
        Avatar.Background = Paint(Accents.FirstOrDefault(a => a.Name==library.Accent, Accents[0]).Hex);
        Prompt.SelectionBrush = Avatar.Background;
        Query.SelectionBrush=SettingsQuery.SelectionBrush=Avatar.Background;
        RefreshAccess();
        Background=Workspace.Background=Preferences.Background=Paint(library.Contrast?"#000000":"#181818");
        Sidebar.Background=Paint(library.Contrast?"#090909":"#131313");
        Composer.BorderBrush=Paint(library.Contrast?"#EEEEEE":"#383838");
        if (position >= 0) { RefreshHistory(); UpdateMode(); UpdateNavigation(); }
        Responsive();
    }
    void Change(Action update)
    {
        update();
        Save();
        ApplyOptions();
        if (inSettings) Page(PageTitle.Text);
    }
    void Zoom(int step) => Change(() => library.Zoom = step == 0 ? 100 : Math.Clamp(library.Zoom+step,80,130));
    void OpenSettings(object sender, RoutedEventArgs e) => Page("General");
    void ReturnToChat(object sender, RoutedEventArgs e)
    {
        Dismiss();
        Preferences.Visibility = Visibility.Collapsed;
        Sidebar.IsEnabled = Desk.IsEnabled = Workspace.IsEnabled = true;
        PageBody.Children.Clear();
        Prompt.Focus();
    }

    void SearchSettings(object sender,TextChangedEventArgs e) => DrawSections(PageTitle.Text);
    void DrawSections(string title)
    {
        string term=SettingsQuery.Text.Trim();
        SettingsHint.Visibility=term.Length==0?Visibility.Visible:Visibility.Collapsed;
        Sections.Children.Clear();
        foreach(var (icon,name) in Pages)
        {
            string keywords=name switch {
                "General"=>"send enter shortcut startup mode code chat minimise minimize tray background",
                "Appearance"=>"accent colour color zoom compact contrast theme layout menu bar tabs usage indicators cache circles",
                "Voice"=>"microphone audio dictation speech recognition samples preview Kokoro Whisper noise suppression conversation British American "+string.Join(" ",Kokoro.Voices.Values),
                "Models"=>"connection check diagnostics capabilities crash restart installation folders locations model paths directories strata start stop force setup engine backend port local AI ESP configuration Basalt service tools timeout tasks work preferences",
                "Personalization"=>"custom instructions prompt",
                "Git"=>"github gitlab bitbucket remotes account clone push pull fetch stage commit branch worktree issues pull requests",
                "Projects"=>"folder pin hidden restore workspace",
                "Imports & migration"=>"automatic sync synchronisation synchronization refresh interval background import migrate export history Codex Claude Code ChatGPT ZIP JSON transcripts folders hybrid permissions live full migration",
                "Memory"=>"semantic search summarise context compaction project notes automatic learning recall forget shared transcripts exports",
                "Device storage"=>"backup back up restore workspace files attachments chats projects disk",
                "Permissions"=>"access browser automation research attachments approval remember choices",
                "Notifications"=>"sound task completion messages errors",
                "Usage"=>"cache context tokens draft",
                "Accessibility"=>"zoom text size contrast",
                "About LocDex"=>"update installer hardware setup version runtime",
                _=>""
            };
            var haystack=name+" "+keywords;
            if(!term.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(word=>haystack.Contains(word,StringComparison.OrdinalIgnoreCase)))continue;
            string? group=name switch{
                "General"=>"App","Models"=>"AI & workspace","Imports & migration"=>"Data & history","Help"=>"Support",_=>null
            };
            if(term.Length==0 && group!=null)
                Sections.Children.Add(new TextBlock{Text=group,FontWeight=FontWeights.SemiBold,FontSize=12,
                    Margin=new(11,12,8,5),Foreground=Paint("#AAAAAA")});
            var button=Row(icon,name,()=>Page(name));
            if(name==title) button.Background=Paint("#303030");
            Sections.Children.Add(button);
        }
        if(Sections.Children.Count==0) Sections.Children.Add(new TextBlock {Text="No results",Margin=new(10)});
    }

    void Page(string title)
    {
        StopVoice();
        Dismiss();
        Preferences.Visibility = Visibility.Visible;
        Sidebar.IsEnabled = Desk.IsEnabled = Workspace.IsEnabled = false;
        SettingsQuery.Clear();
        DrawSections(title==LocationsPage?"Models":title==PolicyPage?MigrationPage:title);
        PageTitle.Text = title;
        PageBody.Children.Clear();
        SettingsScroll.ScrollToTop();
        ReturnButton.Focus();

        switch (title)
        {
            case "General":
                Option("Startup mode","Choose the default when LocDex opens.",library.StartChat?"Chat":"Code",()=>Change(()=>library.StartChat=!library.StartChat));
                ToggleOption("Minimise to tray","Keep working in the background. Click the LocDex tray icon to return.",library.TrayMinimise,()=>library.TrayMinimise=!library.TrayMinimise);
                Option("Send with", "Choose the shortcut for sending a message. Shift+Enter adds a new line.",
                    SendLabel, picker:button=>Popup(button,[("Enter",()=>SetSendKey(false,false)),("Ctrl+Enter for multiline prompts",()=>SetSendKey(false,true)),("Ctrl+Enter always",()=>SetSendKey(true,false))]));
                Option("Follow-up behavior","While a reply is running, ask before sending or choose a default. "+AlternateKey+" sends with "+AlternateAction+".",
                    library.FollowUpAction,picker:b=>Popup(b,[
                        ("Ask every time",()=>Change(()=>library.FollowUpAction="Ask every time")),
                        ("Steer",()=>Change(()=>library.FollowUpAction="Steer")),
                        ("Queue",()=>Change(()=>library.FollowUpAction="Queue"))]));
                Link("Keyboard shortcuts","See all available commands.");
                break;
            case "Voice":
                if(!RuntimeChecks.CanSpeak || (WhisperInput.PlatformSupported && !RuntimeChecks.CanTranscribe))
                    Link("System status","Missing voice runtime. Check Microsoft Visual C++ x64. Dictation can use an installed Windows recogniser.");
                Option("Conversation voice","Use ▶ to preview a Kokoro voice. Select its name to use it in conversations.",Kokoro.Label(library.SpeechVoice),picker:VoiceMenu);
                Option("Speech recognition","Dictation fills the composer. Voice chat sends each transcript to your selected local model. Recognition runs on this PC.",WhisperInput.Supported?"Whisper Base English Q5":"Windows speech");
                if(WhisperInput.Supported)
                    Option("Noise suppression","Reduce background noise in dictation and voice chat. Enhanced filters more aggressively and may soften quiet speech.",
                        library.NoiseSuppression,picker:button=>Popup(button,[
                            ("Off",()=>Change(()=>library.NoiseSuppression="Off")),
                            ("Standard",()=>Change(()=>library.NoiseSuppression="Standard")),
                            ("Enhanced",()=>Change(()=>library.NoiseSuppression="Enhanced"))]));
                break;
            case "Appearance":
                Option("Accent colour","Applies to your avatar and text selection.",extra:AccentSwatches());
                ToggleOption("Compact chat list","Fit more conversations in the sidebar.",library.Compact,() => library.Compact = !library.Compact);
                ToggleOption("Show tabs","Open content beside this chat. Retain open tabs when hidden.",Pane.Visible,()=>Pane.Visible=!Pane.Visible);
                ToggleOption("Show menu bar", "The menu is also available from the top left or with F10.", library.ShowMenu,
                    () => library.ShowMenu = !library.ShowMenu);
                ToggleOption("Usage indicators", "Show context and cache circles below the composer.",library.Indicators,
                    () => library.Indicators = !library.Indicators);
                ZoomOptions();
                break;
            case "Personalization":
                Option("Custom instructions","Save a reusable prompt. Insert it from the + menu in Code or Chat.");
                var box = new TextBox { Text=library.Instructions, AcceptsReturn=true, TextWrapping=TextWrapping.Wrap,
                    Height=150, Padding=new(10), Background=Paint("#252525"), VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
                PageBody.Children.Add(box);
                var save = new Button { Content="Save instructions", Margin=new(0,10,0,0), HorizontalAlignment=HorizontalAlignment.Right, Background=Paint("#383838") };
                save.Click += (_,_) => { library.Instructions = box.Text; if (Save()) save.Content="Saved"; };
                box.TextChanged += (_,_) => save.Content="Save instructions";
                PageBody.Children.Add(save);
                break;
            case PolicyPage:
                MigrationPermissions();
                break;
            case "Imports & migration":
                MigrationOptions();
                break;
            case "Archived chats":
                if(!library.Chats.Any(c=>c.Archived)) Option("No archived chats","Archive a conversation from its sidebar menu.");
                foreach(var chat in library.Chats.Where(c=>c.Archived))
                {
                    var delete=new Button {Content="Delete chat",Foreground=Paint("#FF8188"),HorizontalAlignment=HorizontalAlignment.Left};
                    delete.Click+=(_,_)=>DeleteChat(chat);
                    Option(chat.Title,chat.General?"Chat":NameOf(chat.Folder),"Restore",()=>Change(()=>chat.Archived=false),delete);
                }
                break;
            case "Usage":
                Option("Context window",ContextText);
                Option("Prompt cache",CacheText);
                Option("Current chat","Saved messages in this conversation.",Current.Turns.Count.ToString("N0"));
                Option("Draft","Characters in the composer.",Prompt.Text.Length.ToString("N0"));
                Link("Device storage","Review locally saved data.");
                break;
            case "Device storage":
                BackupOptions();
                Option("Workspace",storage,File.Exists(storage) ? $"{new FileInfo(storage).Length:N0} bytes" : "Unsaved");
                Option("Chats","Stored as plain text in your Windows profile.",library.Chats.Count.ToString());
                Option("Projects","LocDex stores folder paths. It does not index your files.",library.Projects.Count.ToString());
                Option("Attachments","Copies are saved in "+FileRoot,library.Chats.SelectMany(c=>c.Turns).Where(t=>t.AttachmentId!=null).Sum(t=>t.Files.Length).ToString());
                break;
            case "Memory":
                Option("Automatic project memory",memoryRoot,memoryError??"Local");
                ToggleOption("Semantic recall","Use your selected local model to suggest related terms when searching shared transcripts and permitted project memory. Adds a short local request. Exact search stays available.",library.SemanticRecall,()=>library.SemanticRecall=!library.SemanticRecall);
                ToggleOption("Summarise long chats","When a chat exceeds the model budget, summarise the original goal and recent omitted exchanges locally. Fall back to excerpts if unavailable. Saved messages stay intact.",library.SmartCompaction,()=>library.SmartCompaction=!library.SmartCompaction);
                Option("Shared transcripts","Recall uses the newest exported copy of each chat. Move all copies out of this folder to stop recalling a chat.","Open folder",()=>{
                    try{AppPaths.CheckParents(SharedFolder);Directory.CreateDirectory(SharedFolder);desktop.OpenExplorer(this,SharedFolder);}
                    catch(Exception e) when(e is IOException or UnauthorizedAccessException){desktop.Notice(this,e.Message,"Shared transcripts");}
                });
                ToggleOption("Recall shared transcripts","Search exported conversations in regular LocDex Chat and Code requests. Temporary chats are excluded.",
                    !library.PauseSharedRecall,()=>library.PauseSharedRecall=!library.PauseSharedRecall);
                if(Current.General || Current.Temporary)
                    Option("Project memory","Open a saved Code chat to manage notes and learned preferences for its project.");
                else MemoryControl();
                break;
            case LocationsPage: LocationOptions();break;
            case "Models":
                EngineOptions();
                Option(Basalt.Engine+" · 127.0.0.1",connection,"Models…",picker:b=>Model(b,new()));
                settingsEsp=EspButton();
                settingsEsp.IsVisibleChanged+=(_,_)=>UpdateEspPolling();
                Option("ESP","The backend saves this setting for supported models. Changes apply to all apps using this server.",controlButton:settingsEsp);
                UpdateEspPolling();
                Option("Shared service",$"Connect to {Basalt.Engine} at {Basalt.Endpoint}. Switching models keeps chat settings and affects other clients.","Refresh",()=>_=Connect());
                Option("Agent tools","Code chats use PowerShell, file tools and HTTPS. Sandboxed commands require the standalone LocDex sandbox and Windows MXC.");
                int[] durations=[5,15,30,60,120,0];
                Option("Task timeout","Applies to new tasks, including time spent waiting for approval.",library.TimeoutMinutes==0?"Unlimited":library.TimeoutMinutes+" min",picker:b=>
                    Popup(b,durations.Select<int,(string,Action?)>(m=>(m==0?"Unlimited":m+" min",(Action?)(()=>Change(()=>library.TimeoutMinutes=m)))).ToArray(),"Task timeout"));
                Link("Permissions","Control attachments and browser requests.");
                break;
            case "Permissions":
                ToggleOption("File attachments","Allow file selection, picture paste and drag and drop.",library.AllowFiles,()=>library.AllowFiles=!library.AllowFiles);
                Option("AI browser access","Quick lookups run in the background. Sign-in, consent and submission stay with you.");
                void ViewMode(string mode){library.LongResearch=mode;Save();Page("Permissions");}
                Option("Longer research","Choose where to show follow-up searches and pages.",library.LongResearch,
                    picker:b=>Popup(b,[("Ask",()=>ViewMode("Ask")),("Background",()=>ViewMode("Background")),("Show tabs",()=>ViewMode("Show tabs"))]));
                ToggleOption("Web research","Allow requests to look up information online.",library.AllowResearchRequests,()=>library.AllowResearchRequests=!library.AllowResearchRequests);
                ToggleOption("Browser automation","Allow requests to interact with websites. Independent of web research.",library.AllowAutomationRequests,()=>library.AllowAutomationRequests=!library.AllowAutomationRequests);
                Option("Project permissions",Current.General?"Select a Code chat to manage project tools.":"This chat only · "+Primary(Current.Folder)+"\nThe sandbox allows local reads, commands and edits in the primary project and system temp folders. Project files can be deleted. Leaving this chat resets access.");
                if(!Current.General)Option("Automatic review",Basalt.Engine+" reviews explicit HTTPS links and new external text notes. Other exceptions and uncertain decisions come to you.");
                if(!Current.General)
                    for (int i=0;i<Modes.Length;i++)
                    {
                        int index=i;
                        Option(Modes[i], Policies[i], i==accessMode?"Selected":"Select",()=>{SetAccess(index);Page(title);});
                        if(i==0 && accessMode==0)
                        {
                            ToggleOption("Remember my choice","Reuse explicit Allow or Deny decisions for identical actions in this chat. Leaving the chat or changing permissions clears them. Computer control always asks.",rememberScope!=null,ToggleRemember);
                            if(approvalChoices.Count>0)
                                Option("Remembered choices",$"{approvalChoices.Count} saved for this chat","Forget all",()=>{approvalChoices.Clear();Page(title);});
                        }
                    }
                break;
            case "Projects":
                Link("Memory","Manage project notes, learned preferences and shared transcripts.");
                foreach (string folder in OrderedProjects)
                    Option(NameOf(folder),Primary(folder),library.Pins.Contains(folder)?"Unpin":"Pin", () => Pin(folder));
                foreach(string key in library.Hidden)
                    Option(NameOf(key),"Removed from sidebar","Restore",()=>SetProjectHidden(key,false));
                Option("New project","Choose source folders on this computer.","Create…",()=>ChatAction(()=>ProjectDialog()));
                break;
            case "Git":
                Option("Git for Windows",GitClient.Find()==null?"Signed Git for Windows was not detected. Include Git Credential Manager during installation.":"Git detected. Browser sign-in uses Git Credential Manager.","Get Git",()=>{
                    try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://git-scm.com/downloads/win"){UseShellExecute=true});}
                    catch(Exception ex){desktop.Notice(this,ex.Message,"Git for Windows");}
                });
                Option("GitHub account","Sign in with your browser or check the active Git Credential Manager account.","Account",()=>GitPanel("GitHub"));
                Option("Clone repository","Clone an HTTPS or SSH repository into a new folder and open it as a project.","Clone…",()=>GitPanel("Remotes"));
                ToggleOption("Show branch","Display the current Git branch in Code mode for standard repositories.",library.ShowBranch,()=>library.ShowBranch=!library.ShowBranch);
                if(Current.General) { Option("Chat mode","Switch to Code to see the current project."); break; }
                Option("Current project", Primary(Current.Folder),"Edit…",()=>ChatAction(()=>ProjectDialog(Current.Folder)));
                Option("Repository", "Checked for a .git folder or file at the project root.",
                    Path.Exists(Path.Combine(Primary(Current.Folder),".git")) ? "Detected" : "Not detected");
                Option("Project repository","Stage files, commit, manage branches, sync remotes and work with GitHub issues and pull requests.","Open Git",()=>GitPanel());
                break;
            case "Notifications":
                ToggleOption("Task notifications","Notify when a background task finishes, fails or times out.",library.TaskNotifications,()=>library.TaskNotifications=!library.TaskNotifications);
                ToggleOption("Message saved","Play a Windows sound after saving a message.",library.SaveSound,()=>library.SaveSound=!library.SaveSound);
                break;
            case "Accessibility":
                ToggleOption("High contrast","Darken the workspace and outline the composer.",library.Contrast,()=>library.Contrast=!library.Contrast);
                ZoomOptions();
                Link("Keyboard shortcuts","Navigate with the keyboard.");
                break;
            case "Keyboard shortcuts":
                Option("Start or finish dictation","Cancel recording with Esc.","Ctrl+Shift+D");
                foreach (var line in new [] { "New chat|Ctrl+N","Temporary chat|Ctrl+Shift+N","New tab|Ctrl+T","Close content tab|Ctrl+W","Next tab|Ctrl+Tab","Previous tab|Ctrl+Shift+Tab","Open folder|Ctrl+O","Search chats|Ctrl+K","Focus composer|Ctrl+L",
                    "Toggle sidebar|Ctrl+B","Attach files|Ctrl+U","Archive chat|Ctrl+Shift+A","New standalone chat|Ctrl+Alt+O","Rename chat|Ctrl+Alt+R","Pin chat|Ctrl+Alt+P","Find|Ctrl+F","Full view|Ctrl+Shift+F","Reopen tab|Ctrl+Shift+T","Commands|Ctrl+Shift+P","Full screen|F11","Keyboard shortcuts|Ctrl+/","Settings|Ctrl+,","Application menu|F10",
                    "Zoom in or out|Ctrl+Plus / Minus","Reset zoom|Ctrl+0","Help|F1","Back to app|Esc",
                    "Send message|"+SendLabel, AlternateAction+" during a reply|"+AlternateKey, "New line|Shift+Enter" })
                {
                    var pair = line.Split('|');
                    Option(pair[0],"",pair[1]);
                }
                break;
            case "Help":
                Link("System status","Check model, storage and browser status.");
                Link("Troubleshooting","Resolve common problems.");
                Link("What’s new","See recent changes.");
                Option("Create a project","In Code, select + beside Projects, add one or more source folders and choose the primary folder. Use the project menu to edit it later.");
                Option("Summary","Open the side panel for progress, subagents, outputs and sources. Pin it to keep it open when switching chats.");
                Option("Start a chat","Choose a project, type in the composer and press "+SendLabel+". Saved chats appear under their project.");
                Option("Find earlier work","Press Ctrl+K and search for text in your messages. Press Escape to clear the filter.");
                Option("Local AI","Messages go to the selected "+Basalt.Engine+" service. Code chats can request project tools.");
                Link("Keyboard shortcuts","View available commands.");
                Link("About LocDex","Version and runtime details.");
                break;
            case "What’s new":
                Link("Models","Manage installation paths, saved model folders, connection checks and optional crash recovery.");
                Link("Device storage","Back up your workspace or restore a separate copy.");
                Link("System status","Check CPU and GPU sensor availability.");
                Link("Imports & migration","Bring Claude, Claude Code, Codex and ChatGPT history into LocDex.");
                Link("Voice","Compare eight local Kokoro voices before choosing one.");
                Link("Memory","Manage project memory and shared transcripts in one place.");
                Option("New tab","Side chat, Terminal, Page and Files are available from the content pane.");
                Option("Search","Search chats across projects with Ctrl+K, look up commands with Ctrl+Shift+P and find messages with Ctrl+F.");
                Option("Keyboard changes","Ctrl+U attaches files. Ctrl+Shift+A archives a chat.");
                break;
            case "Troubleshooting":
                Link("Models","Select Basalt or Strata and use Connection check. Match the local port, start AI and refresh models. For older direct model paths, choose a JSON server profile first.");
                Link("Permissions","Check whether attachments are enabled.");
                Link("Device storage","Check where files and chats are saved.");
                break;
            case "System status":
                Option("Workspace",storage,File.Exists(storage)?"Saved":"In memory");
                Option("Model",connection,"Check",()=>_=DiagnoseEngine());
                Option("Hardware sensors","Uses available Windows, GPU driver and LibreHardwareMonitor or OpenHardwareMonitor readings. No drivers are installed. Missing values appear as —.","Check",async ()=>{
                    var report=await Task.Run(async ()=>{var pc=PcSetup.Detect();return pc.Cpu+"\n"+string.Join("\n",pc.Gpus)+"\nSensor provider · "+(pc.Sensors??"None detected")+"\n"+await MonitorReader.CheckSensors(pc);});
                    if(!closing)desktop.Notice(this,report,"Hardware sensors");
                });
                ShowRuntimeOptions();
                Option("Browser","Private WebView2 research browser.",library.AllowResearchRequests?"On":"Off");
                break;
            case "About LocDex":
                Option("LocDex","Local AI desktop workspace","0.24.1");
                Option("Build details","Features, setup, verification and testing history.","Read",ShowBuildDetails);
                UpdateOptions();
                Option("Hardware detected at setup",PcSetup.Description(),"This PC");
                Option("Windows desktop runtime",System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
                Option("Local inference","Basalt or Strata handles local replies and project requests.");
                break;
        }
    }
    void ShowBuildDetails()
    {
        using var reader=new StreamReader(typeof(Shell).Assembly.GetManifestResourceStream("LocDex.BuildDetails")!);
        var notes=new StackPanel {Margin=new(0,0,12,0)};
        while(reader.ReadLine() is {} line){
            if(line.Length==0 || line.StartsWith("# "))continue;
            bool heading=line.StartsWith("## ");
            notes.Children.Add(new TextBlock{Text=heading?line[3..]:line,TextWrapping=TextWrapping.Wrap,
                FontSize=heading?17:14,FontWeight=heading?FontWeights.SemiBold:FontWeights.Normal,
                Margin=new(0,heading?12:0,0,10)});
        }
        var body=new StackPanel();
        body.Children.Add(new ScrollViewer{Content=notes,MaxHeight=Math.Clamp(ActualHeight-200,220,550),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        body.Children.Add(new Button{Content="Close",IsCancel=true,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,12,0,0)});
        var dialog=new Window{Title="Build details",Owner=this,Width=Math.Min(640,ActualWidth-40),
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        StyleDialog(dialog,body);
        dialog.ShowDialog();
    }

    void SetSendKey(bool always,bool multiline)=>Change(()=>{library.CtrlEnter=always;library.CtrlMultiline=multiline;});
    void ZoomOptions()
    {
        Option("Zoom",$"Current scale  ·  {library.Zoom}%","Reset", () => Zoom(0));
        Option("Smaller text","Minimum 80%","−", () => Zoom(-10));
        Option("Larger text","Maximum 130%","+", () => Zoom(10));
    }
    void Link(string title,string description) => Option(title,description,"›",() => Page(title));
    void ToggleOption(string title,string description,bool value,Action toggle) =>
        Option(title,description,value ? "On" : "Off", () => Change(toggle));

    static Border SwitchTrack(bool enabled,Brush? track=null)
    {
        return new Border { Width=36, Height=20, CornerRadius=new(10),
            Background=track ?? (enabled ? Paint("#ECECEC") : Paint("#505050")),
            Child=new System.Windows.Shapes.Ellipse { Width=16, Height=16, Margin=new(2),
                Fill=enabled || track!=null ? Paint("#181818") : Paint("#EFEFEF"),
                HorizontalAlignment=enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left } };
    }

    void Option(string title,string description,string? value=null,Action? action=null,FrameworkElement? extra=null,Action<Button>? picker=null,Button? controlButton=null)
    {
        var row = new DockPanel { Margin=new(0,15,0,15) };
        if (value != null || controlButton!=null)
        {
            FrameworkElement control;
            if(controlButton!=null)control=controlButton;
            else if (action != null || picker!=null)
            {
                var b = new Button { Content=value, MinWidth=44, Background=Paint("#303030"), Padding=new(12,0,12,0) };
                if (value is "On" or "Off")
                {
                    b.Content=SwitchTrack(value=="On");
                    b.Background=Brushes.Transparent;
                    b.Padding=new(4,0,4,0);
                    b.ToolTip=title+" · "+value;
                    System.Windows.Automation.AutomationProperties.SetName(b,title+" "+value);
                }
                b.Click += (_,_) => { if(picker!=null) picker(b); else action!(); };
                control=b;
            }
            else control = new TextBlock { Text=value, Foreground=Paint("#C0C0C0"), VerticalAlignment=VerticalAlignment.Center,
                MaxWidth=135, TextWrapping=TextWrapping.Wrap };
            control.Margin = new(12,0,0,0);
            DockPanel.SetDock(control,Dock.Right);
            row.Children.Add(control);
        }
        var text = new StackPanel { VerticalAlignment=VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text=title, FontWeight=FontWeights.SemiBold, TextWrapping=TextWrapping.Wrap });
        if (description.Length > 0) text.Children.Add(new TextBlock { Text=description, FontSize=13,
            TextWrapping=TextWrapping.Wrap, Foreground=Paint("#A7A7A7"), Margin=new(0,4,0,0) });
        if (extra!=null) text.Children.Add(extra);
        row.Children.Add(text);
        PageBody.Children.Add(new Border { BorderBrush=Paint("#303030"), BorderThickness=new(0,0,0,1), Child=row });
    }
}


