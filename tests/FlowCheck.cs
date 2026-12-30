#if FLOW_TEST
using NAudio.Wave;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LocDex;

internal static partial class Basalt
{
    internal static async Task CheckCatalog(System.Net.Http.HttpClient fixture){
        var previous=http;
        try{
            http=fixture;
            string prior=Engine;
            try{
                foreach(string name in new[]{"Basalt","Strata"}){
                    Engine=name;
                    if(fixture.DefaultRequestHeaders.Contains("X-Fixture"))fixture.DefaultRequestHeaders.Remove("X-Fixture");
                    fixture.DefaultRequestHeaders.Add("X-Fixture",Service);
                    string report=await Shell.BackendReport(default);
                    if(!report.Contains("Models · 1") || !report.Contains("Tool calling · Supported") || !report.Contains("Reasoning · Unsupported"))throw new Exception("Invalid model report");
                }
            }finally{Engine=prior;fixture.DefaultRequestHeaders.Remove("X-Fixture");}
            try{
                await Load("Removed",default);
                throw new Exception("Allowed unlisted model");
            }catch(InvalidDataException e) when(e.Message.Contains("no longer lists")){}
            await Load("Available",default);
        }finally{http=previous;}
    }
}

public partial class Shell
{
    sealed class EspServer : System.Net.Http.HttpMessageHandler
    {
        internal bool? enabled=false;
        internal string model="Fixture",service="basalt";
        internal bool loaded=true,loading,changesRefusals;
        internal string? vector,metricsModel;
        internal bool fail;
        internal int writes,loads;
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken ct)
        {
            if(service=="offline")throw new System.Net.Http.HttpRequestException("Offline fixture");
            if(request.RequestUri!.AbsoluteUri=="http://127.0.0.1:8080/health" && request.Method==System.Net.Http.HttpMethod.Get)
                return new(){Content=System.Net.Http.Json.JsonContent.Create(new{service=request.Headers.TryGetValues("X-Fixture",out var fixtureService)?fixtureService.Single():service,status="ok",model,loaded,loading,tools=true,reasoning=false,esp=enabled,esp_changes_refusals=changesRefusals})};
            if(request.RequestUri.AbsolutePath=="/status")
                return new(){Content=System.Net.Http.Json.JsonContent.Create(new{busy=false,queued=0})};
            if(request.RequestUri.AbsolutePath=="/metrics")
                return new(){Content=System.Net.Http.Json.JsonContent.Create(new{engine=new{model=metricsModel??model,cvec=vector}})};
            if(request.RequestUri.AbsolutePath=="/v1/models")
                return new(){Content=System.Net.Http.Json.JsonContent.Create(new{data=new[]{new{id="Available"}}})};
            if(request.RequestUri.AbsolutePath=="/v1/load"){
                using var payload=System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                model=payload.RootElement.GetProperty("model").GetString()!;
                loads++;
                return new();
            }
            if(request.RequestUri.AbsoluteUri!="http://127.0.0.1:8080/api/esp" || request.Method!=System.Net.Http.HttpMethod.Post)
                throw new Exception("Unexpected ESP request");
            writes++;
            if(fail)return new(System.Net.HttpStatusCode.InternalServerError);
            using var body=System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            if(body.RootElement.GetProperty("model").GetString()!=model)throw new Exception("ESP target mismatch");
            enabled=body.RootElement.GetProperty("esp").GetBoolean();
            return new(){Content=System.Net.Http.Json.JsonContent.Create(new{esp=enabled})};
        }
    }

    sealed class FixtureSpeech : WindowsSpeech
    {
        internal override WindowsSpeech CreateSession(bool conversation)=>this;
        internal readonly Queue<string> Input=new();
        internal readonly List<string> Spoken=[];
        internal override async Task<string> Listen(Action<int> level,CancellationToken cancel,CancellationToken finish)
        {
            if(Input.TryDequeue(out string? text))return text;
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,finish);
            try{await Task.Delay(Timeout.Infinite,linked.Token);}
            catch(OperationCanceledException) when(finish.IsCancellationRequested){}
            return "";
        }
        internal override Task Say(string reply,string name,CancellationToken cancel)
        {
            Spoken.Add(reply);
            return Task.Delay(Timeout.Infinite,cancel);
        }
    }

    static void CheckSuppression(MemoryStream wave)
    {
        wave.Position=0;
        using var reader=new NAudio.Wave.WaveFileReader(wave);
        var resampled=new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(reader.ToSampleProvider(),48000);
        var frames=new List<float[]>();
        var random=new Random(27);
        for(int f=0;f<150;f++)
        {
            float[] samples=new float[1920];
            if(f>=50)resampled.Read(samples,0,1920);
            for(int i=0;i<samples.Length;i++)
            {
                double t=(f*1920+i)/48000d;
                samples[i]+=(float)(.022*Math.Sin(2*Math.PI*160*t)+.012*Math.Sin(2*Math.PI*320*t)+.026*(random.NextDouble()-.5));
            }
            frames.Add(samples);
        }
        foreach(string mode in new[]{"Standard","Enhanced"})
        {
            using var cleaner=new SpeechCleaner(mode);
            var slice=new WhisperInput.SpeechSlice(true);
            double before=0,after=0;
            for(int i=0;i<frames.Count;i++)
            {
                var block=cleaner.Process(frames[i],out var voiced);
                if(block.Length!=640 || block.Any(x=>!float.IsFinite(x) || Math.Abs(x)>1))throw new Exception("Bad downsample");
                if(i is >=15 and <50){
                    before+=frames[i].Average(x=>x*x);
                    after+=block.Average(x=>x*x);
                }
                if(slice.Push(block,_=>{},voiced))break;
                if(i==49 && slice.Samples.Length!=0)throw new Exception("Noise triggered speech");
            }
            double reduction=10*Math.Log10(before/after);
            Console.WriteLine($"{mode} steady synthetic noise reduction {reduction:F1} dB");
            if(reduction<6 || slice.Samples.Length==0)throw new Exception("Noise suppression check failed");
            using var audio=new MemoryStream();
            using(var output=new NAudio.Wave.WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(audio),new NAudio.Wave.WaveFormat(48000,16,1)))
                foreach(var frame in frames)output.WriteSamples(frame,0,frame.Length);
            audio.Position=0;
            var engine=new WhisperInput(true){TestWave=audio,Suppression=mode};
            try{
                string text=engine.Listen(_=>{},default,default).GetAwaiter().GetResult();
                Console.WriteLine(mode+" mixed speech: "+text);
                if(!text.TrimEnd('.','!').Equals("Please open the window",StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Noisy voice recognition failed");
            }finally{engine.Release();}
        }
    }

    static int CheckSpeech()
    {
        using var wave=new MemoryStream();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var speech=new WhisperInput(true){TestWave=wave};
        speech.Say("Please open the window","",timeout.Token).GetAwaiter().GetResult();
        CheckSuppression(wave);
        wave.Position=0;
        var silent=new WhisperInput.SpeechSlice(true);
        for(int i=0;i<500;i++)silent.Push(new float[640],_=>{});
        if(silent.Samples.Length!=0)throw new Exception("Silence reached decoder");
        var results=new List<long>();
        using(var wav=new NAudio.Wave.WaveFileReader(wave))Console.WriteLine($"Fixture length {wav.TotalTime.TotalSeconds:F2} s");
        try{
            for(int i=0;i<7;i++)
            {
                if(i==6)speech.Suppression="Off";
                wave.Position=0;
                var watch=System.Diagnostics.Stopwatch.StartNew();
                var result=speech.Listen(_=>{},timeout.Token,default).GetAwaiter().GetResult();
                long ms=watch.ElapsedMilliseconds;
                Console.WriteLine($"Whisper CPU turn {i+1}: {ms} ms · {result}");
                if(!result.TrimEnd('.','!').Equals("Please open the window",StringComparison.OrdinalIgnoreCase))return 1;
                if(i is >0 and <6)results.Add(ms);
            }
            Console.WriteLine("Median repeat ms "+results.Order().ElementAt(2));
            var releaseClip=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var clips=0;
            speech.TestWave=null;
            speech.TestPlay=(_,token)=>++clips==1?releaseClip.Task.WaitAsync(token):Task.CompletedTask;
            speech.Say("First.","",timeout.Token).GetAwaiter().GetResult();
            if(speech.Drain().IsCompleted || clips!=1)throw new Exception("First clip did not start");
            var second=speech.Say("Second.","",timeout.Token);
            releaseClip.SetResult();
            second.GetAwaiter().GetResult();
            speech.Drain().GetAwaiter().GetResult();
            if(clips!=2)throw new Exception("Missing queued clip");
            Console.WriteLine("Ordered Kokoro clips completed");
            var segments=new SpeechSentences();
            var parts=segments.Push("Cost 2.").Concat(segments.Push("50. \x60\x60")).Concat(segments.Push("\x60secret.\x60\x60\x60 Done",true)).ToArray();
            if(!parts.SequenceEqual(new[]{"Cost 2.50.","Code is shown in the chat.","Done"}))throw new Exception("Voice segmentation");
            foreach(var id in Kokoro.Voices.Keys){
                using var engine=new Kokoro(id);
                var clip=engine.Render("Please open the window.",timeout.Token).Single();
                if(clip.Length<12000 || !clip.All(float.IsFinite) || clip.Max()<0.02)throw new Exception("Invalid speech for "+id);
                Console.WriteLine($"{id} {clip.Length} samples");
            }
            return 0;
        }finally{speech.Release();}
    }
    sealed class TestDesktop : DesktopActions
    {
        internal string[] files=[], folders=[];
        internal string clipboard="", notice="";
        internal string? destination;
        internal BitmapSource? image;
        internal bool yes;
        internal int approvals;
        internal bool ignoreInstructionApprovals;
        internal ResearchDecision? researchDecision;
        internal int tabChoices;
        public override ResearchDecision ApproveResearch(Window owner,string request,CancellationToken ct,bool askTabs)
        {
            approvals++;
            if(askTabs)tabChoices++;
            return researchDecision??new(yes?ResearchScope.Reply:ResearchScope.Deny);
        }
        internal bool includeSensitive;
        public override bool Approve(Window owner,string request,CancellationToken ct=default,Action<bool>? remember=null,Action<bool>? computerScope=null)
        {if(ignoreInstructionApprovals && request.Contains("Read applicable project instructions",StringComparison.Ordinal))return true;
            approvals++;
            remember?.Invoke(yes);if(yes)computerScope?.Invoke(includeSensitive);return yes;}
        internal string? explorerFolder;
        public override void OpenExplorer(Window owner,string folder)=>explorerFolder=folder;
        internal string? terminalFolder;
        public override void OpenTerminal(Window owner,string folder)=>terminalFolder=folder;
        internal string? pickedDirectory;
        public override string[] PickFiles(Window owner,OpenFileDialog dialog){pickedDirectory=dialog.InitialDirectory;return files;}
        public override string[] PickFolders(Window owner,OpenFolderDialog dialog)=>folders;
        public override string? SaveAs(Window owner,SaveFileDialog dialog)=>destination;
        internal string lastConfirmation="";
        public override bool Confirm(Window owner,string message,string title){lastConfirmation=message;return yes;}
        internal string lastNoticeMessage="";
        public override void Notice(Window owner,string message,string title){notice=title;lastNoticeMessage=message;}
        public override string[] ClipboardFiles()=>[];
        public override BitmapSource? ClipboardImage()=>image;
        public override void Copy(string text)=>clipboard=text;
        public override void Paste(TextBox box)=>box.SelectedText=clipboard;
    }
    static IEnumerable<T> Nodes<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T found) yield return found;
        foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            foreach(var descendant in Nodes<T>(child)) yield return descendant;
    }
    static int CheckFlows()
    {
        var dir=Directory.CreateTempSubdirectory("LocDexFlow-");
        var clicks=0;
        var assertions=0;
        string last="";
        try
        {
            var env=new TestDesktop();
            string data=Path.Combine(dir.FullName,"workspace.json");
            string file=Path.Combine(dir.FullName,"example.txt");
            File.WriteAllText(file,"test contents");
            string other=Directory.CreateDirectory(Path.Combine(dir.FullName,"other")).FullName;
            env.files=[file]; env.folders=[dir.FullName,other];
            var s=new Shell(data,Path.Combine(dir.FullName,"Custom memory ü")){desktop=env,Opacity=0,ShowActivated=false,ShowInTaskbar=false};
            s.Show();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(s.Dispatcher));
            CheckEspProfiles(dir.FullName,Assert);
            void Assert(bool ok,string message)
            {
                if(!ok) throw new Exception(message);
                Console.WriteLine("PASS "+message);
                assertions++;
            }
            static string Label(Button b)=>b.Content as string??Nodes<TextBlock>(b).LastOrDefault()?.Text??"";
            static Button Find(DependencyObject root,string name)=>Nodes<Button>(root).FirstOrDefault(b=>
                Equals(b.ToolTip,name)||Label(b)==name||Nodes<TextBlock>(b).Any(t=>t.Text==name))
                ??throw new Exception("Missing button "+name);
            void Click(Button b)
            {
                last=b.ToolTip?.ToString()??Label(b);
                if(!b.IsEnabled || !b.IsVisible) throw new Exception("Unavailable "+last);
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                clicks++;
                s.UpdateLayout();
            }
            void Choose(string label)=>Click(Find(s.flyout!.Child,label));
            void Menu(string menu,string command)
            {
                if(menu=="File" && command is "Attach files…" or "Share…" or "Archive chat" or "New standalone chat" or "New tab" or "Settings…" or "Summary")
                {
                    Click(Find(s.MenuBar,"View"));Choose("Open command menu");s.Query.Text=command;Click(Find(s.Results,command));return;
                }
                Click(Find(s.MenuBar,menu));Choose(command);
            }
            void Setting(string title)
            {
                var row=s.PageBody.Children.OfType<Border>().First(b=>Nodes<TextBlock>(b).Any(t=>t.Text==title));
                Click(Nodes<Button>(row).First());
            }
            void Dialog(Action launch,string title,Action<Window> verify,Window? owner=null)
            {
                Exception? error=null;
                bool opened=false;
                s.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var w=(owner??s).OwnedWindows.OfType<Window>().FirstOrDefault(d=>d.IsVisible);
                    if(w==null) return;
                    try {opened=true;if(w.Title!=title)throw new Exception("Unexpected dialog "+w.Title);verify(w);}
                    catch(Exception ex){error=ex;}
                    finally {if(w.IsVisible)w.Close();}
                }));
                launch();
                if(error!=null) throw error;
                Assert(opened,"Dialog "+title);
            }
            void SendMessage()
            {
                Click(s.Send);
                var timeout=DateTime.UtcNow.AddSeconds(5);
                while(s.copying && DateTime.UtcNow<timeout)
                    s.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                Assert(!s.copying && !s.Send.IsEnabled,"Send completes");
            }
            s.UpdateLayout();
            var prompts = new DesktopActions();
            bool accepted = false;
            Dialog(()=>accepted=prompts.Confirm(s,"Test request","Approve for me?"),"Approve for me?",w=>{
                Assert(w.WindowStyle==WindowStyle.None && Find(w,"No").IsDefault && !Find(w,"Yes").IsDefault,
                    "Themed confirmation defaults to No");
                Click(Find(w,"No"));
            });
            Assert(!accepted,"No declines confirmation");
            Dialog(()=>accepted=prompts.Confirm(s,"Test request","Confirm"),"Confirm",w=>Click(Find(w,"Yes")));
            Assert(accepted,"Explicit Yes accepts confirmation");
            Dialog(()=>accepted=prompts.Confirm(s,"Test request","Confirm"),"Confirm",w=>Click(Find(w,"Close")));
            Assert(!accepted,"Closing confirmation declines");
            Dialog(()=>prompts.Notice(s,"Test notice","LocDex"),"LocDex",w=>Click(Find(w,"OK")));
            Assert(s.MenuBar.Visibility==Visibility.Visible && s.Hamburger.Visibility==Visibility.Collapsed,"Initial hamburger collapsed while menu bar shows");
            Menu("View","Toggle sidebar");
            Assert(!s.Sidebar.IsVisible,"Menu bar View to sidebar");
            Click(Find(s.Root,"Toggle sidebar (Ctrl+B)"));
            Assert(s.Sidebar.IsVisible,"Title bar sidebar");
            Click(s.ModePicker);Choose("LocDex Chat");
            Assert(s.Current.General && !s.Access.IsVisible,"Chat mode");
            Click(s.ModePicker);Choose("LocDex Code");
            Assert(!s.Current.General,"Code mode");
            var espServer=new EspServer();
            using var espClient=new System.Net.Http.HttpClient(espServer){BaseAddress=new("http://127.0.0.1:8080/")};
            s.testEsp=espClient;
            Click(s.MonitorButton);
            Assert(s.MonitorPane.IsVisible && s.monitorSession!=null && s.monitorBars.Count==7 && s.monitorLabels.ContainsKey("tokens"),"Monitor opens with seven hardware gauges");
            static bool EspColour(Button button,bool on)=>button.Content is Border track &&
                track.Background.ToString()==(on?"#FF28DA76":"#FFFFFFFF") &&
                track.Child is System.Windows.Shapes.Ellipse thumb && thumb.Fill.ToString()=="#FF181818" &&
                thumb.HorizontalAlignment==(on?HorizontalAlignment.Right:HorizontalAlignment.Left);
            s.SetEsp(new("Fixture",false));
            Assert(EspColour(s.monitorEsp!,false),"Panel ESP off is white");
            Assert(s.monitorEspHint?.Text.Contains("next reply")==true && s.monitorEspHint.Text.Contains("No restart"),
                "Live ESP tells users to continue in the same thread");
            Click(s.monitorEsp!);UntilReady(()=>!s.espSaving);
            Assert(espServer.enabled==true && espServer.writes==1 && s.espState?.Enabled==true,"Panel enables ESP directly");
            Assert(EspColour(s.monitorEsp!,true),"Panel ESP on is green");
            Click(Find(s.MonitorPane,"Close local AI monitor"));
            Assert(!s.MonitorPane.IsVisible && s.monitorSession==null,"Hidden monitor stops polling");
            s.Prompt.Text="Saved draft";
            Click(s.ModePicker);Choose("Codex history");
            Assert(s.ArchiveView.IsVisible && !s.Desk.IsVisible && s.archiveIndex.Chats.Count==0,"Separate Codex sidebar");
            var fixtureZip=Path.Combine(dir.FullName,"chatgpt.zip");
            using(var z=System.IO.Compression.ZipFile.Open(fixtureZip,System.IO.Compression.ZipArchiveMode.Create))
            using(var writer=new StreamWriter(z.CreateEntry("conversations-000.json").Open()))
                writer.Write("""
                [{"id":"1","title":"Sample export","current_node":"b","mapping":{
                    "a":{"parent":null,"message":{"author":{"role":"user"},"content":{"content_type":"text","parts":["Hello"]}}},
                    "b":{"parent":"a","message":{"author":{"role":"assistant"},"content":{"content_type":"text","parts":["Hi"]}}}}},
                 {"id":"2","title":"Second export","current_node":"c","mapping":{
                    "c":{"parent":null,"message":{"author":{"role":"user"},"content":{"content_type":"text","parts":["Second"]}}}}}]
                """);
            var store=s.ArchiveFor("ChatGPT");
            store.Sync(fixtureZip);
            var originalFiles=env.files;
            env.files=[fixtureZip];
            Click(s.ModePicker);Choose("Import newer ChatGPT export");UntilReady(()=>!s.syncing);
            Assert(s.archiveSource=="Codex" && env.notice=="History updated","ChatGPT sync opens picker without changing modes");
            env.files=originalFiles;
            File.Delete(fixtureZip);
            Click(s.ModePicker);Choose("ChatGPT history");
            Assert(s.archiveIndex.Chats.Count==2 && s.library.Chats.Count==0,"ChatGPT import deduplicates and survives source removal");
            Assert(s.MoveSidebarEntry(new("chatgpt",null,"2"),new("chatgpt",null,"1"),false),"Reorder saved chats");
            s.ArchiveQuery.Text="Sample";
            Click(Find(s.History,"Sample export"));
            Assert(s.archiveLines.Count==2 && s.archiveLines.Last().Text=="Hi","Read retained conversation");
            void ExportClick(string target)
            {
                Click(Find(s.History,"Export "+target+" to shared memory"));
                var until=DateTime.UtcNow.AddSeconds(10);
                while(s.exporting && DateTime.UtcNow<until)s.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                Assert(!s.exporting,"Finished "+target+" export action");
            }
            env.yes=false;
            ExportClick("chat");
            Assert(!Directory.Exists(s.SharedFolder),"Cancelled export writes nothing");
            env.yes=true;
            ExportClick("chat");
            var single=env.explorerFolder!;
            Assert(Directory.GetFiles(single,"*.txt").Length==1 && File.ReadAllText(Directory.GetFiles(single).Single()).Contains("[0002] ChatGPT"),"Single chat export includes reply");
            ExportClick("project");
            var exported=Directory.GetFiles(env.explorerFolder!,"*.txt").Order().ToArray();
            Assert(single!=env.explorerFolder && exported.Length==2 && Path.GetFileName(exported[0])=="0001 - Second export.txt" &&
                Path.GetFileName(exported[1])=="0002 - Sample export.txt","Project ignores filter and preserves sidebar order and earlier snapshot");
            var matched=SharedHistory.Search(s.SharedFolder,"Hello",default);
            Assert(matched.Contains("Hi") && matched.Split("Sample export").Length==2,"Newest shared snapshot selected once");
            env.yes=false;
            env.explorerFolder=null;
            Click(s.ModePicker);Choose("LocDex Code");
            Assert(!s.ArchiveView.IsVisible && s.Prompt.Text=="Saved draft","Archive preserves active draft");
            s.Prompt.Clear();
            Click(Find(s.Root,"Share"));
            Assert(env.notice=="Share","Empty share guard");
            Dialog(()=>Click(s.AddFolder),"Create project",w=>{
                Click(Find(w,"+  Add folder"));
                Click(Find(w,"Make primary"));
                Nodes<TextBox>(w).Single().Text="Flow project";
                Click(Find(w,"Create project"));
            });
            var key=s.Current.Folder;
            Assert(s.Primary(key)==other && s.NameOf(key)=="Flow project","Project source order");
            Button ProjectButton(string action)=>Find(s.History.Children.OfType<DockPanel>()
                .First(r=>Nodes<TextBlock>(r).Any(t=>t.Text=="Flow project")),action);
            void RightClick(FrameworkElement row)
            {
                row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                    {RoutedEvent=Mouse.PreviewMouseUpEvent});
                if(s.sidebarMenu?.IsOpen!=true)throw new Exception("Missing sidebar menu");
                s.sidebarMenu.UpdateLayout();
            }
            void ProjectContext()=>RightClick(s.History.Children.OfType<DockPanel>().First(r=>r.Tag is SidebarEntry entry && entry.Project && entry.Folder==key));
            void ChatContext(Chat chat)=>RightClick(s.History.Children.OfType<DockPanel>().First(r=>r.Tag is SidebarEntry entry && entry.Chat==chat));
            void SelectAction(params string[] names)
            {
                ItemsControl parent=s.sidebarMenu!;
                foreach(string name in names)
                {
                    var item=parent.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,name));
                    if(!item.IsEnabled)throw new Exception("Disabled "+name);
                    if(item.HasItems){item.IsSubmenuOpen=true;item.UpdateLayout();parent=item;continue;}
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,item));
                    clicks++;
                }
                s.UpdateLayout();
            }
            ProjectContext();
            Assert(s.sidebarMenu!.Items.OfType<MenuItem>().Select(i=>i.Header).SequenceEqual(new[]{"Pin","Edit","Move to section","Open in Explorer","Mark all as read","Archive chats","Remove project"}),"Project context menu order");
            SelectAction("Open in Explorer");Assert(env.explorerFolder==other,"Explorer targets primary folder");
            ProjectContext();
            s.sidebarMenu!.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(s.sidebarMenu),
                Environment.TickCount,Key.P){RoutedEvent=Keyboard.PreviewKeyDownEvent});
            Assert(s.library.Pins.Contains(key),"Project P shortcut");
            Assert(s.OrderedProjects.First()==key,"Project pin");
            Click(ProjectButton("Unpin project"));
            Assert(!s.library.Pins.Contains(key),"Project unpin");
            ProjectContext();
            Dialog(()=>SelectAction("Edit"),"Edit project",w=>{
                Click(Find(w,"Remove folder from project"));Click(Find(w,"Save"));
            });
            Assert(s.Primary(key)==dir.FullName,"Edit primary folder");
            Click(ProjectButton("Collapse folder"));
            Assert(s.collapsedProjects.Contains(key),"Collapse");
            Click(ProjectButton("Expand folder"));
            Assert(!s.collapsedProjects.Contains(key),"Expand");
            Click(s.ProjectPicker);Click(Find(s.Results,"Flow project"));
            Assert(s.Current.Folder==key,"Project picker");
            var original=s.Current;
            s.Prompt.Text="Keep draft";
            Click(s.ProjectPicker);
            s.Query.Text="Flow proj";
            Assert(s.Results.Children.Count==1,"Search projects");
            Click(Find(s.Results,"Flow project"));
            Assert(s.Prompt.Text=="Keep draft" && s.Current==original,"Project picker retains draft");
            Click(s.TabSwitch);
            Assert(s.Workspace.IsVisible && s.ContentPane.IsVisible && s.Divider.IsVisible && s.Tabs.Children.Count==1,"Show tabs beside chat");
            foreach(var tool in DefaultTools)
            {
                Click(Find(s.TabPage,tool));
                Assert(s.Pane.Items[s.Pane.Index].Tool==tool,"Tile "+tool);
                if(tool=="Side chat")
                {
                    Nodes<TextBox>(s.TabPage).Single().Text="Side note";
                    Click(Find(s.TabPage,"Send to side chat"));Click(Find(s.TabPage,"Copy chat"));
                    Assert(env.clipboard=="Side note" && s.Prompt.Text=="Keep draft","Side chat separate from draft");
                }
                if(tool=="Terminal")
                {
                    Click(Find(s.TabPage,"Open Windows Terminal"));
                    Assert(env.terminalFolder==dir.FullName,"Terminal working directory handed to adapter");
                }
                if(tool=="Page")
                {
                    env.destination=Path.Combine(other,"draft.md");
                    Nodes<TextBox>(s.TabPage).Single().Text="Local page";
                    Click(Find(s.TabPage,"Save as…"));Click(Find(s.TabPage,"Copy"));
                    Assert(File.ReadAllText(env.destination)=="Local page" && env.clipboard=="Local page","Page export");
                }
                if(tool=="Files")Assert(Find(s.TabPage,"example.txt").IsVisible,"Source files listed");
                Click(Find(s.Tabs,"Close tab (Ctrl+W)"));
                Click(s.TabSwitch);
            }
            Menu("View","Reopen closed tab");
            Assert(s.Pane.Items[s.Pane.Index].Tool=="Files","Reopen closed content");
            s.ShowTabMenu(Find(s.Tabs,"Files"),s.Pane.Index);s.UpdateLayout();Choose("Pin to sidebar");
            s.HideContentClick(s.TabSwitch,new());s.UpdateLayout();
            Click(Find(s.History,"Open pinned tab · Files"));
            Assert(s.Pane.Visible && s.Pane.Items[s.Pane.Index].Tool=="Files","Pinned tab restores hidden workspace");
            s.ShowTabMenu(Find(s.Tabs,"Files"),s.Pane.Index);s.UpdateLayout();Choose("Unpin from sidebar");
            Assert(!s.Pane.Items.Any(p=>p.SidebarPin),"Unpin tab");
            Click(Find(s.Tabs,"Files"));
            Click(Find(s.Tabs,"Close tab (Ctrl+W)"));
            Click(Find(s.Tabs,"Close tab (Ctrl+W)"));
            Click(s.TabSwitch);
            Click(Find(s.TabPage,"More tools and shortcut options"));Choose("Customize");
            Click(Find(s.TabPage,"Pin Keyboard shortcuts"));
            Click(Find(s.TabPage,"Move Keyboard shortcuts up"));
            Assert(s.library.TabShortcuts[3]=="Keyboard shortcuts","Customize shortcuts");
            Click(Find(s.TabPage,"Unpin Keyboard shortcuts"));
            Click(Find(s.TabPage,"Reset to default"));Click(Find(s.TabPage,"Done"));
            Assert(s.library.TabShortcuts.Count==4,"Reset shortcuts");
            Nodes<TextBox>(s.TabPage).Single().Text="file";
            Click(Find(s.TabPage,"Open file…"));
            Assert(s.TabPage.Content is TextBox {Text:"test contents",IsReadOnly:true},"Preview file");
            Click(s.NewContent);
            Click(Find(s.TabPage,"More tools and shortcut options"));Choose("Conversation");
            Assert(s.Pane.Items.Count==2 && s.Current==original && s.Prompt.Text=="Keep draft","Content tabs preserve draft");
            Click(s.FullView);
            Assert(!s.Workspace.IsVisible && s.ContentPane.IsVisible,"Full view");
            Click(s.FullView);
            Click(s.TabSwitch);
            Assert(s.Workspace.IsVisible && !s.ContentPane.IsVisible,"Hide tabs");
            Click(s.TabSwitch); Click(Find(s.Tabs,"example.txt"));
            Assert(s.TabPage.Content is TextBox {Text:"test contents"},"Retained content");
            Click(Find(s.Tabs,"Close tab (Ctrl+W)"));
            Assert(s.Pane.Items.Count==1,"Close tab");
            Click(Find(s.Nav,"New chat"));
            Assert(!s.ContentPane.IsVisible && s.Current!=original,"New chat isolated");
            Click(s.Back);
            Assert(s.Current==original && s.Pane.Items.Count==1 && s.ContentPane.IsVisible,"Back restores workspace");
            Click(s.Forward); Menu("View","Back"); Menu("View","Forward"); Click(s.Back);
            Click(s.TabSwitch);
            Menu("File","New tab");Assert(s.Current==original && s.Pane.Items.Count==2,"File new tab");
            Menu("View","Hide tabs");
            Click(s.AddButton); Choose("Attach files…");
            Assert(s.pending.Single()==file,"Attach file");
            Click(Find(s.Attachments,"Remove attachment"));
            Assert(s.pending.Count==0,"Remove attachment");
            env.image=BitmapSource.Create(1,1,96,96,System.Windows.Media.PixelFormats.Bgra32,null,new byte[]{0,1,2,255},4);
            Click(s.AddButton); Choose("Paste picture");
            Assert(s.pending.Count==1 && File.Exists(s.pending[0]),"Paste picture");
            string photo=Path.GetFileName(s.pending.Single());
            Dialog(()=>Click(Find(s.Attachments,photo)),photo,w=>Assert(w.Content is Image,"Preview staged photo"));
            env.image=null;
            Menu("File","Attach files…");SendMessage();
            Assert(s.Current.Turns.Single().Files.Length==2,"Message attachments");
            Click(Find(s.Messages,photo));
            Dialog(()=>Choose("View picture"),photo,w=>Assert(w.Content is Image,"Preview saved picture"));
            Click(s.TabSwitch);
            Click(Find(s.TabPage,photo));Assert(s.TabPage.Content is Image,"Suggested picture opens in content tab");
            Click(s.TabSwitch);
            Click(Find(s.Messages,"example.txt"));
            env.destination=Path.Combine(other,"copy.txt");
            Choose("Save a copy…");Assert(File.ReadAllText(env.destination)=="test contents","Save attachment copy");
            s.Prompt.Text="Second message";SendMessage();
            Menu("View","Find");
            s.FindText.Text="message";
            Assert(s.MatchCount.Text=="1 / 1","Find matches current chat");
            Click(Find(s.FindBar,"Find next"));Click(Find(s.FindBar,"Find previous"));Click(Find(s.FindBar,"Close find"));
            Menu("View","Open command menu");s.Query.Text="Actual size";
            Click(Find(s.Results,"Actual size"));
            Assert(!s.SearchBar.IsVisible && s.library.Zoom==100,"Command menu executes action");
            env.destination=Path.Combine(other,"share.txt");
            Dialog(()=>Click(Find(s.Root,"Share")),"Share chat",w=>{
                Nodes<ComboBox>(w).Single().SelectedIndex=1;
                Click(Find(w,"Copy"));Click(Find(w,"Save as…"));Click(Find(w,"Done"));
            });
            Assert(env.clipboard=="Second message" && File.ReadAllText(env.destination)=="Second message","Share selected scope only");
            Click(s.SummaryButton);Click(s.PinSummary);
            Dialog(()=>Click(Find(s.SummaryBody,"Save local summary")),"Summary",w=>Click(Find(w,"Done")));
            Assert(s.library.SummaryPinned && s.Current.Activity.Outputs.Count==1,"Pinned summary output");
            Click(Find(s.SummaryBody,"Conversation summary · 2 messages"));
            Assert(s.TabPage.Content is TextBox t && t.Text.Contains("Second message"),"Open summary output in tab");
            Click(Find(s.Root,"Close summary (Esc)"));Click(s.TabSwitch);
            ChatContext(original);
            Assert(s.sidebarMenu!.Items.OfType<MenuItem>().Select(i=>i.Header).SequenceEqual(new[]{"Rename","Pin","Mark as unread","Open in new window","Move to project","Move to section","Branch chat","Share","Copy","Archive","Permanently delete"}),"Chat context menu order");
            SelectAction("Mark as unread");
            Assert(original.Unread,"Unread marker");
            ProjectContext();SelectAction("Mark all as read");Assert(!original.Unread,"Mark project read");
            ChatContext(original);SelectAction("Copy","Chat title");Assert(env.clipboard==original.Title,"Copy title");
            ChatContext(original);SelectAction("Open in new window");
            Assert(s.chatWindows[original].IsVisible,"Open in new window");s.chatWindows[original].Close();
            ChatContext(original);SelectAction("Pin");
            Assert(s.Current.Pinned,"Pin chat");
            ChatContext(original);
            Dialog(()=>SelectAction("Rename"),"Rename chat",w=>{Nodes<TextBox>(w).Single().Text="Reviewed";Click(Find(w,"Save"));});
            Assert(s.Current.Title=="Reviewed","Rename chat");
            ChatContext(original);SelectAction("Archive");
            Assert(original.Archived && (!s.Back.IsEnabled || s.trail[s.Destination(-1)]!=original),"Archive excluded from Back");
            Menu("File","Settings…");Click(Find(s.Sections,"Archived chats"));Setting("Reviewed");
            Assert(!original.Archived,"Restore from archive");
            Click(s.ReturnButton);
            Click(Find(s.Nav,"Search"));s.Query.Text="Second message";
            Click(Find(s.Results,"Reviewed"));Assert(s.Current==original,"Search result opens chat");
            s.Query.Clear();
            Click(s.WebButton);Choose("Permission settings…");
            Assert(s.PageTitle.Text==WebSettings && !Nodes<TextBlock>(s.PageBody).Any(t=>t.Text=="File attachments"),"Web permissions stay with browser controls");
            foreach(var name in new[]{"Browser automation","Web research"})Setting(name);
            Setting("Allow for this chat");Assert(original.AllowWebForChat,"Settings grant updates this chat");
            Setting("Allow for this chat");Assert(!original.AllowWebForChat,"Settings revoke updates this chat");
            Click(Find(s.Sections,ChatSettings));Setting("File attachments");
            Assert(s.library.AllowAutomationRequests && s.library.AllowResearchRequests && !s.library.AllowFiles,"Permission switches");
            Click(s.ReturnButton);Click(s.AddButton);Choose("Enable attachments…");
            Assert(s.PageTitle.Text==ChatSettings,"Attachment menu opens Chat & files");Setting("File attachments");
            Click(Find(s.Sections,"Personalization"));
            Nodes<TextBox>(s.PageBody).Single().Text="Instructions";
            Click(Find(s.PageBody,"Save instructions"));Click(s.ReturnButton);
            Click(s.AddButton);Choose("Insert custom instructions");
            Assert(s.Prompt.Text.Trim()=="Instructions","Saved instructions inserted");
            Click(s.ModelButton);
            Assert(Nodes<TextBlock>(s.flyout!.Child).Any(t=>t.Text=="Start AI") &&
                !Nodes<TextBlock>(s.flyout.Child).Any(t=>t.Text=="Stop AI"),"Offline model menu offers only Start AI");
            Choose("Local AI settings");Assert(s.PageTitle.Text=="Models","Model settings");Click(s.ReturnButton);
            Click(s.LocalButton);Choose("On your computer");Assert(!s.inSettings && s.flyout==null,"Run location menu");
            foreach(var tip in new[]{"Context window · No model connected","Prompt cache · No data"})
            {
                Click(Find(s.Meters,tip));Choose("Usage details");Assert(s.PageTitle.Text=="Usage",tip);Click(s.ReturnButton);
            }
            bool display=false;
            Dialog(()=>display=s.AskResearchView(),"Longer research",w=>Click(Find(w,"Show tabs")));
            Assert(display,"Show longer research in tabs");
            Dialog(()=>display=s.AskResearchView(),"Longer research",w=>Click(Find(w,"Background")));
            Assert(!display,"Keep longer research in background");
            foreach(bool include in new[]{false,true}){
                bool desktopAllowed=false,sensitiveAllowed=!include;
                Dialog(()=>desktopAllowed=new DesktopActions().Approve(s,"Desktop fixture",computerScope:b=>sensitiveAllowed=b),
                    "Allow computer use for this task?",w=>{
                        var sensitive=Nodes<CheckBox>(w).Single();
                        if(sensitive.IsChecked!=false)throw new Exception("Sensitive actions must be opt-in");
                        sensitive.IsChecked=include;
                        Click(Find(w,"Allow for this task"));
                    });
                Assert(desktopAllowed && sensitiveAllowed==include,"One desktop grant, sensitive actions "+include);
            }
            foreach(var option in new[]{"Deny","Allow once"})
            {
                bool allowed=false;
                Dialog(()=>allowed=new DesktopActions().Approve(s,"Create sample.txt\nfixture"),"Allow this project action?",w=>{
                    Assert(Nodes<TextBox>(w).Single().Text.Contains("sample.txt"),"Approval target");
                    Click(Find(w,option));
                });
                Assert(allowed==(option=="Allow once"),"Approval dialog "+option);
            }
            Click(s.Access);Choose("Permission settings…");
            Assert(s.rememberScope==null,"Approval memory defaults off");
            Setting("Remember my choice");Click(s.ReturnButton);
            Assert(s.rememberScope!=null,"Enable approval memory in Settings");
            var request=new ProjectTools.Request("Test action",true,false,false,ChoiceKey:"test");
            ProjectTools.Grant Ask(ProjectTools.Request action)=>s.AskProject(action,"Fixture",default,true);
            s.desktop=prompts;
            Dialog(()=>Ask(request),"Allow this project action?",w=>{
                Assert(Nodes<CheckBox>(w).Single().IsChecked==true,"Remember checkbox enabled");
                Click(Find(w,"Close"));
            });
            Assert(s.approvalChoices.Count==0,"Closing a prompt never remembers denial");
            Dialog(()=>Ask(request),"Allow this project action?",w=>{
                Nodes<CheckBox>(w).Single().IsChecked=false;
                Click(Find(w,"Allow once"));
            });
            Assert(s.approvalChoices.Count==0,"One-time override");
            Dialog(()=>Ask(request),"Allow this project action?",w=>Click(Find(w,"Allow and remember")));
            s.desktop=env;
            int asked=env.approvals;
            Assert(Ask(request)==ProjectTools.Grant.Remembered && env.approvals==asked,"Identical approval reused");
            var fingerprints=new[]{
                ProjectTools.ChoiceKey("write_file","root","a","one",false,null,""),
                ProjectTools.ChoiceKey("write_file","root","a","two",false,null,""),
                ProjectTools.ChoiceKey("write_file","root","b","one",false,null,""),
                ProjectTools.ChoiceKey("write_file","root","a","one",true,null,""),
                ProjectTools.ChoiceKey("fetch_url","root","","",false,new Uri("https://example.invalid/a"),""),
                ProjectTools.ChoiceKey("fetch_url","root","","",false,new Uri("https://example.invalid/b"),"")
            };
            Assert(fingerprints.Distinct().Count()==fingerprints.Length,"Different paths, contents, operations and URLs require fresh decisions");
            env.yes=false;
            Assert(Ask(request with {Computer=true})==ProjectTools.Grant.Denied && env.approvals==asked+1,"Exact project choices never grant computer control");
            void DeniedCommand(string text)
            {
                var tools=s.ToolsFor(s.Current,default)!;
                var task=tools.Execute("run_command",System.Text.Json.JsonSerializer.Serialize(new {command=text,unrestricted=true,reason="fixture"}),default);
                while(!task.IsCompleted)s.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                task.GetAwaiter().GetResult();
                Assert(tools.Blocked,"Command denied");
            }
            DeniedCommand("Write-Output 1");
            DeniedCommand("Write-Output 1");
            Assert(env.approvals==asked+2,"Remember denial across tool calls");
            DeniedCommand("Write-Output 2");
            Assert(env.approvals==asked+3,"Changed command prompts again");
            Click(s.Access);Choose("Permission settings…");Setting("Remembered choices");Click(s.ReturnButton);
            Assert(s.approvalChoices.Count==0 && s.rememberScope!=null,"Forget all clears saved decisions");
            Ask(request);
            Click(s.Access);Choose("Remember my choice");
            Assert(s.rememberScope==null && s.approvalChoices.Count==0,"Disabling clears decisions");
            Click(s.Access);Choose("Remember my choice");
            Ask(request);
            var priorChat=s.Current;
            s.New(priorChat.Folder);
            Assert(s.rememberScope==null && s.approvalChoices.Count==0,"Switching chats clears decisions");
            s.Open(priorChat);
            s.ToggleRemember();
            Ask(request);
            env.yes=true;s.SetAccess(1);s.SetAccess(0);env.yes=false;
            Assert(s.rememberScope==null && s.approvalChoices.Count==0,"Switching permission mode clears decisions");
            var alerts=new List<bool>();
            s.showApprovalAlert=alerts.Add;
            s.WindowState=WindowState.Minimized;
            bool approved=false;
            Dialog(()=>approved=new DesktopActions().Approve(s,"Private test request"),"Allow this project action?",w=>{
                Assert(alerts.SequenceEqual(new[]{true}) && s.pendingReview==w && s.Title.Contains("Approval needed"),
                    "Minimized approval displays dialog and requests one alert");
                s.OpenFromTray();
                Assert(s.WindowState!=WindowState.Minimized && w.IsVisible && w.DialogResult==null,
                    "Notification opens pending review without authorizing");
                Click(Find(w,"Deny"));
            });
            Assert(!approved && s.pendingReview==null && alerts.SequenceEqual(new[]{true,false}) && s.Title=="LocDex",
                "Deny clears pending notification");
            using(var timeout=new CancellationTokenSource())
            {
                s.WindowState=WindowState.Minimized;
                s.showApprovalAlert=pending=>{if(pending)timeout.Cancel();};
                Assert(!new DesktopActions().Approve(s,"Expiring request",timeout.Token) && s.pendingReview==null,
                    "Cancelled request closes pending dialog without granting access");
            }
            s.showApprovalAlert=null;
            s.WindowState=WindowState.Normal;
            Click(s.Access);Choose("Full access");Assert(s.accessMode==0,"Decline full access");
            env.yes=true;
            foreach(var mode in Modes){Click(s.Access);Choose(mode);Assert(s.AccessText.Text.StartsWith(mode),mode);}
            var active=s.Current;
            var activeTab=s.Pane.Items[s.Pane.Index];
            var savedHistory=s.Current.Turns.ToArray();
            s.AddFiles([file]);
            var savedDraft=s.Prompt.Text;
            s.useBasalt=true;
            s.models=["Model A","Model B"];
            s.selected="Model A";
            s.testModelLoad=id=>Task.FromResult(new ModelState(id,8192,true,false,true));
            s.running=new CancellationTokenSource();
            Click(s.ModelButton);
            Assert(!Nodes<TextBlock>(s.flyout!.Child).Any(t=>t.Text=="Start AI") &&
                Nodes<TextBlock>(s.flyout.Child).Any(t=>t.Text=="Stop AI"),"External model menu offers Stop AI instead of Start AI");
            Choose("Model B");
            Assert(s.queuedModel?.model=="Model B" && s.selected=="Model A","Queue without interrupting active model");
            Click(s.ModelButton);Choose("Cancel model switch");
            Assert(s.queuedModel==null && s.selected=="Model A","Cancel queued model");
            Click(s.ModelButton);Choose("Model B");
            s.running.Dispose();s.running=null;
            s.FinishModelSwitch().GetAwaiter().GetResult();
            Assert(s.selected=="Model B" && s.accessMode==2 && s.Current==active && s.Current.Folder==key &&
                s.Prompt.Text==savedDraft && s.pending.Single()==file && s.Current.Turns.SequenceEqual(savedHistory) &&
                s.Pane.Items[s.Pane.Index]==activeTab && s.library.AllowAutomationRequests && s.library.AllowResearchRequests,
                "Queued model preserves permissions, project, history, draft, attachment, tabs and browser settings");
            Click(s.Access);Choose("Approve for me");
            Click(s.ModelButton);Choose("Model A");
            Assert(s.selected=="Model A" && s.accessMode==1 && s.Current==active && s.Prompt.Text==savedDraft,
                "Immediate model switch retains approval mode");
            s.useBasalt=false;s.testModelLoad=null;s.selected=null;s.models=[];
            s.pending.Clear();s.RefreshFiles();
            Click(s.Access);Choose("Permission settings…");Assert(s.PageTitle.Text==AgentSettings,"Project permissions open Agent tools");
            Assert(!Nodes<TextBlock>(s.PageBody).Any(t=>t.Text=="Remember my choice"),"Full access hides approval memory");
            Setting("Ask for approval");
            Assert(s.accessMode==0,"Return to Ask before checking approval history");
            Click(s.ReturnButton);
            Click(Find(s.Root,"Settings (Ctrl+,)"));
            foreach(var (_,_,title,_) in Pages)
            {
                Click(Find(s.Sections,title));
                Assert(s.PageTitle.Text==title,"Settings navigation · "+title);
            }
            void Section(string title)=>Click(Find(s.Sections,title));
            {
                var groups=s.Sections.Children.OfType<TextBlock>().Select(t=>t.Text);
                Assert(groups.SequenceEqual(new[]{"App","Conversations","Local AI","Workspace & data","Support & updates"}),"Settings navigation groups");
                foreach(var (query,title,control) in new (string,string,string)[]{
                    ("taskbar","General","Minimise to tray"),("file permissions",ChatSettings,"File attachments"),("browser",WebSettings,"Web research"),
                    ("approval",AgentSettings,"Remember my choice"),("timeout",AgentSettings,"Task timeout"),
                    ("updates","Updates","GitHub releases"),("hardware","System status","Hardware sensors"),
                    ("zoom","Accessibility","Zoom"),("backup","Device storage","Back up workspace"),
                    ("steer",ChatSettings,"Follow-up behavior"),("sync",MigrationPage,"Automatic history sync")
                }){
                    s.SettingsQuery.Text=query;
                    Section(title);
                    Assert(s.PageTitle.Text==title && Nodes<TextBlock>(s.PageBody).Any(t=>t.Text==control),"Find setting · "+control);
                }
                Setting(PolicyPage);
                Assert(MigrationPolicy.Defaults.Keys.All(key=>Nodes<TextBlock>(s.PageBody).Count(t=>t.Text==key)==1),
                    "Every migration permission appears once");
                Section(WebSettings);
                if(Environment.GetEnvironmentVariable("LOCDEX_PROFILE_PREVIEW")=="1"){
                    var stage=s.Preferences;
                    var shot=new RenderTargetBitmap((int)Math.Ceiling(stage.ActualWidth),(int)Math.Ceiling(stage.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    shot.Render(stage);
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));
                    using var image=File.Create(Path.Combine(AppContext.BaseDirectory,"settings-web.png"));png.Save(image);
                }
            }
            {
                var modelServer=new EspServer();
                using var modelClient=new System.Net.Http.HttpClient(modelServer){BaseAddress=new("http://127.0.0.1:8080/")};
                var catalogCheck=Basalt.CheckCatalog(modelClient);
                UntilReady(()=>catalogCheck.IsCompleted);
                catalogCheck.GetAwaiter().GetResult();
                Assert(modelServer.loads==1 && modelServer.model=="Available","Only a currently listed backend model reaches the load endpoint");
                var priorEngines=s.library.Engines;
                var inputs=(env.files,env.folders,env.yes,env.explorerFolder);
                s.library.Engines=new();
                env.yes=false;env.files=[];
                Section("Models");Setting(LocationsPage);
                string Folder(string leaf)=>Directory.CreateDirectory(Path.Combine(dir.FullName,leaf)).FullName;
                void Pick(string label,string folder){
                    env.folders=[folder];
                    Click(Find(s.PageBody,label));
                }
                var basaltRoot=Folder("Portable Basalt");
                var strataRoot=Folder("Portable Strata");
                File.WriteAllText(Path.Combine(basaltRoot,"basalt.exe"),"fixture");
                File.WriteAllText(Path.Combine(strataRoot,"Strata.exe"),"fixture");
                Pick("Choose… · Basalt installation",strataRoot);
                Assert(s.Profile.InstallFolder=="","Reject wrong installation");
                Pick("Choose… · Basalt installation",basaltRoot);
                Pick("Choose… · Strata installation",strataRoot);
                for(int i=1;i<=4;i++)Pick($"Choose… · Basalt model folder {i}",Folder("Models "+i));
                Pick("Choose… · Strata model folder 1",other);
                Pick("Change… · Basalt model folder 2",Folder("Models 1"));
                var persistedLocations=System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!.Engines;
                Assert(persistedLocations.Basalt.InstallFolder==basaltRoot && persistedLocations.Strata.InstallFolder==strataRoot &&
                    persistedLocations.Basalt.ModelFolders.Count==4 && persistedLocations.Basalt.ModelFolders[1]==Folder("Models 2") &&
                    persistedLocations.Strata.ModelFolders.SequenceEqual(new[]{other}) && !Nodes<Button>(s.PageBody).Any(b=>Equals(b.ToolTip,"Choose… · Basalt model folder 5")),
                    "Backend folders persist independently, reject duplicates and cap at four");
                Pick("Change… · Basalt model folder 2",Folder("Replacement"));
                Click(Find(s.PageBody,"Open · Basalt model folder 2"));
                Assert(env.explorerFolder==Folder("Replacement"),"Changed folder opens in Explorer");
                Click(s.ReturnButton);
                Click(s.ModelButton);Choose("Browse · "+Folder("Models 1"));
                Assert(env.pickedDirectory==Folder("Models 1"),"Model shortcut opens the selected folder");
                Click(s.ModelButton);Choose("Manage model folders…");
                var rawPack=Path.Combine(Folder("Models 1"),"unconfigured.basalt");
                File.WriteAllText(rawPack,"{}");
                env.files=[rawPack];env.notice="";
                Click(Find(s.PageBody,"Choose profile… · Basalt model folder 1"));
                Assert(env.notice=="Engine setup" && s.Profile.Config=="","Profile picker rejects raw model files even with a typed path");
                env.files=[];
                foreach(var backendName in new[]{"Basalt","Strata"}){
                    var legacyProfile=new EngineProfile{Program=s.ProgramFor(backendName)!,Config=rawPack};
                    try{EngineCommand(backendName,legacyProfile);throw new Exception("Legacy raw path accepted");}
                    catch(InvalidDataException e) when(e.Message==ProfileRequired){}
                    legacyProfile.Config=Path.ChangeExtension(rawPack,"json");
                    var engineArgs=EngineCommand(backendName,legacyProfile).ArgumentList;
                    Assert(engineArgs.Contains("--config") && engineArgs.Contains(legacyProfile.Config) && !engineArgs.Contains("--model"),
                        backendName+" startup requires profiles and rejects legacy raw paths");
                }
                Click(Find(s.PageBody,"Remove · Basalt model folder 1"));
                Click(Find(s.PageBody,"Use automatic detection · Strata installation"));
                Assert(Directory.Exists(Path.Combine(dir.FullName,"Models 1")) && s.Profile.ModelFolders.Count==3 &&
                    s.library.Engines.Strata.InstallFolder=="" && s.Profile.InstallFolder==basaltRoot,"Removing shortcuts preserves files and other settings");
                s.Profile.Program=Path.Combine(basaltRoot,"basalt.exe");
                s.Profile.Auto=true;s.Profile.Fingerprint="prior";s.Profile.Config=file;
                var alternateRoot=Folder("Different Basalt");
                File.WriteAllText(Path.Combine(alternateRoot,"basalt.exe"),"fixture");
                Pick("Change… · Basalt installation",alternateRoot);
                Assert(s.Profile.Auto && s.Profile.InstallFolder==basaltRoot,"Cancelling installation change keeps launcher approval");
                env.yes=true;
                Pick("Change… · Basalt installation",alternateRoot);
                Assert(!s.Profile.Auto && s.Profile.Program=="" && s.Profile.Config=="" && s.Profile.Fingerprint=="" &&
                    s.ProgramFor("Basalt")==Path.Combine(alternateRoot,"basalt.exe") && s.Profile.ModelFolders.Count==3,
                    "Changing installation resets launcher approval and retains model folders");
                (env.files,env.folders,env.yes,env.explorerFolder)=inputs;
                s.library.Engines=priorEngines;s.Save();
            }
            s.SettingsQuery.Text="ESP";
            Section("Models");UntilReady(()=>s.settingsEsp!.IsEnabled);
            Assert(s.espState?.Enabled==true,"Settings reads server ESP");
            Assert(EspColour(s.settingsEsp!,true),"Settings ESP on is green");
            Setting("ESP");UntilReady(()=>!s.espSaving);
            Assert(espServer.enabled==false && espServer.writes==2 && s.espState?.Enabled==false,"Settings disables ESP");
            Assert(EspColour(s.settingsEsp!,false),"Settings ESP off is white");
            espServer.fail=true;
            Setting("ESP");UntilReady(()=>!s.espSaving);
            Assert(env.notice=="ESP" && s.espState?.Enabled==false && s.settingsEsp!.IsEnabled,"Failed ESP save restores server state");
            espServer.fail=false;
            espServer.model="Other";
            Setting("ESP");UntilReady(()=>!s.espSaving);
            Assert(espServer.writes==3 && s.espState?.Model=="Other","Stale model click blocked");
            espServer.enabled=null;
            Setting("ESP");UntilReady(()=>!s.espSaving);
            Assert(espServer.writes==3 && !s.settingsEsp!.IsEnabled,"Unsupported ESP disabled");
            Assert(s.espDescription!.Text.Contains("Other") && s.espDescription.Text.Contains("does not offer"),"ESP explains why the loaded model is unavailable");
            void RefreshEspFixture(){
                var readEsp=Basalt.Esp(default,client:espClient);
                Pump(readEsp);s.SetEsp(readEsp.Result);
            }
            espServer.loaded=false;espServer.enabled=false;
            RefreshEspFixture();Assert(!s.settingsEsp!.IsEnabled,"Unloaded ESP disabled");
            espServer.loaded=true;espServer.loading=true;
            RefreshEspFixture();Assert(!s.settingsEsp.IsEnabled,"Loading ESP disabled");
            espServer.loading=false;espServer.changesRefusals=true;
            RefreshEspFixture();
            Assert(EspColour(s.settingsEsp,false) && s.espDescription.Text.Contains("safety refusals") &&
                s.espDescription.Text.Contains("all apps"),"Shared ESP warning and initial off state");
            bool previousYes=env.yes;
            env.yes=false;
            Setting("ESP");
            Assert(espServer.writes==3 && espServer.enabled==false,"Declining the ESP warning makes no server change");
            Assert(env.lastConfirmation.Contains("next reply") && env.lastConfirmation.Contains("Chat or Code"),
                "Live ESP confirmation explains when the change takes effect");
            env.yes=true;
            Setting("ESP");UntilReady(()=>!s.espSaving);
            Assert(espServer.enabled==true && espServer.writes==4 && s.espState!.ChangesRefusals,"Confirmation enables shared ESP on the backend");
            Assert(EspColour(s.monitorEsp!,true) && EspColour(s.settingsEsp,true),"Shared ESP updates both controls");
            env.yes=false;
            Setting("ESP");UntilReady(()=>!s.espSaving);
            Assert(espServer.enabled==false && espServer.writes==5 && EspColour(s.settingsEsp,false),"Turning off shared ESP always works without confirmation");
            env.yes=previousYes;
            espServer.changesRefusals=false;
            espServer.model="Qwen4-35B-A3B-NVFP4";espServer.enabled=null;espServer.vector="0";
            RefreshEspFixture();
            Assert(s.espState?.Vector=="0" && !s.settingsEsp.IsEnabled && s.espDescription.Text.Contains("external"),
                "External Qwen4 engine is never taken over");
            var oldConfig=s.Profile.Config;
            s.Profile.Config=Path.Combine(dir.FullName,"example.json");
            s.SetEsp(s.espState);
            foreach(var button in new[]{s.monitorEsp!,s.settingsEsp}){
                var help=System.Windows.Automation.AutomationProperties.GetHelpText(button);
                Assert(System.Windows.Controls.ToolTipService.GetShowOnDisabled(button) &&
                    button.ToolTip is TextBlock tip && tip.Text==help && help.Contains("Click Stop AI to stop the external Basalt server") &&
                    help.Contains("Start AI in LocDex") && help.Contains("Reselect "+espServer.model) &&
                    help.Contains("Other apps using it will disconnect"),"Disabled ESP tooltip explains external restart");
            }
            Assert(s.monitorEspHint!.Text.Contains("Start AI in LocDex") && s.espDescription.Text.Contains(s.monitorEspHint.Text),
                "ESP restart steps visible in the monitor and Models");
            var tipBefore=s.settingsEsp.ToolTip;
            s.SetEsp(s.espState);
            Assert(ReferenceEquals(tipBefore,s.settingsEsp.ToolTip),"ESP tooltip stays open across monitor refreshes");
            s.Profile.Config="";
            s.SetEsp(s.espState);
            Assert(s.monitorEspHint.Text.Contains("Settings → Models") && s.monitorEspHint.Text.Contains("configure"),
                "Missing launcher profile gets ESP setup guidance");
            s.Profile.Config=oldConfig;
            espServer.metricsModel="Different";
            RefreshEspFixture();Assert(s.espState?.Vector==null,"Stale ESP metrics rejected");
            espServer.metricsModel=null;espServer.vector="project:8-33";
            RefreshEspFixture();Assert(s.espState?.Vector=="project:8-33" && !s.settingsEsp.IsEnabled,"Existing external vector stays untouched");
            espServer.model="Other";
            espServer.enabled=true;espServer.service="other";
            var wrongService=Basalt.Esp(default,new("Other",true),espClient);
            Pump(wrongService);
            Assert(wrongService.Result==null && espServer.writes==5,"No ESP writes to unknown services");
            espServer.service="offline";
            var offlineEsp=Basalt.Esp(default,new("Other",true),espClient);
            Pump(offlineEsp);
            Assert(offlineEsp.Result==null && espServer.writes==5,"Offline ESP unavailable without write");
            espServer.service="basalt";
            Section("General");
            Assert(s.espPolling==null,"ESP polling stops outside Models");
            s.SettingsQuery.Text="Kokoro";
            Assert(s.Sections.Children.Count==1,"Find Voice by engine");
            Section("Voice");
            var originalVoice=s.library.SpeechVoice;
            var previewTokens=new List<CancellationToken>();
            var recordings=new HashSet<string>();
            s.speech.TestPlay=(clip,token)=>{
                previewTokens.Add(token);
                recordings.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(clip.AsSpan()))));
                return Task.Delay(Timeout.Infinite,token);
            };
            Setting("Conversation voice");
            foreach(var label in Kokoro.Voices.Values){
                int count=previewTokens.Count;
                Choose("Preview "+label);
                UntilReady(()=>previewTokens.Count>count);
                Assert(previewTokens.Take(count).All(t=>t.IsCancellationRequested) && !previewTokens.Last().IsCancellationRequested &&
                    s.library.SpeechVoice==originalVoice,"Independent preview "+label);
            }
            Assert(recordings.Count==8,"Eight distinct clips");
            Choose("Stop Fenrir · American");
            Assert(previewTokens.Last().IsCancellationRequested,"Stop sample");
            Choose("Preview Emma · British");UntilReady(()=>previewTokens.Count==9);
            s.Dismiss();UntilReady(()=>previewTokens.Last().IsCancellationRequested);
            Setting("Conversation voice");Choose("Preview George · British");UntilReady(()=>previewTokens.Count==10);
            Choose("George · British");
            Assert(previewTokens.Last().IsCancellationRequested && System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!.SpeechVoice=="bm_george","Select and persist voice");
            Setting("Conversation voice");Choose("Emma · British");
            s.speech.TestPlay=null;
            if(WhisperInput.Supported){
                Assert(s.library.NoiseSuppression=="Standard","Default microphone suppression");
                foreach(string mode in new[]{"Enhanced","Off","Standard"}){
                    Setting("Noise suppression");Choose(mode);
                    Assert(System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!.NoiseSuppression==mode,"Persist noise mode "+mode);
                }
            }
            Section("About LocDex");
            Dialog(()=>Setting("Build details"),"Build details",w=>{
                var notes=string.Join(" ",Nodes<TextBlock>(w).Select(t=>t.Text));
                Assert(new[]{"Steer","Queue","Kokoro","Basalt","Strata","Git Credential Manager","Backups","What has been tested"}.All(notes.Contains) && !notes.Contains("0.24."),"Bundled build details");
                Click(Find(w,"Close"));
            });
            Section("Appearance");Setting("Show tabs");Assert(s.Pane.Visible,"Settings toggle tabs");Setting("Show tabs");
            Section(ChatSettings);
            Setting("Follow-up behavior");Choose("Queue");Assert(s.AlternateAction=="Steer","Follow-up queue default");
            Setting("Follow-up behavior");Choose("Steer");Assert(s.library.FollowUpAction=="Steer","Follow-up steer default");
            Setting("Follow-up behavior");Choose("Ask every time");Assert(s.library.FollowUpAction=="Ask every time","Restore follow-up chooser");
            Setting("Send with");Choose("Ctrl+Enter always");Assert(s.library.CtrlEnter,"Send with Ctrl+Enter");Setting("Send with");Choose("Ctrl+Enter for multiline prompts");Assert(s.NeedsControl("a\nb") && !s.NeedsControl("a"),"Multiline shortcut");Setting("Send with");Choose("Enter");
            Section("Appearance");Setting("Show menu bar"); Assert(s.MenuBar.Visibility==Visibility.Collapsed && s.Hamburger.Visibility==Visibility.Visible,"Hide menu bar reveals hamburger");Setting("Show menu bar");
            Assert(s.MenuBar.Visibility==Visibility.Visible && s.Hamburger.Visibility==Visibility.Collapsed,"Show menu bar collapses hamburger");
            Setting("Usage indicators");Assert(s.Meters.Visibility==Visibility.Collapsed,"Hide indicators");Setting("Usage indicators");
            Section("Accessibility");Setting("High contrast");Assert(s.library.Contrast,"Contrast");
            Section("Appearance");Setting("Compact chat list");Assert(s.library.Compact,"Compact");
            Section("Accessibility");Click(Find(s.PageBody,"Smaller text"));Assert(s.library.Zoom==90,"Zoom down");
            Click(Find(s.PageBody,"Larger text"));Click(Find(s.PageBody,"Larger text"));Assert(s.library.Zoom==110,"Zoom up");
            Click(Find(s.PageBody,"Reset zoom"));Assert(s.library.Zoom==100,"Zoom reset");
            Section("Notifications");Setting("Message saved");Assert(s.library.SaveSound,"Notification switch");Setting("Message saved");
            Section("General");Setting("Startup mode");Assert(new Shell(data).Current.General,"Restart mode");Setting("Startup mode");
            Section("Projects");Setting("Flow project");Assert(s.library.Pins.Contains(key),"Settings pin");Setting("Flow project");
            Dialog(()=>Setting("New project"),"Create project",w=>Click(Find(w,"Cancel")));
            Assert(s.Current==original,"Cancel preserves current chat");
            Click(Find(s.Root,"Settings (Ctrl+,)"));Section("Git");
            Dialog(()=>Setting("Project repository"),"Git · "+s.NameOf(s.Current.Folder),w=>{
                Click(Find(w,"Remotes"));Find(w,"Push");Find(w,"Pull");Find(w,"Fetch");
                Click(Find(w,"GitHub"));Find(w,"Sign in via browser");Find(w,"New issue");Find(w,"Create PR");
                Click(Find(w,"Changes"));Find(w,"Stage");Find(w,"Unstage");w.Close();
            });
            Setting("Show branch");Assert(s.library.ShowBranch,"Git switch");
            Section("Projects");Dialog(()=>Setting("Current project"),"Edit project",w=>Click(Find(w,"Close")));
            Click(s.FolderButton);Click(Find(s.Results,"Flow project"));
            Assert(s.Current==original,"Footer picker retains chat");
            Click(Find(s.Root,"Settings (Ctrl+,)"));Section(AgentSettings);
            foreach(var mode in Modes){Setting(mode);Assert(s.AccessText.Text.StartsWith(mode),"Settings · "+mode);}
            env.yes=false;
            Section("Usage");Setting("Device storage");Assert(s.PageTitle.Text=="Device storage","Storage link");
            Section("Accessibility");Setting("Keyboard shortcuts");Assert(s.PageTitle.Text=="Keyboard shortcuts","Shortcuts link");
            Section("Help");Setting("About LocDex");Click(s.ReturnButton);
            foreach(string name in new[]{"Documentation","What’s new","Troubleshooting","System status","Keyboard shortcuts","About LocDex"})
            {
                Menu("Help",name);Assert(s.PageTitle.Text==(name=="Documentation"?"Help":name),"Help · "+name);Click(s.ReturnButton);
            }
            foreach(string name in new[]{"Settings…","Personalization","Usage","Archived chats","Keyboard shortcuts","Help","About LocDex"})
            {
                Click(Find(s.Sidebar,"LocDex"));
                if(name=="Settings…")
                {
                    var menu=(FrameworkElement)s.flyout!.Child;
                    menu.UpdateLayout();
                    var rows=Nodes<Button>(menu).Where(b=>b.Content is DockPanel).ToArray();
                    var cells=rows.Select(b=>((DockPanel)b.Content).Children.OfType<TextBlock>().ToArray()).ToArray();
                    var titles=cells.Select(row=>row.Last().TranslatePoint(new Point(),menu).X).ToArray();
                    var hints=cells.Where(row=>row.Length==3).Select(row=>row[0]).ToArray();
                    var right=hints.Select(t=>t.TranslatePoint(new Point(t.ActualWidth,0),menu).X).ToArray();
                    Assert(rows.Length==7 && cells.All(row=>row[^2].FontFamily.Source=="Segoe Fluent Icons") &&
                        titles.Max()-titles.Min()<1 && rows.All(b=>b.ActualHeight==rows[0].ActualHeight),"Profile icons and labels align");
                    Assert(hints.Select(t=>t.Text).SequenceEqual(new[]{"Ctrl+,","Ctrl+/","F1"}) &&
                        right.Max()-right.Min()<1,"Profile shortcut column");
                    Assert(s.flyout.Placement==System.Windows.Controls.Primitives.PlacementMode.Top &&
                        Math.Abs(menu.ActualWidth-s.ProfileButton.ActualWidth)<1,"Profile menu fits the sidebar above its button");
                    if(Environment.GetEnvironmentVariable("LOCDEX_PROFILE_PREVIEW")=="1"){
                        var shot=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth*2),(int)Math.Ceiling(menu.ActualHeight*2),192,192,System.Windows.Media.PixelFormats.Pbgra32);
                        shot.Render(menu);
                        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));
                        using var image=File.Create(Path.Combine(AppContext.BaseDirectory,"profile-menu.png"));png.Save(image);
                    }
                }
                Choose(name);
                Assert(s.PageTitle.Text==(name=="Settings…"?"General":name),"Profile · "+name);Click(s.ReturnButton);
            }
            Menu("View","Zoom in");Assert(s.library.Zoom==110,"Menu zoom");Menu("View","Zoom out");
            Menu("View","Actual size");Menu("View","Appearance…");Assert(s.PageTitle.Text=="Appearance","Appearance link");Click(s.ReturnButton);
            Menu("View","Usage indicators");Assert(!s.library.Indicators,"Menu usage");Menu("View","Usage indicators");
            Menu("View","Toggle pinned summary");Assert(s.SummaryPane.IsVisible && s.library.SummaryPinned,"Pin from menu");
            Menu("File","Summary");Assert(!s.SummaryPane.IsVisible,"Close Summary from menu");
            Menu("View","Show tabs");Click(s.FullView);Menu("View","Focus composer");
            Assert(s.Workspace.IsVisible && !s.ContentPane.IsVisible,"Focus exits full view");
            s.Prompt.Text="Selection";
            s.editor=s.Prompt;
            Menu("Edit","Select all");Menu("Edit","Copy");Assert(env.clipboard=="Selection","Copy selected");
            Menu("Edit","Cut");Assert(s.Prompt.Text.Length==0,"Cut");
            Menu("Edit","Undo");Assert(s.Prompt.Text=="Selection","Undo");
            Menu("Edit","Redo");Assert(s.Prompt.Text.Length==0,"Redo");
            Menu("Edit","Paste");Assert(s.Prompt.Text=="Selection","Paste");
            Menu("Edit","Search chats");Assert(s.SearchBar.IsVisible,"Search command");Click(Find(s.SearchBar,"Close search"));
            env.files=[];Click(s.AddButton);Choose("Add photos…");Assert(s.pending.Count==0,"Cancel photo");
            Click(s.AddButton);Choose("Browser permissions…");Assert(s.PageTitle.Text==WebSettings,"Browser from plus");Click(s.ReturnButton);
            Click(s.AddButton);Choose("Choose project…");Click(Find(s.Results,"Flow project"));
            Dialog(()=>{Click(s.AddButton);Choose("New project…");},"Create project",w=>Click(Find(w,"Cancel")));
            Dialog(()=>Menu("File","New project…"),"Create project",w=>Click(Find(w,"Cancel")));
            Menu("File","Open folder…");Assert(s.Current.Folder==dir.FullName,"Open folder");
            Menu("File","New standalone chat");Assert(s.Current.General,"Standalone chat");
            env.files=[file];Click(s.AddButton);Choose("Add photos & files…");
            Assert(s.pending.Single()==file,"Chat attach");
            Click(Find(s.Attachments,"example.txt"));Assert(env.notice=="Attached file","Attachment details");
            Click(Find(s.Attachments,"Remove attachment"));
            Menu("File","New chat");s.Prompt.Text="Pinned";SendMessage();
            Dialog(()=>Menu("File","Share…"),"Share chat",w=>Click(Find(w,"Done")));
            Dialog(()=>{ChatContext(s.Current);SelectAction("Share");},"Share chat",w=>Click(Find(w,"Close")));
            Menu("File","Archive chat");Assert(s.Current.Turns.Count==0,"Archive via File");
            Click(s.ModePicker);Choose("LocDex Code");
            Click(s.AddButton);Choose("Paste picture");Assert(env.notice=="Paste picture","Empty clipboard");
            string missing=Path.Combine(other,"removed.txt");File.WriteAllText(missing,"expired");
            env.files=[missing];Click(s.AddButton);Choose("Attach files…");File.Delete(missing);
            Click(s.Send);
            var limit=DateTime.UtcNow.AddSeconds(5);
            while(s.copying && DateTime.UtcNow<limit) s.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
            Assert(!s.copying && env.notice=="Could not save attachments" && s.pending.Single()==missing && s.Send.IsEnabled,"Failed attachment keeps draft and re-enables send");
            Click(Find(s.Attachments,"Remove attachment"));
            ProjectContext();
            Dialog(()=>SelectAction("Move to section","New section…"),"New section",w=>{
                Nodes<TextBox>(w).Single().Text="Work";Click(Find(w,"Create"));
            });
            Assert(s.library.ProjectSections.GetValueOrDefault(key)=="Work","Project section saved");
            s.Open(original);
            ChatContext(original);SelectAction("Move to section","Work");
            Assert(original.Section=="Work","Chat section membership");
            ChatContext(original);
            Dialog(()=>SelectAction("Branch chat","From a message…"),"Branch through message",w=>{
                Nodes<ListBox>(w).Single().SelectedIndex=0;Click(Find(w,"Create branch"));
            });
            var fork=s.Current;
            Assert(fork!=original && fork.Turns.Count==1 && fork.Turns[0]==original.Turns[0] && original.Turns.Count>1,"Independent branch through selected message");
            var destination=s.OrderedProjects.First(k=>k!=key);
            ChatContext(fork);SelectAction("Move to project",s.NameOf(destination));
            Assert(fork.Folder==destination && original.Folder==key,"Move only selected chat");
            ProjectContext();SelectAction("Archive chats");Assert(!original.Archived,"Cancel project archive");
            env.yes=true;
            ProjectContext();SelectAction("Archive chats");Assert(original.Archived && !fork.Archived && !s.library.Hidden.Contains(key),"Archive only this project’s chats");
            env.yes=false;
            ProjectContext();SelectAction("Remove project");Assert(!s.library.Hidden.Contains(key),"Cancel remove");
            env.yes=true;
            ProjectContext();SelectAction("Remove project");Assert(s.library.Hidden.Contains(key),"Confirm remove");
            Menu("File","Settings…");Section("Projects");Setting("Flow project");Assert(!s.library.Hidden.Contains(key),"Restore project");Click(s.ReturnButton);
            Click(s.Max);Assert(s.WindowState==WindowState.Maximized,"Title maximise");Click(s.Max);
            Menu("View","Toggle full screen");Menu("View","Toggle full screen");Assert(s.WindowState==WindowState.Normal,"Window restore");
            s.Width=650;s.UpdateLayout();
            Assert(s.MenuBar.Visibility==Visibility.Collapsed && s.Hamburger.Visibility==Visibility.Visible,"Narrow width hides menu bar and shows hamburger");
            Click(s.SummaryButton);
            if(!s.library.SummaryPinned) Click(s.PinSummary);
            Assert(!s.Workspace.IsVisible,"Narrow pinned panel");
            Click(s.Hamburger);Choose("File");Choose("New chat");Assert(s.Workspace.IsVisible,"Compact menu reveals narrow composer");
            Click(s.TabSwitch); Assert(s.ContentPane.IsVisible && !s.Workspace.IsVisible,"Narrow content view");
            Click(s.FullView); Assert(!s.ContentPane.IsVisible && s.Workspace.IsVisible,"Return to narrow chat");
            s.Width=1220;s.UpdateLayout();
            Menu("File","New temporary chat");s.Prompt.Text="Should stay in memory";SendMessage();Assert(s.Current.Temporary && !File.ReadAllText(data).Contains("Should stay in memory"),"Temporary chat stays off disk");
            if(!s.Sidebar.IsVisible)Click(Find(s.Root,"Toggle sidebar (Ctrl+B)"));
            Click(s.ModePicker);Choose("ChatGPT history");
            Click(Find(s.History,"Sample export"));Click(s.ContinueHistory);
            Assert(s.RangeAll.IsChecked==true && s.RangeApply.IsEnabled,"Short chat defaults to all");
            Click(s.RangeApply);
            Assert(s.Current.General && s.Current.Turns.Count==2 && s.Current.Turns.Last().Model=="ChatGPT" && !s.ArchiveView.IsVisible && store.Index().Chats.Count==2,"Continue as independent LocDex chat");
            var doomed=s.Current;
            string copyId=Guid.NewGuid().ToString("N");
            string copiedFile=Path.Combine(Directory.CreateDirectory(Path.Combine(s.FileRoot,copyId)).FullName,"keep-original.txt");
            string sourceFile=Path.Combine(dir.FullName,"keep-original.txt");
            File.WriteAllText(sourceFile,"fixture");
            File.Copy(sourceFile,copiedFile);
            doomed.Turns.Add(new Turn("unique-delete-fixture",[Path.GetFileName(copiedFile)],copyId));
            s.Save();
            s.Prompt.Text="Discard only after confirming";
            var row=Nodes<DockPanel>(s.History).First(p=>Nodes<Button>(p).Any(b=>Label(b)==doomed.Title));
            RightClick(row);
            Dialog(()=>SelectAction("Permanently delete"),"Delete chat?",w=>{
                Assert(Nodes<TextBlock>(w).Any(t=>t.Text==doomed.Title) &&
                    Nodes<TextBlock>(w).Any(t=>t.Text.Contains("permanently") && t.Text.Contains("cannot recover")),"Permanent deletion warning identifies chat");
                Click(Find(w,"Cancel"));
            });
            Assert(s.Current==doomed && File.Exists(copiedFile) && s.Prompt.Text.Contains("Discard") &&
                File.ReadAllText(data).Contains("unique-delete-fixture"),"Cancel preserves chat, draft and attachment");
            Click(Find(s.MenuBar,"View"));Choose("Open command menu");s.Query.Text="Delete chat";
            Dialog(()=>Click(Find(s.Results,"Delete chat")),"Delete chat?",w=>Click(Find(w,"Delete chat")));
            Assert(!s.library.Chats.Contains(doomed) && !s.trail.Contains(doomed) && !s.drafts.ContainsKey(doomed) &&
                !s.panes.ContainsKey(doomed) && s.Current.Turns.Count==0 && s.Prompt.Text=="" &&
                !File.ReadAllText(data).Contains("unique-delete-fixture"),"Permanent deletion removes saved chat and navigation state");
            Assert(!File.Exists(copiedFile) && File.Exists(sourceFile) && store.Index().Chats.Count==2,
                "Delete clears private attachment and preserves original and imported archive");
            var archived=new Chat("",[new Turn("archived-delete-fixture",[])]){General=true,Archived=true};
            s.library.Chats.Insert(0,archived);s.Save();
            Menu("File","Settings…");Click(Find(s.Sections,"Archived chats"));
            Dialog(()=>Click(Find(s.PageBody,"Delete chat")),"Delete chat?",w=>Click(Find(w,"Delete chat")));
            Assert(!s.library.Chats.Contains(archived) && !File.ReadAllText(data).Contains("archived-delete-fixture"),"Delete archived chat");
            Click(s.ReturnButton);
            s.WindowState=WindowState.Normal;s.UpdateLayout();
            var windowChat=new Chat("",[new Turn("Window task",[])]){General=true};
            s.library.Chats.Add(windowChat);
            s.Prompt.Text="Keep main draft";
            var mainChat=s.Current;
            s.OpenChatWindow(windowChat);
            var pop=s.chatWindows[windowChat];
            var editor=Nodes<TextBox>(pop).Single(t=>!t.IsReadOnly);
            editor.Text="Window message";
            env.files=[file];s.library.AllowFiles=true;
            Click(Find(pop,"Attach files…"));Click(Find(pop,"Send"));
            var waitUntil=DateTime.UtcNow.AddSeconds(5);
            while(s.windowSends.Contains(windowChat) && DateTime.UtcNow<waitUntil)
                s.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
            Assert(s.Current==mainChat && s.Prompt.Text=="Keep main draft" && windowChat.Turns.Last().Text=="Window message" &&
                windowChat.Turns.Last().Files.Single()==Path.GetFileName(file),"Detached composer and attachment isolation");
            editor.Text="Popout draft";pop.Close();s.OpenChatWindow(windowChat);
            Assert(Nodes<TextBox>(s.chatWindows[windowChat]).Single(t=>!t.IsReadOnly).Text=="Popout draft","Independent window draft retained");
            s.chatWindows[windowChat].Close();
            void Pump(Task task)
            {
                var limit=DateTime.UtcNow.AddSeconds(8);
                while(!task.IsCompleted && DateTime.UtcNow<limit)
                    s.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                if(!task.IsCompleted)throw new Exception("Task test timed out");
                task.GetAwaiter().GetResult();
            }
            {
                Menu("File","Settings…");Section(MigrationPage);
                Setting("Automatic history sync");Choose("Every 15 min");
                Assert(System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!.HistorySync.Minutes==15,"Persist sync interval");
                Setting("Automatic history sync");Choose("Every 5 min");
                Setting(PolicyPage);
                Assert(s.PageTitle.Text==PolicyPage && Nodes<TextBlock>(s.PageBody).Any(t=>t.Text==MigrationPolicy.Write),"Open migration policy list");
                Setting("Migration mode");Choose(MigrationPolicy.Live);
                Setting("Apply to");Choose("ChatGPT · Chats");
                Setting("Use global defaults");
                Setting(MigrationPolicy.Code);Choose("Off");
                Assert(s.Policy("ChatGPT/chatgpt").Get(MigrationPolicy.Code)=="Off" &&
                    s.library.MigrationDefaults.Get(MigrationPolicy.Code)=="Ask","UI override leaves global policy intact");
                Setting("Use global defaults");Setting("Apply to");Choose("Global defaults");
                Setting("Migration mode");Choose(MigrationPolicy.Hybrid);
                Assert(s.Policy("ChatGPT/chatgpt").Mode==MigrationPolicy.Hybrid && s.library.MigrationOverrides.Count==0,"Reset to global migration policy");
                Click(s.ReturnButton);
                VerifyMigration(s,dir.FullName,env,Assert,Pump,(launch,title,verify)=>Dialog(launch,title,verify));
                var savedFiles=env.files;
                var savedFolders=env.folders;
                bool savedYes=env.yes;
                string home=Path.Combine(dir.FullName,"Custom Claude ü");
                var projectDir=Directory.CreateDirectory(Path.Combine(home,"projects","C--Studio")).FullName;
                var session=Path.Combine(projectDir,"session.jsonl");
                File.WriteAllLines(session,[
                    """{"type":"user","sessionId":"1","uuid":"u","cwd":"C:\\Studio","message":{"content":"Create an orchid palette"}}""",
                    """{"type":"user","uuid":"meta","isMeta":true,"message":{"content":"skip"}}""",
                    """{"type":"assistant","isSidechain":true,"message":{"content":"sidechain"}}""",
                    """{"type":"user","message":{"content":[{"type":"tool_result","content":"not a prompt"}]}}""",
                    """{"type":"assistant","uuid":"a","timestamp":"2026-07-08T10:00:00Z","message":{"content":[{"type":"thinking","thinking":"skip"},{"type":"tool_use","name":"skip"},{"type":"text","text":"Use violet."}]}}""",
                    """{"type":"custom-title","customTitle":"Orchid build"}"""
                ]);
                var nested=Directory.CreateDirectory(Path.Combine(projectDir,"subagents")).FullName;
                File.Copy(session,Path.Combine(nested,"hidden.jsonl"));
                var claudeZip=Path.Combine(dir.FullName,"Claude.zip");
                using(var zip=System.IO.Compression.ZipFile.Open(claudeZip,System.IO.Compression.ZipArchiveMode.Create)){
                    using(var projectWriter=new StreamWriter(zip.CreateEntry("export/projects.json").Open()))
                        projectWriter.Write("""[{"uuid":"p","name":"Garden"}]""");
                    using var chatsWriter=new StreamWriter(zip.CreateEntry("export/conversations.json").Open());
                    chatsWriter.Write("""[{"uuid":"1","name":"Garden notes","project_uuid":"p","chat_messages":[{"sender":"human","text":"Where is the sundial?"},{"sender":"assistant","content":[{"type":"thinking","thinking":"skip"},{"type":"text","text":"By the lime tree."}]}]}]""");
                }
                var choices=Path.Combine(dir.FullName,"import choices.txt");
                File.WriteAllLines(choices,["",home,"",claudeZip]);
                env.yes=false;
                Pump(s.ImportSetupSelections(choices));
                Assert(s.ArchiveFor("Claude").Index().Chats.Count==0 && !File.Exists(choices),"Cancel setup import leaves no archive");
                File.WriteAllLines(choices,["",home,"",claudeZip]);
                env.yes=true;
                Pump(s.ImportSetupSelections(choices));
                Assert(s.PageTitle.Text==MigrationPage && !File.Exists(choices) && s.HistoryHome("Claude Code")==home,"First launch imports selected histories");
                var codeStore=s.ArchiveFor("Claude Code");
                string later=Path.Combine(dir.FullName,"Added later ü");
                string added=Directory.CreateDirectory(Path.Combine(later,"projects","Studio")).FullName;
                string changed=Path.Combine(added,"session.jsonl");
                File.Copy(session,changed);
                File.AppendAllText(changed,"{\"type\":\"user\",\"message\":{\"content\":\"Another question\"}}\n");
                s.library.HistoryFolders["Claude Code"]=Path.Combine(dir.FullName,"missing");
                s.Page(MigrationPage);
                env.folders=[Path.Combine(later,"projects")];
                Setting("Claude Code folder");UntilReady(()=>!s.syncing);
                Assert(codeStore.Lines("1").Count==3 && s.HistoryHome("Claude Code")==later &&
                    System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!.HistoryFolders["Claude Code"]==later,
                    "Add folder imports immediately and saves the selected home");
                env.folders=[];
                Setting("Claude Code folder");
                Assert(s.HistoryHome("Claude Code")==later && !s.syncing,"Cancel folder change keeps previous home");
                var broken=Directory.CreateDirectory(Path.Combine(dir.FullName,"broken","projects","Studio")).FullName;
                File.WriteAllText(Path.Combine(broken,"broken.jsonl"),"invalid\ninvalid\n");
                env.folders=[Path.Combine(dir.FullName,"broken")];
                Setting("Claude Code folder");UntilReady(()=>!s.syncing);
                Assert(env.notice=="Claude Code import failed" && s.HistoryHome("Claude Code")==later && codeStore.Lines("1").Count==3,
                    "Unreadable history preserves working folder and archive");
                File.AppendAllText(session,"{\"type\":\"user\",\"message\":{\"content\":\"Another question\"}}\n");
                env.folders=[home];Setting("Claude Code folder");UntilReady(()=>!s.syncing);
                Assert(s.HistoryHome("Claude Code")==home,"Change folder switches source without restart");
                Click(Find(s.PageBody,"Refresh · Claude Code"));UntilReady(()=>!s.syncing);
                File.Delete(changed);
                if(Environment.GetEnvironmentVariable("LOCDEX_TEST_CODEX_HOME") is {Length:>0} codexFixture){
                    env.folders=[codexFixture];
                    Setting("Codex folder");UntilReady(()=>!s.syncing);
                    Assert(s.HistoryHome("Codex")==codexFixture && s.ArchiveFor("Codex").Index().Chats.Values.Any(c=>c.Title=="Selected"),
                        "Codex folder imports without restart");
                }
                Assert(codeStore.Index().Chats.Count==1 && codeStore.Index().Projects.Values.Single().Name=="Studio" &&
                    codeStore.Lines("1").Select(m=>m.Text).SequenceEqual(new[]{"Create an orchid palette","Use violet.","Another question"}),"Claude Code projects, text-only roles and deduplication");
                var desktopHistory=s.ArchiveFor("Claude");
                Assert(desktopHistory.Index().Projects["p"].Name=="Garden" && desktopHistory.Lines("1")[1].Text=="By the lime tree.","Claude project lookup and separate source IDs");
                env.files=[claudeZip];
                Click(Find(s.PageBody,"Import ZIP or JSON… · Claude"));UntilReady(()=>!s.syncing);
                File.Delete(claudeZip);
                Click(Find(s.PageBody,"View history · Claude Code"));
                Click(Find(s.History,"Orchid build"));
                Assert(s.ContinueCode.IsVisible && s.numbered.Length==3,"Claude Code retained after source removal");
                ExportClick("project");
                Assert(SharedHistory.Search(s.SharedFolder,"orchid",default).Contains("Use violet."),"Claude Code shared recall");
                env.folders=[other];
                Click(s.ContinueCode);Click(s.RangeApply);
                Assert(!s.Current.General && s.Current.Turns.Count==3 && s.Current.Turns[1].Model=="Claude","Continue Claude Code in a confirmed folder");
                var continuation=s.Current;
                Click(s.ModePicker);Choose("Sync Claude Code history");UntilReady(()=>!s.syncing);
                Assert(ReferenceEquals(s.Current,continuation) && s.archiveSource==null && env.notice=="History updated","Claude Code dropdown sync keeps chat");
                continuation.Turns.Add(new Turn("Local only",[]));
                s.Prompt.Text="Local draft";
                File.AppendAllText(session,"{\"type\":\"assistant\",\"message\":{\"content\":\"New answer\"}}\n");
                if(Environment.GetEnvironmentVariable("LOCDEX_TEST_CODEX_HOME") is {Length:>0} testHome){
                    Click(s.ModePicker);Choose("Sync Codex history");UntilReady(()=>!s.syncing);
                    Assert(s.archiveSource==null && env.notice=="History updated","Codex dropdown sync keeps chat");
                    var advanced=Path.Combine(testHome,"updated.fixture");
                    if(File.Exists(advanced)){
                        string copy=Directory.CreateDirectory(Path.Combine(dir.FullName,"codex-update")).FullName;
                        File.Copy(Path.Combine(testHome,"state_5.sqlite"),Path.Combine(copy,"state_5.sqlite"));
                        File.Copy(Path.Combine(testHome,"thread_history_1.sqlite"),Path.Combine(copy,"thread_history_1.sqlite"));
                        Pump(s.ImportHistory("Codex",copy));
                        File.Copy(advanced,Path.Combine(copy,"thread_history_1.sqlite"),true);
                        s.library.HistoryFolders["Codex"]=copy;
                    }
                }else s.library.HistoryFolders["Codex"]=Path.Combine(dir.FullName,"missing");
                s.StartHistorySync();
                void WaitSync(){if(s.autoSyncRun is {} t)Pump(t);s.UpdateLayout();}
                WaitSync();
                Assert(codeStore.Lines("1").Count==4 && s.SourceUpdate.IsVisible && continuation.Turns.Count==4,"Startup finds appended messages without merging");
                if(File.Exists(Path.Combine(s.HistoryHome("Codex")!,"thread_history_1.sqlite")) && s.HistoryHome("Codex")!.EndsWith("codex-update"))
                    Assert(s.ArchiveFor("Codex").Index().Chats.Values.Single().Count==2,"Codex same-second append");
                var lastSync=codeStore.Index().LastSync;
                s.QueueHistorySync("Claude Code");WaitSync();
                Assert(codeStore.Index().LastSync==lastSync,"No archive rewrite for unchanged source");
                env.yes=false;Click(s.ReviewUpdate);
                Assert(continuation.Turns.Count==4,"Declining keeps local copy");
                env.yes=true;Click(s.ReviewUpdate);
                Assert(continuation.Turns.Count==5 && continuation.Turns[^2].Text=="Local only" && continuation.Turns[^1].Text=="New answer" &&
                    s.Prompt.Text=="Local draft" && !s.SourceUpdate.IsVisible,"Confirmed append preserves local work and draft");
                s.Prompt.Clear();
                s.library.MigrationOverrides[continuation.MigrationScope!]=new(){Rules={[MigrationPolicy.Chats]=MigrationPolicy.Ask}};
                File.AppendAllText(session,"{\"type\":\"user\",\"message\":{\"content\":\"Next day\"}}\n");
                s.QueueHistorySync("Claude Code");WaitSync();
                Assert(codeStore.Lines("1").Count==4,"Automatic refresh skips Ask projects");
                s.library.MigrationOverrides.Remove(continuation.MigrationScope!);
                Click(s.ModePicker);Choose("Claude Code history");WaitSync();
                Click(Find(s.History,"Orchid build"));WaitSync();
                Assert(s.numbered.Length==5,"History opening catches up");
                Click(s.ModePicker);Choose("Sync Claude Code history");UntilReady(()=>!s.syncing);
                Assert(s.reading?.Id=="1" && s.numbered.Length==5 && s.ArchiveStatus.Text.Contains("no changes"),"Manual sync keeps active thread");
                File.AppendAllText(session,"{\"type\":\"assistant\",\"message\":{\"content\":\"More\"}}\n");
                Click(s.ModePicker);Choose("Sync Claude Code history");UntilReady(()=>!s.syncing);
                Assert(s.reading?.Id=="1" && s.numbered.Length==6,"Manual sync refreshes active thread");
                File.Delete(session);s.QueueHistorySync("Claude Code");WaitSync();
                Assert(codeStore.Lines("1").Count==6,"Source deletion preserves retained history");
                s.StopHistorySync();
                Click(s.ModePicker);Choose("Claude history");
                Click(Find(s.History,"Garden notes"));
                Assert(!s.ContinueCode.IsVisible && s.numbered.Length==2,"Claude chat-only continuation");
                ExportClick("chat");
                Assert(SharedHistory.Search(s.SharedFolder,"sundial",default).Contains("lime tree"),"Claude shared recall");
                Click(s.ContinueHistory);Click(s.RangeApply);
                Assert(s.Current.General && s.Current.Turns.Last().Text=="By the lime tree.","Retained Claude chat continues locally");
                var jsonFile=Path.Combine(dir.FullName,"conversations.json");
                File.WriteAllText(jsonFile,System.Text.Json.JsonSerializer.Serialize(new[]{new{uuid="long",name="Long Claude",
                    chat_messages=Enumerable.Range(1,1350).Select(n=>new{sender=n%2==1?"human":"assistant",text="Turn "+n})}}));
                env.files=[jsonFile];Click(s.ModePicker);Choose("Import newer Claude export");UntilReady(()=>!s.syncing);Click(s.ModePicker);Choose("Claude history");
                UntilReady(()=>!s.syncing);
                s.ArchiveQuery.Text="Long Claude";
                Click(Find(s.History,"Long Claude"));
                Click(s.ContinueHistory);s.RangeAll.IsChecked=true;
                Assert(s.numbered.Length==1350 && s.rangeFirst==1 && s.rangeLast==1350,"All 1350 Claude messages in range");
                s.RangeCustom.IsChecked=true;s.RangeStart.Text="1349";s.RangeEnd.Text="1350";
                Click(s.RangeApply);
                Assert(s.Current.Turns.Count==2 && s.Current.Turns.Last().Text=="Turn 1350","Claude custom continuation");
                File.WriteAllText(jsonFile,"not JSON");
                Click(s.ModePicker);Choose("Claude history");Click(s.SyncHistory);UntilReady(()=>!s.syncing);
                Assert(s.ArchiveStatus.Text.Contains("unchanged") && desktopHistory.Index().Chats.Count==2 && desktopHistory.Lines("long").Count==1350,"Bad Claude import preserves retained history");
                Click(s.ModePicker);Choose("LocDex Code");
                env.files=savedFiles;env.folders=savedFolders;env.yes=savedYes;
            }
            s.Open(original);
            Menu("File","Settings…");Section("Memory");
            var notes=Nodes<TextBox>(s.PageBody).Single(t=>t.MaxLength==4000);
            notes.Text="Project-specific rule";
            Click(Find(s.PageBody,"Save project memory"));Click(s.ReturnButton);
            var restoredNotes=System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!.ProjectNotes;
            Assert(restoredNotes[s.MemoryKey(original)]==notes.Text && s.ProjectMemory(windowChat)=="" && s.ProjectMemory(fork)=="","Project memory saved and isolated");
            using(var liveMonitor=new MonitorReader())
            {
                var live=Task.Run(()=>liveMonitor.Read(default));Pump(live);
                Assert(live.Result.Values.ContainsKey("cpuName") && live.Result.Values.ContainsKey("gpuName") && live.Result.Values.ContainsKey("ram"),"Live monitor sample");
                Console.WriteLine("Hardware sample "+string.Join(" ",new[]{"cpu","cpuTemp","gpu","gpuTemp","ram"}.Select(k=>k+" "+live.Result.Values.GetValueOrDefault(k))));
            }
            var sensor=PcSetup.Choose(new(){["/amdgpu/0"]="AMD",["/intelgpu/0"]="Intel"},
                [new("/amdcpu/0","Core (Tctl/Tdie)","Temperature",62),new("/amdgpu/0","GPU Core","Temperature",61),
                 new("/intelgpu/0","GPU Core","Load",4),new("/amdgpu/0","GPU Core","Load",81),new("/intelgpu/0","GPU Core","Temperature",47)]);
            Assert(sensor==new PcSetup.Snapshot(62,"AMD",81,61) && PcSetup.Choose([],[])==new PcSetup.Snapshot(),"Sensor identity and unavailable values");
            Assert(PcSetup.Choose([],[new("/intelcpu/0","Core #1","Temperature",56),
                new("/intelcpu/0","Core #2","Temperature",61),new("/intelcpu/0","Core #2 Distance to TjMax","Temperature",95)]).Cpu==61,
                "CPU fallback selects hottest valid core, ignoring temperature margins");
            {
                string FolderForTest(string leaf)=>Directory.CreateDirectory(Path.Combine(dir.FullName,leaf)).FullName;
                var testHomeRoot=FolderForTest("Workspace source");
                var backupHome=Path.Combine(dir.FullName,"Workspace backup");
                var testData=new Library([], [new Chat("",[new("Private fixture",[])]){General=true}]);
                testData.Engines.Basalt.Auto=true;
                var learnedRoot=Directory.CreateDirectory(Path.Combine(testHomeRoot,"Memory",testData.MemoryStore.ToString("N"))).FullName;
                File.WriteAllText(Path.Combine(learnedRoot,"notes.txt"),"test");
                File.WriteAllText(Path.Combine(testHomeRoot,"workspace.json"),System.Text.Json.JsonSerializer.Serialize(testData));
                foreach(var bucket in new[]{"History","Attachments"})
                    File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(testHomeRoot,bucket)).FullName,"data"),"fixture");
                WorkspaceBackup.Copy(testHomeRoot,Path.Combine(testHomeRoot,"Memory"),backupHome,false);
                var testId=Guid.NewGuid().ToString("N");
                var restoredRoot=Path.Combine(testHomeRoot,"Workspaces",testId);
                WorkspaceBackup.Copy(backupHome,Path.Combine(backupHome,"Memory"),restoredRoot,true);
                WorkspaceBackup.Select(testHomeRoot,testId);
                var copyData=System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(Path.Combine(WorkspaceBackup.Active(testHomeRoot),"workspace.json")))!;
                Assert(!copyData.Engines.Basalt.Auto && !copyData.HistorySync.Startup && copyData.Chats.Single().Turns.Single().Text=="Private fixture" &&
                    File.Exists(Path.Combine(restoredRoot,"Attachments","data")) && File.Exists(Path.Combine(restoredRoot,"History","data")) &&
                    File.Exists(Path.Combine(restoredRoot,"Memory",testData.MemoryStore.ToString("N"),"notes.txt")),"Restore preserves private workspace data without relaunching services");
                WorkspaceBackup.Select(testHomeRoot,"original");
                File.AppendAllText(Path.Combine(backupHome,"Attachments","data"),"corrupted");
                try{WorkspaceBackup.Copy(backupHome,Path.Combine(backupHome,"Memory"),Path.Combine(dir.FullName,"invalid-copy"),true);throw new Exception("Altered backup accepted");}
                catch(IOException ex) when(ex.Message.Contains("verification failed")){}
                Assert(WorkspaceBackup.Active(testHomeRoot)==testHomeRoot,"Altered backup refused and original workspace retained");
            }
            var memoryChat=new Chat(original.Folder,[new Turn("We prefer compact windows.",[])]);
            s.library.Chats.Add(memoryChat);
            string scope=s.MemoryKey(memoryChat);
            s.Learn(memoryChat,scope,1);
            Assert(memoryChat.Learned.Count==0,"Learning defaults off");
            s.library.LearningProjects.Add(scope);
            s.Learn(memoryChat,scope,1);s.Learn(memoryChat,scope,1);
            memoryChat.Turns.Add(new("Remember my password is private.",[]));
            s.Learn(memoryChat,scope,2);
            Assert(memoryChat.Learned.Count==1 && s.ProjectMemory(original).Contains("compact windows") && s.ProjectMemory(fork)=="","Scoped preference recall, duplicate and secret filtering");
            original.ExcludeLearning=true;
            Assert(s.ProjectMemory(original)==notes.Text,"Chat opt-out preserves manual notes");
            original.ExcludeLearning=false;
            s.Save();
            var stored=System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!;
            Assert(stored.Chats.Sum(c=>c.Learned.Count)==0 && stored.LearningProjects.Contains(scope),"Workspace stores no learned copies");
            Assert(File.Exists(s.NotePath(scope)) && s.NotePath(scope).StartsWith(Path.Combine(dir.FullName,"Custom memory ü")),"Custom memory path");
            s.RestoreLearning(stored);
            Assert(stored.Chats.Sum(c=>c.Learned.Count)==1,"Learned preferences survive reload");
            Menu("File","Settings…");Section("Memory");
            Setting("Semantic recall");Setting("Summarise long chats");
            Assert(!s.library.SemanticRecall && !s.library.SmartCompaction,"Independent smart memory controls");
            Setting("Semantic recall");Setting("Summarise long chats");
            Click(Find(s.PageBody,"Forget"));
            Assert(!File.Exists(s.NotePath(scope)) && !s.ProjectMemory(original).Contains("compact windows") && memoryChat.Turns.Count==2,"Forget preference preserves source");
            Click(s.ReturnButton);
            var longChat=Enumerable.Range(0,100).Select(i=>new Turn("Goal "+i+new string('x',100),[])).ToArray();
            var prepared=ContextMemory.Prepare(longChat,2048,s.FileRoot,notes.Text,out int skipped);
            Assert(skipped>0 && prepared.Length<100 && prepared.Last().Text.Contains("Goal 0") && prepared.Last().Text.Contains("Goal 99") &&
                prepared.Last().Text.Contains(notes.Text) && !longChat.Last().Text.Contains(notes.Text),"Compact preserves goal, latest request and original stored turns");
            var summary=ContextMemory.Prepare(longChat,2048,s.FileRoot,"",out _,summary:"Decision: Orchid");
            Assert(summary[^1].Text.Contains("Decision: Orchid") && summary[^1].Text.Contains("Goal 99") && !longChat[^1].Text.Contains("Orchid"),"Model summary stays separate from stored turns");
            if(Environment.GetEnvironmentVariable("LOCDEX_TEST_GIT") is {} gitRoot && Path.GetFileName(gitRoot).StartsWith("LocDex-git-fixture-")){
                string GitRun(params string[] args){var task=RunProjectGit(gitRoot,args);Pump(task);return task.Result;}
                Assert(GitRun("status","--short").Contains("flower.cs") && GitRun("log","-1","--oneline").Contains("Orchid"),"Git status and history");
                var initial=GitRun("branch","--show-current");
                GitRun("switch","-c","locdex-fixture");
                GitRun("add","flower.cs");
                GitRun("-c","user.name=Fixture","-c","user.email=fixture@example.invalid","-c","commit.gpgsign=false","commit","-m","Test daffodil");
                GitRun("switch","--no-guess",initial);
                GitRun("worktree","add","-b","orchid-branch",Path.Combine(dir.FullName,"fixture-tree"),"HEAD");
                Assert(GitRun("worktree","list").Contains("orchid-branch") && GitRun("branch","--list").Contains("locdex-fixture"),"Git create branch, commit, switch and worktree");
            }
            var preview=ChangePreview("foo","root\nold\nend","root\nnew\nend");
            Assert(preview.Contains("- old\n+ new") && !preview.Contains("- root"),"Diff shows changed lines");
            var agentTools=new ProjectTools(dir.FullName,"review",_=>Task.FromResult(ProjectTools.Grant.Denied)){
                Consult=(role,task,ct)=>Task.FromResult(role+" result for "+task)};
            var review=agentTools.Execute("consult_agent","{\"task\":\"check\"}",default).GetAwaiter().GetResult();
            Assert(review=="Reviewer result for check" && agentTools.Events.Single().Contains("Reviewer"),"Reviewer returns findings to parent");
            var separated=ChangePreview("foo","a\nkeep\nc","b\nkeep\nd");
            Assert(!separated.Contains("keep") && separated.Contains("@@ -3,1 +3,1 @@"),"Diff separates independent changes");
            var planner=agentTools.Execute("consult_agent","{\"role\":\"planner\",\"task\":\"check\"}",default).GetAwaiter().GetResult();
            Assert(planner=="Planner result for check","Specialist routing");
            foreach(var blocked in new[]{"write_file","computer_use","run_command","consult_agent","web_search","read_file"})
            {
                var child=agentTools.ReadOnlyChild();
                child.Execute(blocked,"{\"name\":\"../outside.txt\",\"task\":\"check\"}",default).GetAwaiter().GetResult();
                Assert(child.Blocked && child.AvailableTools.Select(tool=>tool.GetProperty("function").GetProperty("name").GetString())
                    .ToHashSet().SetEquals(new[]{"read_file","search_file","list_files","search_project_index","recall_project_memory","project_capabilities"}),"Specialist denies "+blocked);
            }
            var actions=new List<WorkOutput>();
            var editTools=new ProjectTools(dir.FullName,"write",request=>Task.FromResult(request.External?ProjectTools.Grant.Manual:ProjectTools.Grant.Sandbox)){
                Report=(_,output)=>{if(output!=null)actions.Add(output);}};
            File.WriteAllText(Path.Combine(dir.FullName,"diff.txt"),"before");
            var edit=editTools.Execute("write_file",System.Text.Json.JsonSerializer.Serialize(new{name="diff.txt",text="after",replace=true}),default);
            Pump(edit);
            if(actions.Count==0 && File.ReadAllText(Path.Combine(dir.FullName,"diff.txt"))=="before"){
                edit=editTools.Execute("write_file",System.Text.Json.JsonSerializer.Serialize(new{name="diff.txt",text="after",replace=true}),default);Pump(edit);
            }
            Assert(actions.Single().Content.Contains("- before\n+ after") && File.ReadAllText(Path.Combine(dir.FullName,"diff.txt"))=="after","Workspace diff from sandbox edit");
            var coder=editTools.SpecialistChild("Coder");
            var runner=editTools.SpecialistChild("Test runner");
            string[] Names(ProjectTools t)=>t.AvailableTools.Select(x=>x.GetProperty("function").GetProperty("name").GetString()!).ToArray();
            Assert(Names(coder).Contains("write_file") && Names(coder).Contains("edit_file") && !Names(coder).Contains("run_command") &&
                Names(runner).Contains("run_command") && Names(runner).Contains("poll_command") && !Names(runner).Contains("write_file"),"Explicit specialists have scoped tools");
            var blockedRun=runner.Execute("run_command","{\"unrestricted\":true,\"command\":\"echo test\",\"reason\":\"test\"}",default);Pump(blockedRun);
            Assert(runner.Blocked,"No unsandboxed specialist commands");
            var runTest=runner.Execute("run_command","{\"unrestricted\":false,\"command\":\"Write-Output 'fixture-pass'\",\"reason\":\"test\"}",default);Pump(runTest);
            var sessionId=System.Text.RegularExpressions.Regex.Match(runTest.Result,@"Command session ([0-9a-f]{32})").Groups[1].Value;
            async Task<string> WaitForFixture(){
                if(sessionId.Length==0)return runTest.Result;
                for(int i=0;i<100;i++){
                    var state=await runner.Commands.Poll(sessionId,default);
                    if(state.State!="Running")return state.Text;
                    await Task.Delay(300);
                }
                return "Command timed out";
            }
            var fixtureResult=WaitForFixture();Pump(fixtureResult);
            Assert(fixtureResult.Result.Contains("fixture-pass"),"Specialist runs sandbox test · "+fixtureResult.Result);
            var proposed=coder.Execute("write_file",System.Text.Json.JsonSerializer.Serialize(new{name="diff.txt",text="checked",replace=true}),default);Pump(proposed);
            var targetFile=Path.Combine(dir.FullName,"diff.txt");
            if(File.ReadAllText(targetFile)=="after"){
                proposed=coder.Execute("write_file",System.Text.Json.JsonSerializer.Serialize(new{name="diff.txt",text="checked",replace=true}),default);Pump(proposed);
            }
            Assert(File.ReadAllText(targetFile)=="checked" && actions.Last().Edit?.Before=="after","Coder replacement retains before and after");
            var stale=CommandRunner.Execute(dir.FullName,false,"checked_edit",targetFile,"bad",true,default,"wrong");Pump(stale);
            Assert(stale.Result.Code!=0 && File.ReadAllText(targetFile)=="checked","Reject undo after intervening edit");
            var undo=CommandRunner.Execute(dir.FullName,false,"checked_edit",targetFile,"after",true,default,"checked");Pump(undo);
            Assert(undo.Result.Code==0 && File.ReadAllText(targetFile)=="after","Undo exact sandbox edit");
            s.useBasalt=true;s.selected="Demo";
            var historyDir=Directory.CreateDirectory(Path.Combine(dir.FullName,"Long export")).FullName;
            var longLines=Enumerable.Range(1,1350).Select(i=>new ArchiveLine(i%2==1?"You":"Codex",
                i==675?"Which finish for Windward?":i==676?"Brushed bronze.\nSecond line.":$"Exchange {i}")).ToList();
            using(var zip=System.IO.Compression.ZipFile.Open(Path.Combine(historyDir,"Codex.zip"),System.IO.Compression.ZipArchiveMode.Create))
            using(var output=zip.CreateEntry(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("long"u8))+".json").Open())
                System.Text.Json.JsonSerializer.Serialize(output,longLines);
            var destinationDir=new ArchiveStore(historyDir,"Codex").ExportText(s.SharedFolder,"Codex","Studio: North",[(new("long","Drawing/brief","studio",0,false,false,1350),1)]);
            var full=File.ReadAllText(Directory.GetFiles(destinationDir).Single());
            Assert(Path.GetFileName(destinationDir).Contains(DateTime.Today.ToString("yyyy-MM-dd")) &&
                longLines.Select((m,i)=>full.Contains($"[{i+1:D4}] {m.Role}"+Environment.NewLine+m.Text)).All(x=>x),"All 1,350 messages exported with roles, numbers and multiline text");
            string sent="";
            s.testInference=(input,delta,token)=>{sent=input.Last().Text;delta("Fixture reply");return Task.FromResult<TokenStats?>(null);};
            var fresh=new Chat("",[new("What finish did we choose for Windward?",[])]){General=true};
            s.Open(fresh);Pump(s.Generate(fresh.Turns));
            Assert(sent.Contains("Brushed bronze") && sent.Contains("[0676] Codex") && !sent.Contains("Exchange 1350") &&
                !fresh.Turns[0].Text.Contains("bronze"),"New Chat receives relevant middle exchange without transcript or prompt mutation");
            s.library.PauseSharedRecall=true;
            fresh.Turns.Add(new("What finish did we choose for Windward?",[]));Pump(s.Generate(fresh.Turns));
            Assert(!sent.Contains("bronze"),"Paused shared recall");
            s.library.PauseSharedRecall=false;
            var freshCode=new Chat(original.Folder,[new("Find the Windward decision",[])]);
            s.Open(freshCode);Pump(s.Generate(freshCode.Turns));
            Assert(sent.Contains("Brushed bronze"),"Code recalls shared transcripts across projects");
            s.NewTemporary();
            s.Current.Turns.Add(new("Find the Windward decision",[]));Pump(s.Generate(s.Current.Turns));
            Assert(!sent.Contains("bronze"),"Temporary chat excludes shared history");
            void UntilReady(Func<bool> ready)
            {
                var limit=DateTime.UtcNow.AddSeconds(6);
                while(!ready() && DateTime.UtcNow<limit)s.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                if(!ready())throw new Exception("UI timeout at "+s.VoiceStatus.Text+" "+env.notice);
                s.UpdateLayout();
            }
            using(var wave=new MemoryStream()){
                s.speech.TestWave=wave;
                Pump(s.speech.Say("Please open the window","",default));
                s.speech.Release();wave.Position=0;s.NewTemporary();
                Click(s.DictateButton);UntilReady(()=>s.voice==null);
                Assert(s.Prompt.Text.TrimEnd('.')=="Please open the window" && s.Current.Turns.Count==0,"Whisper audio into editable draft");
                s.Prompt.Clear();wave.Position=0;env.yes=true;
                Click(s.TalkButton);UntilReady(()=>s.voice==null);
                Assert(s.Current.Turns.Count==2 && sent.TrimEnd('.')=="Please open the window" &&
                    s.Current.Turns[1].Model==s.selected && s.Current.Turns[1].Text=="Fixture reply","Whisper audio through selected model request and spoken response");
            }
            var audio=new FixtureSpeech();s.speech=audio;
            s.NewTemporary();
            s.Prompt.Text="Keep original text";s.Prompt.Select(5,8);
            audio.Input.Enqueue("new");
            Click(s.DictateButton);
            Assert(s.Prompt.IsVisible && !s.VoiceStage.IsVisible && s.Prompt.Text=="Keep new text" && s.Current.Turns.Count==0,"Dictation stays visible and edits selection without sending");
            Click(s.VoiceCancel);
            Assert(s.Prompt.Text=="Keep original text" && !s.Prompt.IsReadOnly,"Cancel restores draft");
            s.Prompt.Clear();audio.Input.Enqueue("Voice draft");
            Click(s.DictateButton);Click(s.VoiceEnd);UntilReady(()=>s.voice==null);
            Assert(s.Prompt.Text=="Voice draft" && s.Current.Turns.Count==0,"Finish retains editable dictation");
            s.Prompt.Clear();env.yes=true;
            audio.Input.Enqueue("First question");audio.Input.Enqueue("Second question");
            Click(s.TalkButton);UntilReady(()=>audio.Spoken.Count==1);
            Assert(audio.Spoken[0]=="Fixture reply" && s.Current.Turns.Count==2 && s.voice!.Input==null,"Conversation sends and speaks with microphone closed");
            Assert(s.Orb.IsVisible && s.Orb.State==VoiceOrb.Phase.Speaking && s.OrbSkip.IsVisible && !s.Home.IsVisible &&
                !Nodes<TextBlock>(s.VoiceStage).Any(t=>t.IsVisible && t.Text.Length>1),"Voice orb speaking without transcript or labels");
            if(Environment.GetEnvironmentVariable("LOCDEX_ORB_PREVIEW")=="1"){
                var stage=s.VoiceStage;
                var shot=new RenderTargetBitmap((int)stage.ActualWidth,(int)stage.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                shot.Render(stage);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));
                using var image=File.Create(Path.Combine(AppContext.BaseDirectory,"voice-stage.png"));png.Save(image);
            }
            Click(s.OrbSkip);UntilReady(()=>audio.Spoken.Count==2);
            Assert(s.Current.Turns.Count==4 && s.Current.Turns[2].Text=="Second question","Hands-free next turn");
            Click(s.OrbAudio);UntilReady(()=>s.voice?.Input!=null);
            Assert(s.Orb.State==VoiceOrb.Phase.Listening && !s.OrbSkip.IsVisible,"Voice orb listening state");
            Click(s.OrbMic);UntilReady(()=>s.voice?.Resume!=null);
            Assert(s.voice!.Muted && s.voice.Quiet && s.voice.Input==null,"Separate voice output and microphone mute");
            Assert(s.Orb.State==VoiceOrb.Phase.Muted && !s.Orb.Running,"Muted orb stops drawing");
            Click(s.OrbMic);UntilReady(()=>s.voice?.Input!=null);
            Click(s.OrbEnd);
            Assert(!s.Orb.IsVisible && !s.Orb.Running && s.Home.IsEnabled,"End removes orb and stops timer");
            Assert(s.Conversation.IsVisible && Nodes<TextBox>(s.Messages).Where(t=>t.IsVisible).Select(t=>t.Text)
                .SequenceEqual(new[]{"First question","Fixture reply","Second question","Fixture reply"}),"End reveals both questions and replies in order");
            Assert(s.voice==null && s.Send.IsVisible && !s.Prompt.IsReadOnly,"End voice restores composer");
            s.NewTemporary();
            var finishReply=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            s.testInference=async(_,delta,token)=>{
                delta("First sen");delta("tence.");
                await finishReply.Task.WaitAsync(token);
                delta(" The rest.");return null;
            };
            audio.Input.Enqueue("Streaming question");
            Click(s.TalkButton);UntilReady(()=>audio.Spoken.Count==3);
            Assert(audio.Spoken[^1]=="First sentence." && s.voice!.Generating && s.voice.Input==null,"Speak before generation finishes");
            Click(s.OrbSkip);finishReply.SetResult();UntilReady(()=>s.voice?.Input!=null);
            Click(s.OrbEnd);
            Assert(audio.Spoken.Count==3 && s.Current.Turns[^1].Text=="First sentence. The rest.","Skip preserves remaining transcript");
            Click(s.DictateButton);s.NewTemporary();
            Assert(s.voice==null,"Navigation stops microphone");
            env.yes=false;s.speech=new WindowsSpeech();
            var reader=editTools.ReadOnlyChild();
            var initialInstructions=reader.RootInstructions(default);Pump(initialInstructions);
            var read=reader.Execute("read_file","{\"name\":\"diff.txt\"}",default);
            Pump(read);
            Assert(read.Result=="after","Specialist sandbox read");
            s.testInference=(input,delta,token)=>{delta(input[0].Text.StartsWith("Trace relevant")?"Found project symbols":"Wrong role");return Task.FromResult<TokenStats?>(null);};
            s.testDelegationAcceptance=true;
            s.Open(memoryChat);
            Pump(s.RunSpecialist(memoryChat,"Explorer","Trace project"));
            Assert(s.recentJobs.First().Agents.Single(agent=>agent.Name=="Explorer") is {Status:"Accepted by lead",Result:"Found project symbols",Accepted:true} && s.jobs.Count==0,"Summary specialist lifecycle");
            s.testDelegationAcceptance=null;
            var response=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            s.testInference=async(_,delta,token)=>{await response.Task.WaitAsync(token);delta("Fixture answer");return null;};
            s.NewTemporary();var a=s.Current;
            a.Turns.Add(new("First task",[]));var one=s.Generate(a.Turns);
            s.NewTemporary();var b=s.Current;
            b.Turns.Add(new("Second task",[]));var two=s.Generate(b.Turns);
            s.OpenChatWindow(a);
            Assert(s.WaitForChat(a,s.Active(a.Turns)!.Cancel.Token,true).IsCompletedSuccessfully && ReferenceEquals(s.Current,b),
                "Detached workspace tools keep the main chat in place");
            Dialog(()=>accepted=prompts.Approve(s,"Detached request",s.Active(a.Turns)!.Cancel.Token),"Allow this project action?",w=>{
                Assert(w.Owner==s.chatWindows[a],"Approval belongs to the correct detached chat");
                Click(Find(w,"Deny"));
            },s.chatWindows[a]);
            Assert(!accepted && ReferenceEquals(s.Current,b),"Detached denial preserves active chat");
            s.chatWindows[a].Close();
            var paused=s.WaitForChat(a,s.Active(a.Turns)!.Cancel.Token);
            Assert(!paused.IsCompleted && s.Active(a.Turns)!.Status=="Waiting for chat","Tool waits for its own chat");
            s.VisitJob(s.Active(a.Turns)!);Pump(paused);
            Assert(s.Current==a && s.Active(a.Turns)!.Status=="Running","Task resumes after returning to the correct chat");
            s.Open(b);
            Click(Find(s.Root,"Tasks"));
            Assert(s.jobs.Count==2 && s.taskWindow!.IsVisible && Nodes<Button>(s.taskList!).Count(b=>Label(b)=="Stop")==2,"Independent task controls");
            Click(Find(s.taskList!,"Stop"));Pump(one);
            Assert(s.jobs.Count==1 && !two.IsCompleted && a.Turns.Count==1 && s.failures[a.Turns].Contains("stopped"),"Stop only selected task");
            s.taskWindow!.Close();
            s.WindowState=WindowState.Minimized;response.SetResult();Pump(two);
            Assert(b.Turns.Last().Text=="Fixture answer" && s.jobs.Count==0 && s.running==null,"Second task completes minimized");
            s.WindowState=WindowState.Normal;
            s.testInference=async(_,_,token)=>{await Task.Delay(Timeout.Infinite,token);return null;};
            var timeoutTask=s.Generate(b.Turns);
            s.Active(b.Turns)!.Cancel.CancelAfter(30);Pump(timeoutTask);
            Assert(s.failures[b.Turns].Contains("timed out") && s.jobs.Count==0,"Timeout cleans up independently");
            var busyStates=new List<bool>();
            int attempts=0;
            var wait=Basalt.WhenReady(()=>Task.FromResult(new System.Net.Http.HttpResponseMessage(
                ++attempts==1?System.Net.HttpStatusCode.Conflict:System.Net.HttpStatusCode.OK)),busyStates.Add,default);
            Pump(wait);wait.Result.Dispose();
            Assert(attempts==2 && busyStates.SequenceEqual(new[]{true,false}),"Wait for Basalt before starting response");
            s.testInference=null;s.useBasalt=false;
            using var tray=new System.Windows.Forms.NotifyIcon();
            s.TaskTray(tray);
            s.ShowInTaskbar=true;
            Assert(!s.library.TrayMinimise,"Taskbar is the default for a new workspace");
            Click(Find(s.Root,"Minimise"));
            Assert(s.WindowState==WindowState.Minimized && s.ShowInTaskbar,"Minimise keeps LocDex on the taskbar");
            s.WindowState=WindowState.Normal;s.UpdateLayout();
            s.Page("General");Setting("Minimise to tray");Click(s.ReturnButton);
            Click(Find(s.Root,"Minimise"));
            Assert(s.WindowState==WindowState.Minimized && !s.ShowInTaskbar,"Opt-in tray mode hides the taskbar button");
            s.OpenFromTray();s.UpdateLayout();
            Assert(s.WindowState==WindowState.Normal && s.ShowInTaskbar,"Tray restore brings back the taskbar button");
            s.Page("General");Setting("Minimise to tray");Click(s.ReturnButton);
            Click(Find(s.Root,"Minimise"));
            Assert(s.ShowInTaskbar && !System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!.TrayMinimise,
                "Switching back to the taskbar persists");
            s.WindowState=WindowState.Normal;s.UpdateLayout();
            var spare=new Shell(Path.Combine(dir.FullName,"spare.json")){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
            spare.Show();Click(Find(spare.MenuBar,"File"));Click(Find(spare.flyout!.Child,"Exit"));Assert(!spare.IsVisible,"File exit");
            Click(Find(s.Root,"Close"));
            Assert(!s.IsVisible,"Close window");
            Console.WriteLine($"Completed {clicks} button clicks and {assertions} checks");
            return 0;
        }
        catch(Exception ex){Console.WriteLine($"FAILED after {clicks} clicks at {last}: {ex}");return 1;}
        finally {dir.Delete(true);}
    }
}
#endif
