#if FLOW_TEST
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LocDex;

public partial class Shell
{
    sealed class ReleaseFeed(JsonElement response):HttpMessageHandler
    {
        internal JsonElement Response=response;
        internal int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            if(request.Method!=HttpMethod.Get || request.RequestUri?.AbsoluteUri!="https://api.github.com/repos/mcaoestudios/LocDex/releases/latest" ||
                request.Content!=null || request.Headers.Authorization!=null)throw new Exception("Unexpected release request");
            Requests++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(Response.GetRawText())});
        }
    }

    static int CheckUpdateCards(Application app){
        var dir=Directory.CreateTempSubdirectory("LocDex-update-cards-");
        try{
            var path=Path.Combine(dir.FullName,"workspace.json");
            File.WriteAllText(path,"""{"Projects":[],"Chats":[],"CheckGitHub":false,"CheckUpdates":false}""");
            var shell=new Shell(path){
                Opacity=0,ShowActivated=false,ShowInTaskbar=false,desktop=new TestDesktop()
            };
            static void Check(bool ok,string label){
                if(!ok)throw new Exception(label);
                Console.WriteLine("PASS "+label);
            }
            static Button Action(UpdateCard card,string label)=>Nodes<Button>(card).Single(b=>
                Equals(b.Content,label) || AutomationProperties.GetName(b)==label);
            static void Press(Button target)=>target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            static bool Contains(UpdateCard card,string phrase)=>Nodes<TextBlock>(card).Any(b=>
                new System.Windows.Documents.TextRange(b.ContentStart,b.ContentEnd).Text.Contains(phrase));
            const string notes="## Changes\n- **List** 750 entries\n- Same-window controls\n- [Read me](https://example.invalid)\n- Reminders\n- Fifth highlight";
            static JsonElement Metadata(string tag,string hash,long size)=>JsonSerializer.SerializeToElement(new{
                tag_name=tag,body=notes,assets=new[]{new{name=Releases.Setup,digest="sha256:"+hash,size}}
            });
            shell.Loaded+=async (_,_)=>{
                try{
                    string digest=new('a',64);
                    string stamp="v"+(RunningVersion.Major+1)+".2.3";
                    var offer=GitHubOffer(Metadata(stamp,digest,1024))!;
                    Check(GitHubOffer(Metadata("v"+RunningVersion,digest,1024))==null,"Current version is not offered");
                    foreach(var invalid in new[]{Metadata(stamp,"abc",5),Metadata(stamp,new string('z',64),3),
                        Metadata(stamp,digest,0),Metadata(stamp,digest,1073741825),Metadata("v1.2.3/other",digest,4)}){
                        try{GitHubOffer(invalid);throw new Exception("Invalid release accepted");}catch(InvalidDataException){}
                    }
                    Check(offer.Tag==stamp && offer.Digest==digest,"Validate tag, size and complete SHA-256 before showing Update");
                    var feed=new ReleaseFeed(Metadata(stamp,digest,1024));
                    using var client=new HttpClient(feed);
                    await shell.CheckGitHubAtStartup(client);
                    await shell.CheckGitHubAtStartup(client);
                    Check(feed.Requests==1 && shell.gitHubCard!=null,"One startup check even after repeated loads with an old disabled preference");
                    var card=shell.gitHubCard!;
                    await shell.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    shell.UpdateLayout();
                    Check(card.ActualWidth>300 && card.ActualHeight>100,
                          $"Nonmodal card at {card.ActualWidth} × {card.ActualHeight}");
                    Check(Contains(card,stamp) && Contains(card,"v"+RunningVersion.ToString(3)),"Current and new versions");
                    Check(Contains(card,"List 750") && Contains(card,"+1 more") && !Contains(card,"https://"),
                          "Inert notes and summary");
                    Press(Action(card,"Show release notes"));
                    Check(Contains(card,"Fifth highlight"),"Show full release notes");
                    Press(Action(card,"Hide release notes"));
                    Press(Action(card,"Remind me later"));
                    await shell.CheckGitHubAtStartup(client);
                    Check(feed.Requests==1 && shell.gitHubCard==card,"Repeated loads leave the snoozed update alone");
                    Check(card.Visibility==Visibility.Collapsed,"Snooze hides the card");
                    card.Remind();
                    Check(feed.Requests==1 && card.Visibility==Visibility.Visible,"Reminder restores the card without contacting GitHub");
                    shell.ShowUpdate(offer);
                    card=shell.gitHubCard!;
                    shell.ShowUpdate(new(offer.Version,Folder:dir.FullName));
                    shell.Width=600;
                    shell.Height=460;
                    shell.UpdateLayout();
                    Check(shell.updateStack!.Children.Count==2 && card.ActualWidth<=shell.Root.ActualWidth &&
                        Action(shell.localCard!,"Open folder").IsEnabled,"One card per source, stacked at minimum window size");
                    var task=card.Act(async (_,progress,ct)=>{
                        progress.Report(37);
                        await Task.Delay(Timeout.Infinite,ct);
                        return dir.FullName;
                    });
                    await shell.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Background);
                    Check(card.Downloading && Contains(card,"37%"),"Download progress without a network request");
                    Press(Action(card,"Cancel"));
                    await task;
                    Check(!card.Downloading && Action(card,"Retry").IsEnabled,"Cancellation offers retry");
                    await card.Act((_,_,_)=>throw new InvalidDataException());
                    Check(Contains(card,"verification failed") && Action(card,"Retry").IsEnabled,"Verification error stays visible");
                    await card.Act((_,_,_)=>Task.FromResult(dir.FullName));
                    Check(Action(card,"Open folder").IsEnabled,"Verified download waits for user action");
                    Press(Action(card,"Open folder"));
                    Check(Contains(card,"changed or is missing"),"A missing installer cannot be opened");
                    Press(Action(card,"Dismiss update"));
                    Press(Action(shell.localCard!,"Dismiss update"));
                    Check(shell.updateStack.Children.Count==0,"Dismiss removes both cards");
                    await shell.CheckGitHubAtStartup(client);
                    Check(feed.Requests==1 && shell.gitHubCard==null,"Dismissal lasts until a manual check or restart");
                    await shell.CheckGitHub(false,client);
                    Check(feed.Requests==2 && shell.gitHubCard!=null,"Manual check can reopen a dismissed update");
                    shell.gitHubCard!.Dismiss();
                    var newer="v"+(RunningVersion.Major+1)+".2.4";
                    feed.Response=Metadata(newer,digest,2048);
                    await shell.CheckGitHubAtStartup(client);
                    Check(feed.Requests==2 && shell.gitHubCard==null,"Reloading the window does not check for another release");
                    await shell.CheckGitHub(false,client);
                    Check(feed.Requests==3 && shell.gitHubCard!=null && Contains(shell.gitHubCard,newer),"A manual check discovers a newer release during an open session");
                    shell.gitHubCard!.Dismiss();
                    if(Environment.GetCommandLineArgs().Contains("--preview-card")){
                        shell.Width=1050;
                        shell.Height=740;
                        shell.ShowUpdate(offer with{Version=new(RunningVersion.Major,RunningVersion.Minor,RunningVersion.Build+1,0),
                            Bytes=183334107,Body="""
                            - List up to 750 files at once and continue from the next entry in larger folders.
                            - Use one Computer Use approval for the whole request.
                            - Inspect a button, take a screenshot and use the same button in one task.
                            - Read release notes and track verified downloads inside LocDex.
                            """});
                        shell.UpdateLayout();
                        var view=shell.gitHubCard!;
                        var drawing=new DrawingVisual();
                        var w=(int)Math.Ceiling(view.ActualWidth)+32;
                        var h=(int)Math.Ceiling(view.ActualHeight)+32;
                        using(var dc=drawing.RenderOpen()){
                            dc.DrawRectangle(Paint("#181818"),null,new Rect(0,0,w,h));
                            dc.DrawRectangle(new VisualBrush(view),null,new Rect(16,16,view.ActualWidth,view.ActualHeight));
                        }
                        var shot=new RenderTargetBitmap(w*2,h*2,192,192,PixelFormats.Pbgra32);
                        shot.Render(drawing);
                        var png=new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(shot));
                        using var output=File.Create(Path.Combine(AppContext.BaseDirectory,"update-card-preview.png"));
                        png.Save(output);
                    }
                    app.Shutdown(0);
                }catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}
            };
            return app.Run(shell);
        }finally{dir.Delete(true);}
    }
}
#endif
