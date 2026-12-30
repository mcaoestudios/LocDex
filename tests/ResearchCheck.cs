#if FLOW_TEST
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Text.Json;
namespace LocDex;

public partial class Shell
{
    sealed class LookupServer(bool handoff=false):HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.RequestUri!.AbsolutePath=="/health")return new(HttpStatusCode.OK){
                Content=new StringContent("""{"service":"basalt","status":"ok","loaded":true,"model":"Fixture","max_context":32768}""")};
            if(request.RequestUri.AbsolutePath!="/v1/chat/completions")throw new Exception("Unexpected endpoint");
            using var packet=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var history=packet.RootElement.GetProperty("messages");
            if(history[0].GetProperty("role").GetString()!="system" ||
                !history[0].GetProperty("content").GetString()!.Contains(FormattableString.Invariant($"{DateTime.Today:yyyy-MM-dd}")))
                throw new Exception("Missing current local date");
            bool final=handoff && Calls==2;
            if(final){
                if(packet.RootElement.TryGetProperty("tools",out var offered) && offered.EnumerateArray().Any(t=>ProjectTools.WebTool(t.GetProperty("function").GetProperty("name").GetString())) ||
                    !history.EnumerateArray().Any(m=>m.TryGetProperty("content",out var c) && c.ToString().Contains("Public fixture page")) ||
                    !history.EnumerateArray().Any(m=>m.TryGetProperty("content",out var c) && c.ToString().Contains("ended web research")))
                    throw new Exception("Lost earlier page, missing closure or tools still offered");
            }else{
                var names=packet.RootElement.GetProperty("tools").EnumerateArray().Select(x=>x.GetProperty("function").GetProperty("name").GetString()).ToArray();
                if(names.Count(ProjectTools.WebTool)!=3 || !names.Contains("read_file") || !names.Contains("write_file"))
                    throw new Exception("Code chat did not offer both web and file tools.");
            }
            string data;
            if(++Calls<=(handoff?2:3)){
                var url=handoff?(Calls==1?"https://fixture.invalid/read/1":"https://fixture.invalid/"):"https://www.reddit.com/r/LocalLLaMA/comments/"+Calls;
                bool search=!handoff && Calls==1;
                var call=new {index=0,id="lookup"+Calls,function=new {
                    name=search?"web_search":"fetch_url",
                    arguments=search?"""{"query":"site:reddit.com basalt update"}""":JsonSerializer.Serialize(new {url})}};
                data=JsonSerializer.Serialize(new {choices=new[]{new {finish_reason="tool_calls",delta=new {tool_calls=new[]{call}}}}});
            }else data=handoff?"""{"choices":[{"finish_reason":"stop","delta":{"content":"Read one source"}}]}""":
                """{"choices":[{"finish_reason":"stop","delta":{"content":"Checked both pages"}}]}""";
            return new(HttpStatusCode.OK){Content=new StringContent("data: "+data+"\n\ndata: [DONE]\n\n")};
        }
    }

    static int ResearchPermissionCheck(Application app)
    {
        var dir=Directory.CreateTempSubdirectory("LocDex-research-permissions-");
        var env=new TestDesktop{yes=true,ignoreInstructionApprovals=true};
        var s=new Shell(Path.Combine(dir.FullName,"state.json")){ShowActivated=false,ShowInTaskbar=false,Opacity=0,desktop=env};
        s.Loaded+=async (_,_)=>{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var ct=timeout.Token;
            void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
            try{
                const string prompt="check what r/localllm on reddit are saying about basalt latest update";
                const string url="""{"url":"https://example.com/a"}""";
                const string shell="""{"command":"Write-Output fixture","unrestricted":true,"reason":"fixture"}""";
                Check(!ResearchRequest.IsLookup("How do I design a website?") && !ResearchRequest.IsLookup("Check my local files and research online") &&
                    !ResearchRequest.IsLookup("Check the arithmetic. This doesn’t need web search.") &&
                    !ResearchRequest.IsLookup("Read both files. I don't need web search.") &&
                    ResearchRequest.IsLookup("What are people saying on Reddit about the latest build?"),"Distinguish lookup, general question and local work");
                s.library.Projects.Add(dir.FullName);
                s.New(dir.FullName);
                s.Current.Turns.Add(new(prompt,[]));
                s.library.AllowAutomationRequests=true;
                s.UpdateMode();
                var off=s.ToolsFor(s.Current,ct)!;
                await off.Execute("fetch_url",url,ct);
                Check(Equals(s.WebButton.Content,"Web · Off") && off.Blocked && off.AvailableTools.Length>0 &&
                    off.AvailableTools.All(tool=>!ProjectTools.WebTool(tool.GetProperty("function").GetProperty("name").GetString()!)) &&
                    env.approvals==0,"Web off blocks research and leaves local project tools available");
                s.library.AllowResearchRequests=true;
                s.UpdateMode();
                int pages=0;
                ProjectTools Tools(){
                    var tools=s.ToolsFor(s.Current,ct)!;
                    tools.Browser=(_,value,_)=>{
                        pages++;
                        return Task.FromResult(new WebResult("Fixture text",[new("Fixture",value)]));
                    };
                    return tools;
                }
                var lookup=Tools();
                var server=new LookupServer();
                Basalt.FollowFixture(server);
                var text=new System.Text.StringBuilder();
                await Task.Run(()=>Basalt.Chat("Fixture",s.Current.Turns.ToArray(),"",false,piece=>text.Append(piece),ct,tools:lookup));
                Console.WriteLine($"Fixture lookup: requests={server.Calls}, pages={pages}, approvals={env.approvals}, tabs={env.tabChoices}, reply={text}, blocked={lookup.Blocked}");
                Check(!lookup.ResearchOnly && Equals(s.WebButton.Content,"Web · Ask") && server.Calls==4 && pages==3 &&
                    env.approvals==1 && env.tabChoices==1 && text.ToString()=="Checked both pages","Reddit search and two follow-up pages use one approval through the model loop");
                Check(lookup.Events[0].StartsWith("Searched") && lookup.Events.Skip(1).All(e=>e.StartsWith("Read")),"Activity reports successful actions instead of repeated approval labels");
                lookup.Steer("Read https://example.com/a instead");
                env.yes=false;
                await lookup.Execute("fetch_url",url,ct);
                Check(lookup.Blocked && env.approvals==2 && pages==3,"Steering revokes approval and denial prevents navigation");
                env.researchDecision=new(ResearchScope.Once);
                var next=Tools();
                await next.Execute("fetch_url",url,ct);
                await next.Execute("image_search","""{"query":"fixture"}""",ct);
                Check(env.approvals==4 && pages==5 && env.tabChoices==3,"Allow once asks again without another tab choice");
                env.researchDecision=new(ResearchScope.Reply);
                s.Start(true);
                var general=Tools();
                await general.Execute("fetch_url",url,ct);
                await general.Execute("fetch_url",url,ct);
                Check(env.approvals==5 && pages==7,"Chat also scopes approval to one reply");
                s.library.AllowResearchRequests=false;
                await general.Execute("fetch_url",url,ct);
                Check(general.Blocked && pages==7,"Disabling research revokes an active grant");
                s.library.AllowResearchRequests=true;
                s.New(dir.FullName);
                s.Current.Turns.Add(new("Check https://example.com and run the project tests",[]));
                var mixed=Tools();
                await mixed.Execute("fetch_url",url,ct);
                env.yes=false;
                await mixed.Execute("run_command",shell,ct);
                Check(!mixed.ResearchOnly && mixed.Blocked && env.approvals==7,"Project command still requires its own permission");
                using var cancelled=new CancellationTokenSource();
                cancelled.Cancel();
                try{await mixed.Execute("fetch_url",url,cancelled.Token);throw new Exception("Ignored cancellation");}
                catch(OperationCanceledException){Check(pages==8,"Cancellation stops follow-up requests");}
                void WebChoice(string label){
                    s.WebButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var surface=s.flyout!.Child;
                    surface.UpdateLayout();
                    var item=Nodes<Button>(surface).Single(b=>Nodes<TextBlock>(b).Any(t=>t.Text==label));
                    if(!item.IsEnabled)throw new Exception("Web option disabled · "+label);
                    item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                var saved=s.Current;
                s.library.Chats.Add(saved);
                WebChoice("Allow for this chat");
                var reopened=JsonSerializer.Deserialize<Library>(File.ReadAllText(s.storage))!;
                Check(Equals(s.WebButton.Content,"Web · Allowed") && reopened.Chats.Single(c=>c.MemoryId==saved.MemoryId).AllowWebForChat,
                    "Web dropdown saves the grant only on the selected chat");
                var allowed=Tools();
                env.researchDecision=new(ResearchScope.Deny);
                await allowed.Execute("web_search","""{"query":"fixture"}""",ct);
                allowed.Steer("Read https://example.com instead");
                await allowed.Execute("fetch_url",url,ct);
                await Tools().Execute("image_search","""{"query":"fixture"}""",ct);
                Check(pages==11 && env.approvals==7,"Web, pages, image search, steering and another reply without prompts");
                await Tools().Execute("run_command",shell,ct);
                Check(env.approvals==8,"Saved web grant never approves commands");
                s.BranchChat(saved,1);
                await Tools().Execute("fetch_url",url,ct);
                Check(!s.Current.AllowWebForChat && env.approvals==9 && pages==11,"Branches do not inherit permission");
                s.Open(saved);
                await Tools().Execute("fetch_url",url,ct);
                Check(env.approvals==9 && pages==12,"Grant survives switching away and back");
                WebChoice("Ask for approval");
                await allowed.Execute("fetch_url",url,ct);
                Check(allowed.Blocked && env.approvals==10 && pages==12 && !saved.AllowWebForChat,"Revoke within an existing reply");
                WebChoice("Allow for this chat");
                s.Start(true);
                Check(!s.Current.AllowWebForChat && Equals(s.WebButton.Content,"Web · Ask"),"Fresh chat starts independently");
                WebChoice("Allow for this chat");
                var grantedChat=Tools();
                await grantedChat.Execute("fetch_url",url,ct);
                Check(env.approvals==10 && pages==13,"Chat mode supports prompt-free web permission");
                s.ToggleWebResearch();
                s.ToggleWebResearch();
                await grantedChat.Execute("fetch_url",url,ct);
                Check(!s.Current.AllowWebForChat && !saved.AllowWebForChat && grantedChat.Blocked && env.approvals==11,"Turning research off clears grants across chats");
                foreach(bool show in new[]{false,true}){
                    env.researchDecision=new(ResearchScope.Reply,show);
                    int before=env.approvals;
                    s.researchChat=s.Current;
                    s.research=new ResearchView{Visibility=Visibility.Hidden,ShowPage=s.ShowResearch};
                    s.Root.Children.Add(s.research);
                    await s.research.PrepareTestPage(ct);
                    var browser=s.ToolsFor(s.Current,ct)!;
                    for(int i=0;i<2;i++){
                        var page=await browser.Execute("fetch_url",JsonSerializer.Serialize(new{url="https://fixture.invalid/read/"+i}),ct);
                        Check(page.Contains("Public fixture page") && (s.researchPage!=null)==(show && i==1),"WebView2 reads page "+i+" with follow-up tabs "+show);
                    }
                    Check(env.approvals==before+1 && browser.Sources.Count==2,"One approval covers both WebView2 sources");
                    s.EndResearch();
                }
                WebChoice("Allow for this chat");
                s.researchChat=s.Current;
                s.research=new ResearchView{Visibility=Visibility.Hidden,ShowPage=s.ShowResearch};
                s.Root.Children.Add(s.research);
                await s.research.PrepareTestPage(ct);
                var silent=s.ToolsFor(s.Current,ct)!;
                int approvalsBefore=env.approvals;
                for(int i=0;i<2;i++)await silent.Execute("fetch_url",JsonSerializer.Serialize(new{url="https://fixture.invalid/read/"+i}),ct);
                Check(env.approvals==approvalsBefore && s.researchPage==null && silent.Sources.Count==2,"Chat grant skips approval and longer research prompts in WebView2");
                s.EndResearch();
                s.useBasalt=true;
                s.selected="Fixture";
                s.library.PauseSharedRecall=true;
                foreach(string action in new[]{"Answer with what you have","Close tab","Stop"}){
                    s.New(dir.FullName);
                    var chat=s.Current;
                    chat.Turns.Add(new(prompt,[]));
                    chat.Turns.Add(new("Looking for information.",[],Model:"Fixture"));
                    chat.Turns.Add(new("no youre trying old reddit",[]));
                    var gate=new LookupServer(true);
                    Basalt.FollowFixture(gate);
                    s.researchChat=chat;
                    s.research=new ResearchView{Visibility=Visibility.Hidden,ShowPage=s.ShowResearch,Waiting=b=>s.ResearchWaiting(chat,b)};
                    s.Root.Children.Add(s.research);
                    await s.research.PrepareTestPage(ct);
                    int before=env.approvals;
                    var running=s.Generate(chat.Turns);
                    while(!running.IsCompleted && s.research?.IsWaiting!=true)await Task.Delay(25,ct);
                    if(s.Active(chat.Turns) is not {} active)throw new Exception("No waiting job "+s.failures.GetValueOrDefault(chat.Turns));
                    Check(active.Status=="Waiting for website" && s.Pane.Visible && env.approvals==before+1,"Website wait visible after one grant · "+action);
                    if(action=="Close tab")s.CloseContent(s.Pane.Index);
                    else if(action=="Stop")active.Stop();
                    else{
                        s.HideContentClick(s,new());
                        var buttons=Nodes<Button>(active.Work!).ToArray();
                        buttons.Single(b=>Equals(b.Content,"Show website")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(s.Pane.Visible,"Reopen a hidden website from the chat");
                        buttons.Single(b=>Equals(b.Content,action)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    await running.WaitAsync(ct);
                    Console.WriteLine($"Handoff fixture: calls={gate.Calls}, failed={s.failures.ContainsKey(chat.Turns)}, sources={chat.Turns.Last().Work?.Sources?.Length}, researchOpen={s.research!=null}, reply={chat.Turns.Last().Text}");
                    if(action=="Stop")
                        Check(s.failures[chat.Turns]=="Generation stopped." && gate.Calls==2 &&
                            s.Messages.Children.OfType<WorkPanel>().Any(w=>!w.Expanded),"Explicit Stop cancels with quiet, collapsed history");
                    else Check(gate.Calls==3 && !s.failures.ContainsKey(chat.Turns) && chat.Turns.Last().Text=="Read one source" &&
                        chat.Turns.Last().Work!.Sources!.Length==1 && s.research==null,"Finish from the first source without another browser request · "+action);
                }
                var actual=new DesktopActions();
                foreach(var choice in new[]{"Deny","Allow once","Allow for this reply"}){
                    var click=s.Dispatcher.InvokeAsync(()=>{
                        var w=s.pendingReview??throw new Exception("Missing approval");
                        if(w.Title!="Allow web research?")throw new Exception(w.Title);
                        Nodes<CheckBox>(w).Single(b=>Equals(b.Content,"Show follow-up pages in tabs")).IsChecked=true;
                        Nodes<Button>(w).Single(b=>Equals(b.Content,choice)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    var decision=actual.ApproveResearch(s,"Web search · fixture",ct,true);
                    await click;
                    Check(decision.Scope==(choice=="Deny"?ResearchScope.Deny:choice=="Allow once"?ResearchScope.Once:ResearchScope.Reply) &&
                        (decision.Scope==ResearchScope.Deny || decision.ShowTabs),"Real approval dialog · "+choice);
                }
                app.Shutdown(0);
            }catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
        };
        try{return app.Run(s);}
        finally{dir.Delete(true);}
    }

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
