#if FLOW_TEST
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LocDex;

internal static partial class Basalt
{
    internal static void FollowFixture(HttpMessageHandler handler,bool stubTaskAudit=true)
        =>http=new HttpClient(stubTaskAudit?new TaskAuditFixture(handler):handler){BaseAddress=new("http://127.0.0.1/")};

    sealed class TaskAuditFixture(HttpMessageHandler handler):DelegatingHandler(handler)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri?.AbsolutePath=="/v1/chat/completions" && request.Content!=null)
            {
                using var packet=JsonDocument.Parse(await request.Content.ReadAsStringAsync(token));
                var content=packet.RootElement.GetProperty("messages")[0].GetProperty("content");
                if(content.ValueKind==JsonValueKind.String && content.ValueEquals(AuditGuidance))
                {
                    string data=packet.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()??"{}";
                    using var auditInput=JsonDocument.Parse(data);
                    string existing=auditInput.RootElement.GetProperty("existing").GetString()??"";
                    string draft=auditInput.RootElement.GetProperty("draft").GetString()??"";
                    var checks=System.Text.RegularExpressions.Regex.Matches(existing,@"#(\d+) \((?:open|blocked)\)")
                        .Select(match=>new{id=int.Parse(match.Groups[1].Value),status="done",evidence="answer: "+draft}).ToArray();
                    string audit=JsonSerializer.Serialize(new{newTasks=Array.Empty<object>(),checks});
                    string chunk=JsonSerializer.Serialize(new {choices=new[]{new {finish_reason="stop",delta=new {content=audit}}}});
                    return new(HttpStatusCode.OK){Content=new StringContent("data: "+chunk+"\n\ndata: [DONE]\n\n")};
                }
            }
            return await base.SendAsync(request,token);
        }
    }
}

public partial class Shell
{
    // Deliver one SSE delta and hold the rest until the test releases or interrupts the stream.
    sealed class ReplyStream(string request):MemoryStream
    {
        public readonly string Request=request;
        public readonly TaskCompletionSource Finish=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile bool Interrupted;
        int chunk;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default){
            if(chunk>1)return 0;
            if(chunk==1){
                try{await Finish.Task.WaitAsync(ct);}
                catch(OperationCanceledException){Interrupted=true;throw;}
            }
            string line=chunk++==0?"data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n\n":
                "data: {\"choices\":[{\"delta\":{\"content\":\" answer\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";
            return Encoding.UTF8.GetBytes(line,buffer.Span);
        }
    }
    sealed class FollowServer:HttpMessageHandler
    {
        public readonly ConcurrentQueue<ReplyStream> Calls=new();
        public bool RequestTool;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            if(request.RequestUri!.AbsolutePath=="/health")return new(HttpStatusCode.OK){
                Content=new StringContent("""{"service":"basalt","status":"ok","loaded":true,"model":"Fixture","max_context":32768}""")};
            if(request.RequestUri.AbsolutePath!="/v1/chat/completions")throw new InvalidOperationException("Unexpected request");
            if(RequestTool){
                RequestTool=false;
                var call=new{index=0,id="fixture1",function=new{name="consult_agent",arguments=JsonSerializer.Serialize(new{task="check"})}};
                string data=JsonSerializer.Serialize(new{choices=new[]{new{finish_reason="tool_calls",delta=new{tool_calls=new[]{call}}}}});
                return new(HttpStatusCode.OK){Content=new StringContent("data: "+data+"\n\ndata: [DONE]\n\n")};
            }
            var response=new ReplyStream(await request.Content!.ReadAsStringAsync(token));
            Calls.Enqueue(response);
            return new(HttpStatusCode.OK){Content=new StreamContent(response)};
        }
    }
    static int CheckFollowUps(Application app){
        var temp=Directory.CreateTempSubdirectory("LocDex-follow-");
        var window=new Shell(Path.Combine(temp.FullName,"workspace.json")){
            desktop=new TestDesktop{yes=true},Opacity=0,ShowInTaskbar=false,ShowActivated=false,useBasalt=true,selected="Fixture"};
        window.Loaded+=async (_,_)=>{
            try{await window.FollowTest();app.Shutdown(0);}
            catch(Exception ex){
                Console.WriteLine(ex);
                foreach(var error in window.failures.Values)Console.WriteLine(error);
                window.CancelAll();
                app.Shutdown(1);
            }
        };
        try{return app.Run(window);}
        finally{temp.Delete(true);}
    }

    async Task FollowTest(){
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(22));
        var server=new FollowServer();
        Basalt.FollowFixture(server);
        library.PauseSharedRecall=true;
        void Check(bool passed,string name){
            if(!passed)throw new Exception(name);
            Console.WriteLine("PASS "+name);
        }
        async Task Until(Func<bool> ready){
            try{while(!ready())await Task.Delay(20,limit.Token);}
            catch(OperationCanceledException){
                Console.WriteLine($"Fixture timeout: requests={server.Calls.Count}, active={jobs.Count}, recent={string.Join(",",recentJobs.Take(3).Select(j=>j.Status))}");
                foreach(var job in jobs.Values.Concat(recentJobs.Take(2)))Console.WriteLine($"Fixture job {job.Status}: {string.Join(" | ",job.Activity.TakeLast(3))}");
                throw;
            }
        }
        Button Get(DependencyObject root,string name)=>Nodes<Button>(root).FirstOrDefault(b=>
            Equals(b.ToolTip,name) || Equals(b.Content,name) || Nodes<TextBlock>(b).Any(t=>t.Text==name))
            ??throw new InvalidOperationException("Missing "+name);
        void Click(Button b){
            if(!b.IsEnabled || !b.IsVisible)throw new Exception("Unavailable "+b.ToolTip);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UpdateLayout();
        }
        void Choose(string name){
            if(flyout?.IsOpen!=true)throw new Exception("Missing choice for "+name);
            flyout.Child.UpdateLayout();
            Click(Get(flyout.Child,name));
        }
        void PressEnter(TextBox box)=>box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(box),0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        async Task<ReplyStream> Call(int index,List<Turn> turns){
            try{await Until(()=>server.Calls.Count>index && Active(turns)?.Reply.Text=="partial");}
            catch(OperationCanceledException){
                Console.WriteLine($"Fixture wait {index}: requests={server.Calls.Count}, active={Active(turns)?.Status??"none"}, reply={Active(turns)?.Reply.Text??"none"}");
                if(failures.TryGetValue(turns,out var failure))Console.WriteLine("Fixture failure: "+failure);
                throw;
            }
            return server.Calls.ElementAt(index);
        }
        Start(true);
        var chat=Current;
        Prompt.Text="Original task";
        Click(Send);
        var first=await Call(0,chat.Turns);
        var job=Active(chat.Turns)!;
        Check(SendGlyph.Text=="\uE71A","Stop while streaming");
        PressEnter(Prompt);
        Check(!job.Stopped && flyout?.IsOpen!=true,"Empty Enter cannot stop a reply");
        Prompt.Text="A";
        Check(SendGlyph.Text=="\uE74A","First character switches Stop to Send");
        Prompt.Clear();
        Check(SendGlyph.Text=="\uE71A","Clearing draft restores Stop");
        Prompt.Text="Later first";
        PressEnter(Prompt);
        Choose("Cancel");
        Check(Prompt.Text=="Later first" && !job.Stopped && chat.FollowUps.Count==0,"Enter opens choice and cancel keeps draft");
        Click(Send);
        Choose("Queue");
        Check(chat.FollowUps.Single().Text=="Later first" && SendGlyph.Text=="\uE71A" && Prompt.Text.Length==0 &&
            server.Calls.Count==1 && !first.Interrupted,"Click Queue restores Stop and waits");
        Prompt.Text="Later second";
        PressEnter(Prompt);
        Choose("Queue");
        Click(Get(QueuedMessages,"Queued message options"));
        Choose("Move down");
        Check(chat.FollowUps[0].Text=="Later second","Queue order changes");
        _=Dispatcher.BeginInvoke(new Action(()=>{
            var modal=OwnedWindows.OfType<Window>().Single(w=>w.Title=="Edit queued message");
            Nodes<TextBox>(modal).Single().Text="Edited follow-up";
            Click(Get(modal,"Save"));
        }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Click(Get(QueuedMessages,"Queued message options"));
        Choose("Edit message");
        Check(chat.FollowUps[0].Text=="Edited follow-up","Editor changes queued text");
        Prompt.Text="Change direction";
        PressEnter(Prompt);
        Choose("Steer");
        var replacement=await Call(1,chat.Turns);
        Check(first.Interrupted && Active(chat.Turns)==job && SendGlyph.Text=="\uE71A" && !job.Stopped &&
            replacement.Request.Contains("Original task") && replacement.Request.Contains("partial") &&
            replacement.Request.Contains("Change direction") && !replacement.Request.Contains("Later first"),
            "Steer interrupts one HTTP stream, keeps context and restores Stop");
        var restored=JsonSerializer.Deserialize<Library>(File.ReadAllText(storage))!.Chats.First();
        Check(restored.QueuePaused && restored.FollowUps.Count==2,"Restart requires manual queue resume");
        Prompt.Text="Unsent draft";
        Start(true);
        Prompt.Text="Other chat";
        replacement.Finish.SetResult();
        var next=await Call(2,chat.Turns);
        Check(next.Request.Contains("Edited follow-up") && !next.Request.Contains("Later first") &&
            Current!=chat && Prompt.Text=="Other chat","Background queue sends in order in original chat only");
        Open(chat);
        Check(Prompt.Text=="Unsent draft","Draft survives background dispatch");
        Prompt.Clear();
        Click(Send);
        await Until(()=>Active(chat.Turns)==null);
        Check(chat.QueuePaused && chat.FollowUps.Count==1 && server.Calls.Count==3,"Stop pauses remaining messages");
        Click(Get(QueuedMessages,"Resume"));
        var resumed=await Call(3,chat.Turns);
        Check(resumed.Request.Contains("Later first") && chat.FollowUps.Count==0,"Resume sends next message once");
        var file=Path.Combine(Path.GetDirectoryName(storage)!,"example.txt");
        File.WriteAllText(file,"attachment fixture");
        pending.Add(file);
        RefreshFiles();
        Click(Send);
        Choose("Queue");
        await Until(()=>chat.FollowUps.Count==1);
        File.Delete(file);
        Click(Get(QueuedMessages,"Steer"));
        var attached=await Call(4,chat.Turns);
        Check(resumed.Interrupted && attached.Request.Contains("attachment fixture") && chat.FollowUps.Count==0,
            "Steer a queued attachment using its saved copy");
        Prompt.Text="Delete this";
        Click(Send);Choose("Queue");
        Click(Get(QueuedMessages,"Queued message options"));Choose("Delete message");
        Check(chat.FollowUps.Count==0,"Remove queued message");
        Prompt.Text="Still drafting";
        Click(Send);
        attached.Finish.SetResult();
        await Until(()=>Active(chat.Turns)==null);
        Check(flyout?.IsOpen!=true && Prompt.Text=="Still drafting" && chat.Turns.Last().Text=="partial answer" &&
            server.Calls.Count==5,"Reply finishing during choice preserves draft");
        var pop=BuildChatWindow(chat);
        pop.ShowActivated=false;pop.ShowInTaskbar=false;pop.Opacity=0;pop.Show();
        var draft=Nodes<TextBox>(pop).Single(b=>Equals(b.ToolTip,"Message"));
        draft.Text="Pop-out prompt";
        Click(Get(pop,"Send"));
        var outside=await Call(5,chat.Turns);
        Check(Get(pop,"Stop").IsVisible,"Pop-out shows Stop");
        draft.Text="Pop-out follow-up";PressEnter(draft);Choose("Queue");
        Check(Get(pop,"Stop").IsVisible && chat.FollowUps.Count==1 && Prompt.Text=="Still drafting",
            "Pop-out queue shared with main composer without consuming its draft");
        outside.Finish.SetResult();
        var fromPop=await Call(6,chat.Turns);
        Check(fromPop.Request.Contains("Pop-out follow-up"),"Pop-out follow-up sent");
        fromPop.Finish.SetResult();
        await Until(()=>Active(chat.Turns)==null);
        pop.Close();popoutRefresh.Remove(chat);
        Click(TabSwitch);Click(Get(TabPage,"Side chat"));
        var side=Pane.Items[Pane.Index].SideChat;
        var sideBox=Nodes<TextBox>(TabPage).Single();
        sideBox.Text="Side task";PressEnter(sideBox);
        var sideRequest=await Call(7,side.Turns);
        sideBox.Text="Side instruction";Click(Get(TabPage,"Send to side chat"));Choose("Steer");
        var sideReplacement=await Call(8,side.Turns);
        Check(sideRequest.Interrupted && sideReplacement.Request.Contains("Side instruction") &&
            !sideReplacement.Request.Contains("Original task"),"Side chat steer stays separate");
        sideBox.Text="Side follow-up";PressEnter(sideBox);Choose("Queue");
        sideReplacement.Finish.SetResult();
        var sideNext=await Call(9,side.Turns);
        Check(sideNext.Request.Contains("Side follow-up") && Prompt.Text=="Still drafting","Side queue waits and leaves main chat alone");
        sideNext.Finish.SetResult();
        await Until(()=>Active(side.Turns)==null);
        server.RequestTool=true;
        var steering=new Steering();
        var toolStart=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var toolEnd=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int executions=0;
        string? reviewIntent=null;
        var tools=new ProjectTools(Path.GetDirectoryName(storage)!,"Check",r=>Task.FromResult(
            r.Description.StartsWith("Read applicable project instructions",StringComparison.Ordinal)?ProjectTools.Grant.Manual:ProjectTools.Grant.Denied)){
            OnSteer=text=>reviewIntent=text,
            Consult=async (_,_,ct)=>{executions++;toolStart.SetResult();await toolEnd.Task.WaitAsync(ct);return "result fixture";}
        };
        var work=Basalt.Chat("Fixture",[new("Check",[])],FileRoot,true,_=>{},limit.Token,tools:tools,steering:steering);
        await toolStart.Task.WaitAsync(limit.Token);
        steering.Offer(new("New guidance",[]));
        toolEnd.SetResult();
        await Until(()=>server.Calls.Count>10);
        var afterTool=server.Calls.ElementAt(10);
        afterTool.Finish.SetResult();
        await work;
        Check(executions==1 && afterTool.Request.Contains("result fixture") && afterTool.Request.Contains("New guidance")
            && reviewIntent=="New guidance","Steer during tool use keeps the result once and refreshes approval context");
        library.CtrlEnter=true;
        Check(AlternateModifiers==(ModifierKeys.Control|ModifierKeys.Shift),"Ctrl+Enter preference changes alternate");
        library.CtrlEnter=false;
        Check(AlternateModifiers==ModifierKeys.Control,"Default alternate is Ctrl+Enter");
    }
}
#endif
