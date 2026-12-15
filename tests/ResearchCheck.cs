#if FLOW_TEST
using System.IO;
using System.Windows;
using System.Text.Json;
namespace LocDex;

public partial class Shell
{
    static int ResearchCheck(Application app)
    {
        var dir=Directory.CreateTempSubdirectory("LocDex-webcheck-");
        var env=new TestDesktop {yes=true};
        var s=new Shell(Path.Combine(dir.FullName,"state.json")){ShowActivated=false,ShowInTaskbar=false,desktop=env};
        s.Loaded+=async (_,_)=>{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(125));
            var ct=timeout.Token;
            void Check(bool ok,string name)
            {
                if(!ok)throw new Exception(name);
                Console.WriteLine("PASS "+name);
            }
            try
            {
                s.library.Projects.Add(dir.FullName);
                s.New(dir.FullName);
                var code=s.ToolsFor(s.Current,ct)!;
                async Task Computer(ProjectTools tools)=>await tools.Execute("computer_use","{\"action\":\"list_windows\"}",ct);
                int initial=env.approvals;
                await Computer(code);await Computer(code);
                Check(!code.Blocked && env.approvals==initial+1,"One desktop grant");
                await Computer(s.ToolsFor(s.Current,ct)!);
                Check(env.approvals==initial+2,"New reply requests new approval");
                s.Start(true);
                Check(s.ToolsFor(s.Current,ct)==null,"Research disabled");
                s.library.AllowResearchRequests=true;
                s.library.LongResearch="Show tabs";
                var chat=s.ToolsFor(s.Current,ct)!;
                Check(chat.ResearchOnly && chat.AvailableTools.Length==3,"General chat exposes only web tools");
                await chat.Execute("run_command","{}",ct);
                Check(chat.Blocked,"No shell tool in general chat");
                var n=s.Pane.Items.Count;
                var value=await chat.Execute("fetch_url","{\"url\":\"https://example.com/\"}",ct);
                Check(value.Contains("Example Domain") && s.Pane.Items.Count==n,"Quick read without tab");
                var rows=await chat.Execute("web_search","{\"query\":\"London museums\"}",ct);
                Check(s.Pane.Items.Count==n+1 && s.TabPage.Content==s.research,"One visible follow-up tab");
                Check(rows.Contains("https://") && chat.Sources.Count>1,"Web search and sources");
                var images=await chat.Execute("image_search","{\"query\":\"London\"}",ct);
                Check(images.Contains("https://"),"Image search");
                s.EndResearch();
                Check(s.Pane.Items.Count==n && s.research==null,"Temporary tab cleanup");
                s.library.LongResearch="Background";
                await s.Browse(s.Current,"fetch_url","https://example.com/",ct);
                s.research!.InstallTestPage();
                await s.Browse(s.Current,"fetch_url","https://example.com/",ct);
                Check(s.Pane.Items.Count==n && !s.Pane.Visible,"Long background research without a tab");
                var gated=s.Browse(s.Current,"fetch_url","https://fixture.invalid/",ct);
                for(int i=0;i<60&&!gated.IsCompleted&&s.researchPage==null;i++)await Task.Delay(100,ct);
                Check(!gated.IsCompleted && s.Pane.Visible && s.TabPage.Content==s.research,"Approval handoff pauses and opens live tab");
                await s.research.TestResume();
                Check((await gated).Text.Contains("Accepted fixture"),"Resume returns only resulting text");
                s.EndResearch();
                Check(s.Pane.Items.Count==n && !s.Pane.Visible,"Restored tab state after handoff");
                s.library.LongResearch="Ask";
                var model=await Basalt.Health(ct);
                var lookup=s.ToolsFor(s.Current,ct)!;
                var reply=new System.Text.StringBuilder();
                await Task.Run(()=>Basalt.Chat(model.Name,[new Turn("Use fetch_url to read https://example.com/ and report the page title. Do not search.",[])],
                    "",false,t=>reply.Append(t),ct,tools:lookup));
                Check(lookup.Sources.Any(a=>a.Url=="https://example.com/") && reply.ToString().Contains("Example Domain"),"Live general chat read and source");
                s.EndResearch();
                Check(!ResearchView.Allowed(new Uri("http://localhost/")) && !ResearchView.Allowed(new Uri("https://127.0.0.1/")),"Reject local targets");
                app.Shutdown(0);
            }
            catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}
        };
        return app.Run(s);
    }
}
#endif
