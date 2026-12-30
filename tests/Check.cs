using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace LocDex;

public partial class Shell
{
#if FLOW_TEST
    static int CheckStartupLogo(Application app)
    {
        var scratch=Directory.CreateTempSubdirectory("LocDex-splash-");
        int frames=0;
        bool transparent=false,opened=false;
        double elapsed=0;
        app.Startup+=(_,_)=>{app.MainWindow.Opacity=0;app.MainWindow.ShowActivated=false;};
        try{
            int code=RunWithLogo(app,()=>{
                var watch=System.Diagnostics.Stopwatch.StartNew();
                var splash=app.MainWindow;
                frames++;
                splash.Closed+=(_,_)=>elapsed=watch.Elapsed.TotalSeconds;
                var logo=(System.Windows.Controls.Image)splash.Content;
                var image=new System.Windows.Media.Imaging.RenderTargetBitmap(208,208,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                image.Render(logo);
                var pixels=new byte[208*208*4];
                image.CopyPixels(pixels,208*4,0);
                byte Alpha(int x,int y)=>pixels[4*(y*208+x)+3];
                transparent=splash.IsVisible && !splash.ShowInTaskbar && splash.AllowsTransparency &&
                    splash.WindowStyle==WindowStyle.None && splash.WindowStartupLocation==WindowStartupLocation.CenterScreen &&
                    splash.Background==System.Windows.Media.Brushes.Transparent && Alpha(0,0)==0 && Alpha(105,100)==0 &&
                    Alpha(32,104)==255 && Alpha(186,104)==255;
                var shell=new Shell(Path.Combine(scratch.FullName,"workspace.json")){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
                shell.ContentRendered+=(_,_)=>{
                    opened=app.MainWindow==shell && shell.IsVisible && !splash.IsVisible && app.Windows.Count==1;
                    shell.Close();
                };
                return shell;
            });
            Console.WriteLine($"Startup logo · frames {frames}, transparent {transparent}, visible {elapsed:F3}s, workspace opened {opened}");
            return code==0 && frames==1 && transparent && opened && elapsed is >=2.95 and <3.6?0:1;
        }finally{scratch.Delete(true);}
    }
#endif

    static int MeasureIdle(Application app)
    {
        var scratch=Directory.CreateTempSubdirectory("LocDex-idle-");
        var sample = new Shell(AppPaths.Child(scratch.FullName,"workspace.json"))
            { ShowActivated = false, ShowInTaskbar = false, IsHitTestVisible = false };
        sample.Loaded += async (_, _) => {
            await Task.Delay(3000);
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(10000);
            process.Refresh();
            Console.WriteLine($"Idle {watch.Elapsed.TotalSeconds:F2}s, CPU {(process.TotalProcessorTime-cpu).TotalMilliseconds:F0}ms, working set {process.WorkingSet64/1048576d:F1} MiB, private bytes {process.PrivateMemorySize64/1048576d:F1} MiB");
            sample.Close();
        };
        try{return app.Run(sample);}
        finally{if(!scratch.EnumerateFileSystemInfos().Any())scratch.Delete();}
    }

    static int Check()
    {
        var fixture=Directory.CreateTempSubdirectory("LocDex-ui-");
        string path=Path.Combine(fixture.FullName,"workspace.json");
        static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
        try
        {
            var shell = new Shell(path) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            shell.Show();
            CheckReorder(fixture.FullName);
            CheckBenchmarkResults(fixture.FullName);
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(shell.Dispatcher));
            void SubmitAndWait()
            {
                var task=shell.SubmitAsync();
                if(!task.IsCompleted)
                {
                    var frame=new System.Windows.Threading.DispatcherFrame();
                    task.GetAwaiter().OnCompleted(()=>frame.Continue=false);
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                }
                task.GetAwaiter().GetResult();
            }
            void Layout(double width, double height)
            {
                shell.Measure(new Size(width, height));
                shell.Arrange(new Rect(0,0,width,height));
                shell.UpdateLayout();
            }
            Layout(1220,800);
            Require(shell.Home.ActualWidth == 800 && !shell.Send.IsEnabled, $"Desktop width {shell.Home.ActualWidth}, send {shell.Send.IsEnabled}");
            void DragSidebar(double delta)
            {
                shell.SidebarSplitter.RaiseEvent(new DragStartedEventArgs(0,0));
                shell.SidebarSplitter.RaiseEvent(new DragDeltaEventArgs(delta,0));
                Layout(1220,800);
                shell.SidebarSplitter.RaiseEvent(new DragCompletedEventArgs(delta,0,false));
            }
            DragSidebar(60);
            Require(shell.Rail.ActualWidth == 320 && new Shell(path).library.SidebarWidth == 320, "Sidebar drag persists");
            shell.Page("General");
            Layout(1220,800);
            Require(shell.SettingsSidebar.ActualWidth == shell.Rail.ActualWidth,
                $"Settings page sidebar width: settings {shell.SettingsSidebar.ActualWidth}, rail {shell.Rail.ActualWidth}");
            DragSidebar(30);
            Require(shell.SettingsSidebar.ActualWidth == 350 && shell.Rail.ActualWidth == 350,
                $"Sidebar drag on settings page: settings {shell.SettingsSidebar.ActualWidth}, rail {shell.Rail.ActualWidth}");
            DragSidebar(-30);
            shell.ReturnToChat(shell,new());
            shell.SetRail(false);
            Require(shell.SidebarSplitter.Visibility == Visibility.Collapsed, "Hidden sidebar has no resize handle");
            shell.SetRail(true);
            Layout(1220,800);
            Require(shell.SidebarSplitter.Visibility == Visibility.Visible && shell.Rail.Width == new GridLength(320),
                $"Sidebar splitter after hide/show: visibility {shell.SidebarSplitter.Visibility}, width {shell.Rail.Width}");
            DragSidebar(-60);
            shell.Prompt.Text = "First line\nSecond line";
            Layout(1220,800);
            Require(shell.Prompt.FontSize == 14 && shell.Hint.FontSize == shell.Prompt.FontSize &&
                Math.Abs(shell.Prompt.GetRectFromCharacterIndex(11).Y - shell.Prompt.GetRectFromCharacterIndex(0).Y - 21) < 1,
                "Composer font and line spacing");
            Require(shell.Send.IsEnabled && shell.Hint.Visibility == Visibility.Collapsed, "Input state");
            var sample=Path.Combine(fixture.FullName,"sample.txt");
            File.WriteAllText(sample,"attachment content");
            shell.AddFiles([sample]);
            Require(shell.Attachments.Children.Count==1,"Attachment chip");
            SubmitAndWait();
            Require(shell.Messages.Children.OfType<System.Windows.Controls.Border>().Single().Child is System.Windows.Controls.StackPanel bubble &&
                bubble.Children.OfType<System.Windows.Controls.TextBox>().Single() is { Text: "First line\nSecond line" } message &&
                message.Style == shell.Prompt.Style &&
                shell.Hero.Visibility == Visibility.Collapsed && shell.Conversation.IsVisible, "Conversation transition");
            var spacer=new System.Windows.Controls.Border {Height=2400};
            shell.Messages.Children.Add(spacer);
            foreach(int width in new[]{1220,760})
            {
                Layout(width,800);
                var view=shell.Conversation;
                var bar=(System.Windows.Controls.Primitives.ScrollBar)view.Template.FindName("PART_VerticalScrollBar",view);
                Require(bar.IsVisible && bar.ActualWidth==12 && bar.Template.FindName("Grip",bar)!=null,
                    $"Dark scrollbar width {bar.ActualWidth}, visible {bar.IsVisible}");
                double X(FrameworkElement item)=>item.TranslatePoint(new Point(),shell.Workspace).X;
                Require(Math.Abs(X(bar)+bar.ActualWidth-shell.Workspace.ActualWidth)<2 &&
                    Math.Abs(X(shell.Messages)-X(shell.Home))<2 && Math.Abs(shell.Messages.ActualWidth-shell.Home.ActualWidth)<2,
                    $"Conversation alignment {X(bar)} {shell.Workspace.ActualWidth} {X(shell.Messages)} {X(shell.Home)}");
                view.ScrollToTop();shell.UpdateLayout();
                System.Windows.Controls.Primitives.ScrollBar.PageDownCommand.Execute(null,bar);
                shell.UpdateLayout();
                Require(view.VerticalOffset>0,"Scroll track page down");
                Require(shell.JumpToBottom.IsVisible,"Scroll-up reveals jump button");
                view.ScrollToVerticalOffset(view.ScrollableHeight-40);
                shell.UpdateLayout();
                Require(!shell.AtLatest && shell.JumpToBottom.IsVisible,"Reading near bottom pauses following");
                double reading=view.VerticalOffset;
                spacer.Height+=100;
                shell.UpdateLayout();
                Require(view.VerticalOffset==reading,"Growing message keeps reading position");
                shell.JumpToBottom.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                shell.UpdateLayout();
                Require(shell.AtLatest && !shell.JumpToBottom.IsVisible,"Jump returns to latest and hides");
            }
            shell.Messages.Children.Remove(spacer);
            shell.UpdateLayout();
            Require(!shell.JumpToBottom.IsVisible,"Short chat hides jump button");
            Layout(1220,800);
            var lines=new System.Windows.Controls.TextBox {Text=string.Join("\n",Enumerable.Repeat("A complete line",120)),FontSize=15,IsReadOnly=true};
            shell.Messages.Children.Add(lines);
            Layout(1220,800);
            var viewLines=shell.Conversation;
            var firstLine=lines.GetRectFromCharacterIndex(0);
            double lineY=lines.TranslatePoint(firstLine.TopLeft,viewLines).Y;
            viewLines.ScrollToVerticalOffset(viewLines.VerticalOffset+lineY+firstLine.Height/2);
            shell.UpdateLayout();
            var edge=shell.Messages.Clip?.Bounds??Rect.Empty;
            Require(!edge.IsEmpty && shell.Messages.TranslatePoint(edge.TopLeft,viewLines).Y>=firstLine.Height/2-1,"No partial top line");
            var lastLine=lines.GetRectFromCharacterIndex(lines.GetCharacterIndexFromPoint(
                new Point(3,viewLines.ViewportHeight-lines.TranslatePoint(new Point(),viewLines).Y-1),true));
            double lower=lines.TranslatePoint(lastLine.BottomLeft,viewLines).Y;
            if(lower>viewLines.ViewportHeight)
                Require(shell.Messages.TranslatePoint(edge.BottomLeft,viewLines).Y<=lower-lastLine.Height+1,"No partial bottom line");
            viewLines.ScrollToEnd();shell.UpdateLayout();
            Require(shell.AtLatest && lines.TranslatePoint(lines.GetRectFromCharacterIndex(lines.Text.Length-1).BottomLeft,viewLines).Y<=viewLines.ViewportHeight,"Last line fits");
            shell.Messages.Children.Remove(lines);
            shell.New(shell.Current.Folder);
            shell.Prompt.Text = "Draft";
            shell.ShowChat(0);
            shell.ShowChat(1);
            Require(shell.Prompt.Text == "Draft", "Draft restoration");
            var restored = new Shell(path);
            Require(restored.library.Chats.Single().Turns.Single() is { Text:"First line\nSecond line", Files:["sample.txt"] }, "Chat persistence");
            restored.Search();
            restored.Query.Text = "unmatched";
            Require(restored.Results.Children.Count == 0,"Filter");
            restored.Query.Text = "SECOND";
            Require(restored.Results.Children.Count == 1,"Match");
            restored.CloseSearch(restored,new());
            foreach (var (_,_,title,_) in Pages)
            {
                shell.Page(title);
                Layout(1220,800);
                Require(shell.PageBody.Children.Count > 0 && shell.PageTitle.Text == title && !shell.Workspace.IsEnabled, title);
            }
            shell.Page("Appearance");
            foreach (var (name,hex) in Accents)
            {
                var swatch=shell.accentPanel!.Children.OfType<System.Windows.Controls.Button>().Single(b=>Equals(b.ToolTip,name));
                swatch.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Layout(1220,800);
                var selected=shell.accentPanel!.Children.OfType<System.Windows.Controls.Button>()
                    .Single(b=>System.Windows.Automation.AutomationProperties.GetName(b).EndsWith(" selected"));
                Require(Equals(selected.ToolTip,name) && selected.ActualWidth>=28 &&
                    shell.Avatar.Background.ToString()==Paint(hex).ToString() &&
                    shell.Prompt.SelectionBrush==shell.Avatar.Background,"Accent "+name);
            }
            shell.Page(AgentSettings);
            shell.accessChat=shell.Current; shell.accessRoot=shell.Primary(shell.Current.Folder); shell.accessMode=2; shell.RefreshAccess();
            Require(shell.AccessText.Text=="Full access","Access indicator");
            shell.Change(() => { shell.library.CtrlEnter=true; shell.library.Indicators=false; });
            var reopened = new Shell(path);
            Require(reopened.library.Accent==Accents.Last().Name && reopened.Avatar.Background.ToString()==Paint(Accents.Last().Hex).ToString(),"Accent persistence");
            Require(reopened.library.CtrlEnter && reopened.Meters.Visibility == Visibility.Collapsed && reopened.accessMode == 0, "Preference persistence and permission reset");
            shell.ReturnToChat(shell,new());
            Require(shell.Workspace.IsEnabled && shell.Prompt.Text == "Draft", "Return from settings");
            foreach (string menu in Menus)
            {
                shell.ShowMenu(shell.MenuBar,menu);
                Require(shell.flyout?.IsOpen == true, menu);
                shell.Dismiss();
            }
            shell.MainMenu(shell.MenuBar.Children[0],new());
            Require(System.Windows.Documents.TextElement.GetFontFamily(shell.flyout!.Child).Source == "Segoe UI", "Menu text must not inherit the icon font");
            shell.Dismiss();
            shell.AccessMenu(shell.Access,new());
            var list = (System.Windows.Controls.StackPanel)((System.Windows.Controls.ScrollViewer)((System.Windows.Controls.Border)shell.flyout!.Child).Child).Content;
            list.Children.OfType<System.Windows.Controls.Button>().First().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Require(shell.accessMode == 0 && shell.flyout == null, "Permission selection");
            string copy=Path.Combine(shell.FileRoot,shell.library.Chats[0].Turns[0].AttachmentId!,"sample.txt");
            File.Delete(sample);
            Require(File.ReadAllText(copy)=="attachment content","Saved attachment copy");
            shell.SwitchMode(true);
            Require(shell.Current.General && shell.History.Children.Count==0 && shell.Prompt.Text=="","Separate Chat");
            Require(!shell.library.AllowAutomationRequests && !shell.library.AllowResearchRequests,"Browser defaults");
            shell.Page(WebSettings);
            var research = shell.PageBody.Children.OfType<System.Windows.Controls.Border>()
                .SelectMany(border=>((System.Windows.Controls.DockPanel)border.Child).Children.OfType<System.Windows.Controls.Button>())
                .First(b=>b.ToolTip?.ToString()?.StartsWith("Web research")==true);
            research.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Require(shell.library.AllowResearchRequests && !shell.library.AllowAutomationRequests,"Browser toggle");
            shell.ReturnToChat(shell,new());
            shell.TabSwitch.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Require(shell.TabSwitch.Content is System.Windows.Shapes.Path && Equals(shell.TabSwitch.ToolTip,"Hide tabs"),"Tab toolbar icon");
            Require(shell.Tabs.Children.Count==1 && shell.ContentPane.IsVisible && shell.WebButton.Content.ToString()!.Contains("Ask"),"Tabs and browser state");
            shell.TabsClick(shell,new());
            string png=Path.Combine(fixture.FullName,"sample.png");
            var bitmap=System.Windows.Media.Imaging.BitmapSource.Create(1,1,96,96,System.Windows.Media.PixelFormats.Bgra32,null,new byte[]{0,0,255,255},4);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using(var stream=File.Create(png)) encoder.Save(stream);
            shell.AddFiles([png]);
            Require(shell.Send.IsEnabled && Thumbnail(png,80)!=null,"Image only");
            SubmitAndWait();
            Require(shell.Current.Title=="sample.png" && shell.History.Children.Count==1,"Picture saved");
            shell.Prompt.Text="Research plans. Other details.";
            SubmitAndWait();
            Require(Digest(shell.Current).Contains("Research plans") && !Digest(shell.Current).Contains("Other details") &&
                Transcript(shell.Current).Contains("Other details") && !Transcript(shell.Current).Contains(fixture.FullName),"Summary and share");
            shell.SwitchMode(false);
            Require(!shell.Current.General && shell.Prompt.Text=="Draft","Code draft retained");
            shell.library.Projects.Add(fixture.FullName);
            shell.Pin(fixture.FullName);
            var saved=new Shell(path);
            Require(saved.OrderedProjects.First()==fixture.FullName && saved.library.AllowResearchRequests && !saved.library.AllowAutomationRequests,"Persisted independent preferences");
            saved.Pin(fixture.FullName);
            Require(saved.library.Pins.Count==0,"Unpin");
            shell.AddMenu(shell.AddButton,new());
            Require(shell.flyout!.IsOpen,"Attachments menu");
            shell.Dismiss();
            shell.Page("General");
            shell.SettingsQuery.Text="browser";
            Require(shell.Sections.Children.Count==1,"Settings keyword search");
            shell.ReturnToChat(shell,new());
            shell.ModeMenu(shell.ModePicker,new());
            Require(shell.flyout!.IsOpen,"Mode picker");
            shell.Dismiss();
            shell.SummaryButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Layout(1220,800);
            Require(shell.SummaryPane.IsVisible && shell.Workspace.IsVisible && shell.SummaryBody.Children.OfType<System.Windows.Controls.TextBlock>().Any(t=>t.Text=="No outputs yet"),"Empty summary pane");
            shell.TogglePinned(shell.PinSummary,new());
            var thread=shell.library.Chats.First(c=>c.General);
            var agent=new AgentActivity("Review","Check file","Working","Test model","Review result");
            thread.Activity.Agents.Add(agent);
            thread.Activity.Agents.Add(new("Research","Inspect","Done","Test","Complete"));
            thread.Activity.Outputs.Add(new("Report","Document","Result"));
            thread.Activity.Steps.Add(new("Review","In progress"));
            thread.Activity.Sources.Add("Example source");
            shell.Open(thread);
            Require(shell.SummaryPane.IsVisible && shell.SummaryBody.Children.OfType<System.Windows.Controls.Button>().Any(b=>Equals(b.ToolTip,"Check file")),"Pinned summary tracks tabs");
            shell.SummaryBody.Children.OfType<System.Windows.Controls.Button>().First(b=>Equals(b.ToolTip,"Check file")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Require(shell.SummaryBody.Children.OfType<System.Windows.Controls.TextBlock>().Any(t=>t.Text=="Review result"),"Subagent details");
            shell.RenderSummary();
            shell.ToggleSummary();
            shell.Archive(thread);
            Require(thread.Archived && !shell.Available(thread),"Archive chat");
            shell.Page("Archived chats");
            var archivedRow=(System.Windows.Controls.Border)shell.PageBody.Children[0];
            ((System.Windows.Controls.DockPanel)archivedRow.Child).Children.OfType<System.Windows.Controls.Button>().Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Require(!thread.Archived,"Restore chat");
            shell.ReturnToChat(shell,new());
            var primary=Directory.CreateDirectory(Path.Combine(fixture.FullName,"primary")).FullName;
            Require(shell.StoreProject("fixture","Project A",[fixture.FullName,primary]),"Project creation");
            shell.New("fixture");
            Require(shell.Project.Text=="Project A","Project label");
            Require(shell.StoreProject("fixture","Project B",[primary,fixture.FullName]),"Edit project");
            var reload=new Shell(path);
            Require(reload.Primary("fixture")==primary && reload.NameOf("fixture")=="Project B","Primary folder and project name persistence");
            Require(reload.library.Chats.First(c=>c.General).Activity.Outputs.Single().Content=="Result","Output persistence");
            shell.SetProjectHidden("fixture",true);
            Require(!shell.OrderedProjects.Contains("fixture") && Directory.Exists(primary),"Remove without deleting");
            shell.SetProjectHidden("fixture",false);
            Require(shell.OrderedProjects.Contains("fixture"),"Restore project");
            Require(shell.ProjectMenuFor("fixture").Items.Count==10,"Project options");
            shell.Zoom(10);
            Require(shell.library.Zoom == 110, "Zoom in");
            shell.Zoom(0);
            shell.SetRail(false);
            shell.Width = 620;
            Layout(620,500);
            Require(shell.Home.ActualWidth is > 0 and <= 572, "Compact layout");
            shell.ToggleSummary();
            Layout(620,500);
            Require(shell.SummaryPane.IsVisible && !shell.Workspace.IsVisible,"Narrow summary");
            shell.ToggleSummary();
            Require(shell.Workspace.IsVisible,"Return to conversation");
            shell.Close();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally { fixture.Delete(true); }
    }
}






