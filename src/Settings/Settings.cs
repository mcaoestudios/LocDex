using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    const string ChatSettings="Chat & files", WebSettings="Web & browser", AgentSettings="Agent tools";
    static readonly (string group,string icon,string title,string keywords)[] Pages = [
        ("App","\uE713","General","startup mode open code chat minimise minimize taskbar system tray notification area background"),
        ("App","\uE790","Appearance","accent colour color theme compact chat list layout sidebar menu bar show tabs usage indicators cache circles"),
        ("App","\uEA8F","Notifications","sound task completion alerts background errors message saved"),
        ("App","\uE776","Accessibility","high contrast zoom scale smaller larger text size"),
        ("App","\uE765","Keyboard shortcuts","hotkeys keys commands key bindings"),

        ("Conversations","\uE8BD",ChatSettings,"composer send enter shortcut multiline follow-up followup behavior behaviour steer queue file attachments permissions pictures paste drag drop"),
        ("Conversations","\uE77B","Personalization","custom instructions prompt personalisation"),
        ("Conversations","\uE720","Voice","microphone audio dictation speech recognition samples preview Kokoro Whisper noise suppression conversation British American"),
        ("Conversations","\uE774",WebSettings,"permissions internet research websites automation online search allow for this chat longer background show tabs"),
        ("Conversations","\uE945","Memory","semantic search summarise summarize long chats context compaction project notes automatic learning preferences recall forget shared transcripts exports folder"),

        ("Local AI","\uE90F","Models","connection check diagnostics capabilities crash restart installation folders locations model paths directories Strata Basalt start stop force setup engine backend port launcher profile ESP configuration service"),
        ("Local AI","\uEA18",AgentSettings,"project permissions access automatic review ask approval approve for me full remember my choices sandbox commands PowerShell computer use task timeout work preferences"),
        ("Local AI","\uE9D9","Usage","cache context window tokens draft message count"),
        ("Local AI","\uE945",KnowledgeConnectionsPage,"live source index retrieval shared durable memory Node Python global AGENTS instructions connections paths"),

        ("Workspace & data","\uE8B7","Projects","current folder edit create pin hidden restore remove workspace"),
        ("Workspace & data","\uE8A5","Git","github gitlab bitbucket remotes account clone push pull fetch stage commit branch repository worktree issues pull requests"),
        ("Workspace & data","\uE896",MigrationPage,"automatic history sync synchronisation synchronization refresh interval background startup import migrate export Codex Claude Code ChatGPT ZIP JSON transcripts folders hybrid permissions live full migration"),
        ("Workspace & data","\uE7B8","Archived chats","restore delete conversations"),
        ("Workspace & data","\uE950","Device storage","backup back up recovery restore workspace files attachments chats projects disk"),

        ("Support & updates","\uE895","Updates","github releases installer local folder check startup sha256 automatic downloads"),
        ("Support & updates","\uE9F5","System status","hardware sensors cpu gpu temperatures setup windows runtime WebView2 visual c++ diagnostics"),
        ("Support & updates","\uE897","Help","documentation troubleshooting problems what's new"),
        ("Support & updates","\uE946","About LocDex","version build details")
    ];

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
        var words=term.Split([' ','-'],StringSplitOptions.RemoveEmptyEntries);
        string? previousGroup=null;
        foreach(var (group,icon,name,keywords) in Pages)
        {
            if(words.Length!=0)
            {
                var haystack=name+" "+keywords+(name=="Voice"?" "+string.Join(" ",Kokoro.Voices.Values):
                    name==MigrationPage?" "+string.Join(" ",MigrationPolicy.Defaults.Keys):"");
                if(!words.All(word=>haystack.Contains(word,StringComparison.OrdinalIgnoreCase)))continue;
            }
            else if(previousGroup!=group)
            {
                Sections.Children.Add(new TextBlock{Text=group,FontWeight=FontWeights.SemiBold,FontSize=12,
                    Margin=new(10,previousGroup==null?4:15,8,5),Foreground=Paint("#AAAAAA")});
                previousGroup=group;
            }
            var button=Row(icon,name,()=>Page(name));
            if(name==title)
            {
                button.Background=Paint("#303030");
                if(words.Length==0)button.Loaded+=(_,_)=>button.BringIntoView();
            }
            Sections.Children.Add(button);
        }
        if(Sections.Children.Count==0) Sections.Children.Add(new TextBlock {Text="No results",Margin=new(10)});
    }

    void Page(string title)
    {
        double offset=inSettings && title==PageTitle.Text?SettingsScroll.VerticalOffset:0;
        StopVoice();
        Dismiss();
        Preferences.Visibility = Visibility.Visible;
        Sidebar.IsEnabled = Desk.IsEnabled = Workspace.IsEnabled = false;
        SettingsQuery.Clear();
        DrawSections(title switch {LocationsPage=>"Models",PolicyPage=>MigrationPage,"Troubleshooting" or "What’s new"=>"Help",_=>title});
        PageTitle.Text = title;
        PageBody.Children.Clear();
        SettingsScroll.ScrollToVerticalOffset(offset);
        ReturnButton.Focus();

        switch (title)
        {
            case "General":
                Option("Startup mode","Choose the default when LocDex opens.",library.StartChat?"Chat":"Code",()=>Change(()=>library.StartChat=!library.StartChat));
                ToggleOption("Minimise to tray","Hide LocDex from the taskbar when minimised. Leave this off to restore from the taskbar. Tasks keep running either way.",library.TrayMinimise,()=>library.TrayMinimise=!library.TrayMinimise);
                break;
            case ChatSettings:
                SettingsHeading("Sending messages");
                Option("Send with", "Choose the shortcut for sending a message. Shift+Enter adds a new line.",
                    SendLabel, picker:button=>Popup(button,[("Enter",()=>SetSendKey(false,false)),("Ctrl+Enter for multiline prompts",()=>SetSendKey(false,true)),("Ctrl+Enter always",()=>SetSendKey(true,false))]));
                Option("Follow-up behavior","While a reply is running, ask before sending or choose a default. "+AlternateKey+" sends with "+AlternateAction+".",
                    library.FollowUpAction,picker:b=>Popup(b,[
                        ("Ask every time",()=>Change(()=>library.FollowUpAction="Ask every time")),
                        ("Steer",()=>Change(()=>library.FollowUpAction="Steer")),
                        ("Queue",()=>Change(()=>library.FollowUpAction="Queue"))]));
                SettingsHeading("Attachments");
                ToggleOption("File attachments","Allow file selection, pasting pictures and dragging files into the composer.",library.AllowFiles,()=>library.AllowFiles=!library.AllowFiles);
                Link("Device storage","See where LocDex saves attachment copies.");
                break;
            case "Voice":
                if(!RuntimeChecks.CanSpeak || (WhisperInput.PlatformSupported && !RuntimeChecks.CanTranscribe))
                    Link("System status","Missing voice runtime. Check Microsoft Visual C++ x64. Dictation can use an installed Windows recogniser.");
                SettingsHeading("Spoken replies");
                Option("Conversation voice","Use ▶ to preview a Kokoro voice. Select its name to use it in conversations.",Kokoro.Label(library.SpeechVoice),picker:VoiceMenu);
                SettingsHeading("Microphone and dictation");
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
                SettingsHeading("Layout");
                ToggleOption("Compact chat list","Fit more conversations in the sidebar.",library.Compact,() => library.Compact = !library.Compact);
                ToggleOption("Show tabs","Open content beside this chat. Retain open tabs when hidden.",Pane.Visible,()=>Pane.Visible=!Pane.Visible);
                ToggleOption("Show menu bar", "The menu is also available from the top left or with F10.", library.ShowMenu,
                    () => library.ShowMenu = !library.ShowMenu);
                ToggleOption("Usage indicators", "Show context and cache circles below the composer.",library.Indicators,
                    () => library.Indicators = !library.Indicators);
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
                SettingsHeading("Saved on this device");
                Option("Workspace",storage,File.Exists(storage) ? $"{new FileInfo(storage).Length:N0} bytes" : "Unsaved");
                Option("Chats","Stored as plain text in your Windows profile.",library.Chats.Count.ToString());
                Option("Projects","LocDex stores folder paths. It does not index your files.",library.Projects.Count.ToString());
                Option("Attachments","Copies are saved in "+FileRoot,library.Chats.SelectMany(c=>c.Turns).Where(t=>t.AttachmentId!=null).Sum(t=>t.Files.Length).ToString());
                SettingsHeading("Backup and recovery");
                BackupOptions();
                break;
            case "Memory":
                Link(KnowledgeConnectionsPage,"Configure the source index, external durable memory and global instructions.");
                SettingsHeading("Conversation context");
                ToggleOption("Semantic recall","Use your selected local model to suggest related terms when searching shared transcripts and permitted project memory. Adds a short local request. Exact search stays available.",library.SemanticRecall,()=>library.SemanticRecall=!library.SemanticRecall);
                ToggleOption("Summarise long chats","When a chat exceeds the model budget, summarise the original goal and recent omitted exchanges locally. Fall back to excerpts if unavailable. Saved messages stay intact.",library.SmartCompaction,()=>library.SmartCompaction=!library.SmartCompaction);
                SettingsHeading("Shared transcripts");
                Option("Transcript folder","Recall uses the newest exported copy of each chat. Move all copies out of this folder to stop recalling a chat.","Open folder",()=>{
                    try{AppPaths.CheckParents(SharedFolder);Directory.CreateDirectory(SharedFolder);desktop.OpenExplorer(this,SharedFolder);}
                    catch(Exception e) when(e is IOException or UnauthorizedAccessException){desktop.Notice(this,e.Message,"Shared transcripts");}
                });
                ToggleOption("Recall shared transcripts","Search exported conversations in regular LocDex Chat and Code requests. Temporary chats are excluded.",
                    !library.PauseSharedRecall,()=>library.PauseSharedRecall=!library.PauseSharedRecall);
                SettingsHeading("Project memory");
                Option("Automatic project memory",memoryRoot,memoryError??"Local");
                if(Current.General || Current.Temporary)
                    Option("Project memory","Open a saved Code chat to manage notes and learned preferences for its project.");
                else MemoryControl();
                break;
            case LocationsPage: LocationOptions();break;
            case "Models":
                EngineOptions();
                break;
            case WebSettings:
                SettingsHeading("Search and page access");
                ToggleOption("Web research","Allow searches and HTTPS page reads. Turning this off clears all chat web permissions.",library.AllowResearchRequests,ToggleWebResearch);
                if(library.AllowResearchRequests)
                    Option("Allow for this chat","Skip approval prompts for searches and page reads in the current chat. Providers receive queries and websites receive page requests.",
                        Current.AllowWebForChat?"On":"Off",()=>{SetChatWeb(Current,!Current.AllowWebForChat);Page(WebSettings);});
                void ViewMode(string mode)=>Change(()=>library.LongResearch=mode);
                Option("Longer research","Choose where follow-up pages appear. With Ask, the web approval includes a tab option.",library.LongResearch,
                    picker:b=>Popup(b,[("Ask",()=>ViewMode("Ask")),("Background",()=>ViewMode("Background")),("Show tabs",()=>ViewMode("Show tabs"))]));
                SettingsHeading("Website interaction");
                ToggleOption("Browser automation","Allow Computer Use to click, type, navigate and scroll in supported browser windows. Checked before every action, including during an approved request. Turning this off leaves web research and passive window inspection available. Computer Use approval and sensitive-action restrictions still apply.",library.AllowAutomationRequests,()=>library.AllowAutomationRequests=!library.AllowAutomationRequests);
                break;
            case AgentSettings:
                Link(KnowledgeConnectionsPage,"Configure the existing source index, durable memory and global instructions.");
                Option("Command sessions","Inspect, poll, send input to or stop commands owned by this Code conversation. Existing permissions apply.","Open",ShowCommandSessions);
                SettingsHeading("Tasks");
                int[] durations=[5,15,30,60,120,0];
                int[] actionLimits=[16,32,64,128];
                Option("Tool actions per reply","Applies to new replies and specialists. At the limit, report remaining work. Permissions and task timeout still apply.",Math.Clamp(library.ToolActionLimit,6,128).ToString(),picker:b=>
                    Popup(b,actionLimits.Select<int,(string,Action?)>(n=>(n.ToString(),(Action?)(()=>Change(()=>library.ToolActionLimit=n)))).ToArray(),"Tool actions per reply"));
                Option("Task timeout","Applies to new tasks, including time spent waiting for approval.",library.TimeoutMinutes==0?"Unlimited":library.TimeoutMinutes+" min",picker:b=>
                    Popup(b,durations.Select<int,(string,Action?)>(m=>(m==0?"Unlimited":m+" min",(Action?)(()=>Change(()=>library.TimeoutMinutes=m)))).ToArray(),"Task timeout"));
                SettingsHeading("Files and commands");
                Option("Project permissions",Current.General?"Select a Code chat to manage project tools.":"This chat only · "+Primary(Current.Folder)+"\nThe sandbox allows local reads, commands and edits in the primary project and system temp folders. Project files can be deleted. Leaving this chat resets access.");
                if(!Current.General){
                    for (int i=0;i<Modes.Length;i++)
                    {
                        int index=i;
                        Option(Modes[i], Policies[i], i==accessMode?"Selected":"Select",()=>{SetAccess(index);Page(title);});
                    }
                    if(accessMode==0)
                    {
                        SettingsHeading("Approval history");
                        ToggleOption("Remember my choice","Reuse explicit decisions for identical actions in this chat. Leaving the chat or changing permissions clears them. Computer control always asks.",rememberScope!=null,ToggleRemember);
                        if(approvalChoices.Count>0)
                            Option("Remembered choices",$"{approvalChoices.Count} saved for this chat","Forget all",()=>{approvalChoices.Clear();Page(title);});
                    }
                    if(accessMode==1)Option("Automatic review",Basalt.Engine+" reviews explicit HTTPS links and new external text notes. Other exceptions and uncertain decisions come to you.");
                }
                SettingsHeading("Sandbox and desktop access");
                Option("Workspace sandbox","Sandboxed commands require the standalone LocDex sandbox and Windows MXC. Desktop control requests separate approval.");
                break;
            case "Projects":
                if(!Current.General)Option("Current project",Primary(Current.Folder),"Edit…",()=>ChatAction(()=>ProjectDialog(Current.Folder)));
                Option("New project","Choose source folders on this computer.","Create…",()=>ChatAction(()=>ProjectDialog()));
                if(OrderedProjects.Any() || library.Hidden.Count>0)SettingsHeading("Sidebar projects");
                foreach (string folder in OrderedProjects)
                    Option(NameOf(folder),Primary(folder),library.Pins.Contains(folder)?"Unpin":"Pin", () => Pin(folder));
                foreach(string key in library.Hidden)
                    Option(NameOf(key),"Removed from sidebar","Restore",()=>SetProjectHidden(key,false));
                break;
            case "Git":
                SettingsHeading("Installation and account");
                Option("Git for Windows",GitClient.Find()==null?"Signed Git for Windows was not detected. Include Git Credential Manager during installation.":"Git detected. Browser sign-in uses Git Credential Manager.","Get Git",()=>{
                    try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://git-scm.com/downloads/win"){UseShellExecute=true});}
                    catch(Exception ex){desktop.Notice(this,ex.Message,"Git for Windows");}
                });
                Option("GitHub account","Sign in with your browser or check the active Git Credential Manager account.","Account",()=>GitPanel("GitHub"));
                SettingsHeading("Repositories");
                Option("Clone repository","Clone an HTTPS or SSH repository into a new folder and open it as a project.","Clone…",()=>GitPanel("Remotes"));
                ToggleOption("Show branch","Display the current Git branch in Code mode for standard repositories.",library.ShowBranch,()=>library.ShowBranch=!library.ShowBranch);
                if(Current.General) { Option("Chat mode","Switch to Code to see the current project."); break; }
                Option("Repository", "Checked for a .git folder or file at the project root.",
                    Path.Exists(Path.Combine(Primary(Current.Folder),".git")) ? "Detected" : "Not detected");
                Option("Project repository","Stage files, commit, manage branches, sync remotes and work with GitHub issues and pull requests.","Open Git",()=>GitPanel());
                break;
            case "Notifications":
                ToggleOption("Task notifications","Notify when a background task finishes, fails or times out.",library.TaskNotifications,()=>library.TaskNotifications=!library.TaskNotifications);
                ToggleOption("Message saved","Play a Windows sound after saving a message.",library.SaveSound,()=>library.SaveSound=!library.SaveSound);
                break;
            case KnowledgeConnectionsPage:
                KnowledgeConnections();
                break;
            case "Accessibility":
                ToggleOption("High contrast","Darken the workspace and outline the composer.",library.Contrast,()=>library.Contrast=!library.Contrast);
                ZoomOptions();
                Link("Keyboard shortcuts","Navigate with the keyboard.");
                break;
            case "Keyboard shortcuts":
                void Keys(string group,params (string name,string keys)[] entries)
                {
                    SettingsHeading(group);
                    foreach(var (name,keys) in entries)Option(name,"",keys);
                }
                Keys("Conversations",("New chat","Ctrl+N"),("Temporary chat","Ctrl+Shift+N"),
                    ("New standalone chat","Ctrl+Alt+O"),("Search chats","Ctrl+K"),("Find","Ctrl+F"),
                    ("Rename chat","Ctrl+Alt+R"),("Pin chat","Ctrl+Alt+P"),("Archive chat","Ctrl+Shift+A"));
                Keys("Writing and voice",("Focus composer","Ctrl+L"),("Send message",SendLabel),
                    (AlternateAction+" during a reply",AlternateKey),("New line","Shift+Enter"),("Attach files","Ctrl+U"));
                Option("Start or finish dictation","Cancel recording with Esc.","Ctrl+Shift+D");
                Keys("Tabs and workspace",("Open folder","Ctrl+O"),("New tab","Ctrl+T"),("Close content tab","Ctrl+W"),
                    ("Reopen tab","Ctrl+Shift+T"),("Next tab","Ctrl+Tab"),("Previous tab","Ctrl+Shift+Tab"),
                    ("Toggle sidebar","Ctrl+B"),("Full view","Ctrl+Shift+F"),("Full screen","F11"));
                Keys("App controls",("Commands","Ctrl+Shift+P"),("Application menu","F10"),("Settings","Ctrl+,"),
                    ("Keyboard shortcuts","Ctrl+/"),("Zoom in or out","Ctrl+Plus / Minus"),("Reset zoom","Ctrl+0"),
                    ("Help","F1"),("Back to app","Esc"));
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
                Link(ChatSettings,"Check file and picture attachments.");
                Link(WebSettings,"Review web research and browser access.");
                Link(AgentSettings,"Check project access and task timeouts.");
                Link("Device storage","Check where files and chats are saved.");
                break;
            case "System status":
                SettingsHeading("Workspace and services");
                Option("Workspace",storage,File.Exists(storage)?"Saved":"In memory");
                Option("Model",connection,"Check",()=>_=DiagnoseEngine());
                Option("Browser","Private WebView2 research browser.",library.AllowResearchRequests?"On":"Off");
                Option("Runtime diagnostics","Local stage, outcome and exception-type records. Commands, prompts, headers and credentials are excluded. The log is capped at 1 MiB.","View",()=>{
                    try{
                        AppPaths.CheckParents(RuntimeDiagnostics.FilePath);
                        OutputPreview(new WorkOutput("Runtime diagnostics","Text",File.Exists(RuntimeDiagnostics.FilePath)?
                            ContextMemory.Clip(File.ReadAllText(RuntimeDiagnostics.FilePath),24000):"No diagnostic events recorded."));
                    }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){desktop.Notice(this,ex.Message,"Diagnostics unavailable");}
                });
                SettingsHeading("Hardware");
                Option("Hardware detected at setup",PcSetup.Description(),"This PC");
                Option("Hardware sensors","Uses available Windows, GPU driver and LibreHardwareMonitor or OpenHardwareMonitor readings. No drivers are installed. Missing values appear as —.","Check",async ()=>{
                    var report=await Task.Run(async ()=>{var pc=PcSetup.Detect();return pc.Cpu+"\n"+string.Join("\n",pc.Gpus)+"\nSensor provider · "+(pc.Sensors??"None detected")+"\n"+await MonitorReader.CheckSensors(pc);});
                    if(!closing)desktop.Notice(this,report,"Hardware sensors");
                });
                SettingsHeading("Windows components");
                Option("Windows desktop runtime",System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
                ShowRuntimeOptions();
                break;
            case "Updates":
                UpdateOptions();
                break;
            case "About LocDex":
                Option("LocDex","Local AI desktop workspace",typeof(Shell).Assembly.GetName().Version!.ToString(3));
                Option("Build details","Features, setup, verification and testing history.","Read",ShowBuildDetails);
                AboutBackendVersions();
                Link("Updates","Check GitHub or a local installer folder.");
                Link("System status","Check hardware and Windows components.");
                break;
        }
    }
    void SettingsHeading(string title) => PageBody.Children.Add(new TextBlock {
        Text=title,FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=Paint("#AEAEAE"),
        Margin=new(0,PageBody.Children.Count==0?0:24,0,1)
    });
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
        var scale=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        void Step(string label,string tip,int change,bool enabled=true)
        {
            var b=new Button {Content=label,ToolTip=tip,MinWidth=change==0?60:32,IsEnabled=enabled,
                Background=Paint("#303030"),Margin=new(2,0,0,0)};
            System.Windows.Automation.AutomationProperties.SetName(b,tip);
            b.Click+=(_,_)=>Zoom(change);
            scale.Children.Add(b);
        }
        Step("−","Smaller text",-10,library.Zoom>80);
        Step(library.Zoom+"%","Reset zoom",0);
        Step("+","Larger text",10,library.Zoom<130);
        Option("Zoom","Scale the app from 80% to 130%. Select the percentage to reset.",controlButton:scale);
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

    void Option(string title,string description,string? value=null,Action? action=null,FrameworkElement? extra=null,Action<Button>? picker=null,FrameworkElement? controlButton=null)
    {
        var row = new DockPanel { Margin=new(0,15,0,15) };
        if (value != null || controlButton!=null)
        {
            FrameworkElement control;
            if(controlButton!=null)control=controlButton;
            else if (action != null || picker!=null)
            {
                var b = new Button { Content=value, MinWidth=44, Background=Paint("#303030"), Padding=new(12,0,12,0) };
                if (picker==null && value is "On" or "Off")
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


