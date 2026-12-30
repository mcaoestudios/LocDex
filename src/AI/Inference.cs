using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace LocDex;

public partial class Shell
{
    bool useBasalt,connecting,serverLoading;
    string[] models=[];
    string? selected;
    (Chat chat,string folder,string model)? queuedModel;
#if FLOW_TEST
    Func<string,Task<ModelState>>? testModelLoad;
    Func<Turn[],Action<string>,CancellationToken,Task<TokenStats?>>? testInference;
    bool? testDelegationAcceptance;
#endif
    string connection="Basalt offline";
    CancellationTokenSource? running;
    readonly Dictionary<List<Turn>,string> failures=[];

    static string Error(Exception e)=>e switch{
        InvalidDataException or EndOfStreamException=>e.Message,
        OperationCanceledException=>"Request timed out.",
        FileNotFoundException=>"An attachment is missing.",
        UnauthorizedAccessException=>"Windows denied access to a required file or folder. Review the selected project and its access permissions.",
        System.Text.Json.JsonException=>"The backend or a configured reader returned invalid JSON. Check its configuration and logs.",
        System.ComponentModel.Win32Exception error=>$"Windows could not start a required tool (error {error.NativeErrorCode}). Check its configured executable and installation.",
        IOException=>"A file or connection was interrupted. Check current files and backend availability before continuing; some actions may already have completed.",
        System.Net.Http.HttpRequestException {StatusCode:{} code}=>$"{Basalt.Engine} returned HTTP {(int)code}.",
        _=>$"Could not reach {Basalt.Engine} on {Basalt.Endpoint}. Open Models to set up or start AI."
    };

    internal static string StartupError(Exception ex)=>ex switch{
        InvalidDataException=>ex.Message,
        UnauthorizedAccessException or System.ComponentModel.Win32Exception {NativeErrorCode:5}=>"Windows denied access. Check file permissions for the installation and server profile, then choose them again in Models.",
        System.ComponentModel.Win32Exception e=>$"Windows could not launch {Basalt.Engine} (error {e.NativeErrorCode}). Check that the launcher runs on this PC and repair the installation.",
        OperationCanceledException=>"Startup timed out or was cancelled. Check the backend’s loading progress and memory use, then use Connection check in Models.",
        System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException=>"Unexpected server response. Check the selected backend, port and backend version in Models.",
        System.Net.Http.HttpRequestException e=>$"Could not read {Basalt.Engine} status or models on port {new Uri(Basalt.Endpoint).Port} {e.StatusCode}. Check the server log and use Connection check in Models.",
        _=>$"Startup failed ({ex.GetType().Name}). Verify the installation and server profile in Models → Configure."
    };

    async Task Connect(string? load=null,bool start=false,bool recovery=false)
    {
        if(connecting || stoppingEngine || installing || running!=null)return;
        if(!recovery)connectionRevision++;
        connecting=true;serverLoading=false;
        connection=start?$"Starting {Basalt.Engine}…":load==null?$"Checking {Basalt.Engine}…":"Loading "+load+"…";
        selected=null;
        bool healthy=false;
        DisplayModel();
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(start||load!=null?420:5));
            var ct=timeout.Token;
            if(load==null)await DiscoverUpdate();
            if(start)await StartEngine(ct);
            ModelState h;
#if FLOW_TEST
            if(load!=null && testModelLoad!=null)h=await testModelLoad(load);
            else
#endif
            {
                if(load!=null)await Basalt.Load(load,ct);
                h=await Basalt.Health(ct);
                healthy=true;
                runningEngines[Basalt.Engine]=Profile.Port;
                models=await Basalt.Models(ct);
            }
            ApplyCatalog(h,models);
        }
        catch(Exception ex){
            if(!healthy)runningEngines.Remove(Basalt.Engine);
            connection=start?StartupError(ex):Error(ex);models=[];
        }
        finally{connecting=false;DisplayModel();}
    }

    void ApplyCatalog(ModelState h,string[] ids){
        selected=null;
        models=ids;
        serverLoading=h.Loading;
        if(h.Loaded && models.Contains(h.Name))
        {
            selected=h.Name;
            connection=$"{selected} · {h.Context:N0} context"+(h.Images?" · Vision":"");
        }
        else connection=h.Loading?"Loading model · Refresh when ready":models.Length==0?"Server connected but no models were advertised. Configure a model in "+Basalt.Engine+" and refresh.":"Server connected. Select a model from the model menu.";
    }

    void DisplayModel()
    {
        string label=connecting?"Connecting…":queuedModel is {} q?"Next · "+q.model:selected??(EngineRunning?"Select model":Basalt.Engine+" offline");
        RefreshEngineControls();
        DisplayCatalog();
        ModelButton.Content=label+"  ⌄";
        ModelButton.ToolTip=ModelStatus;
        UpdateSend();
        if(useBasalt && !connecting)MetersForChat();
        if(inSettings && PageTitle.Text is "Models" or "System status")Page(PageTitle.Text);
    }
    string ModelStatus=>queuedModel is {} q?connection+"\nNext reply · "+q.model:connection;

    void ClearQueuedModel()
    {
        queuedModel=null;
        DisplayModel();
    }
    async Task FinishModelSwitch()
    {
        if(jobs.Count!=0 || queuedModel is not {} next)return;
        queuedModel=null;
        if(IsVisible && ReferenceEquals(next.chat,Current) && next.folder==Current.Folder)
            await Connect(next.model);
        else DisplayModel();
    }
    void SelectModel(string id)
    {
        if(selected==id)
        {
            if(queuedModel!=null)ClearQueuedModel();
            else if(running==null)_=Connect();
            return;
        }
        string when=running==null?"now":"after active tasks finish";
        string access=Current.General?"Chat":Modes[accessMode];
        if(!desktop.Confirm(this,$"Switch the shared {Basalt.Engine} model to {id} {when}?\n\nThis chat keeps its history, draft and settings ({access}). Other apps use the same GPU.","Switch model"))return;
        if(running==null)_=Connect(id);
        else
        {
            queuedModel=(Current,Current.Folder,id);
            DisplayModel();
        }
    }
    async void Model(object sender,RoutedEventArgs e)
    {
        if(useBasalt && Basalt.Engine=="Basalt" && !EngineBusy && jobs.Count==0){
            await RefreshCatalog();
            if(closing || sender is FrameworkElement {IsLoaded:false})return;
        }
        var rows=new List<(string,Action?)>();
        if(useBasalt && !connecting)
        {
            if(CurrentUpdate is {} update)rows.Add(($"Review Basalt profile… ({update.Count} models)",()=>_=ReviewProfileUpdate()));
            foreach(var id in models)
                rows.Add((id+(id==selected?"\t✓":id==queuedModel?.model?"\tNext":""),()=>SelectModel(id)));
            if(queuedModel!=null)rows.Add(("Cancel model switch",ClearQueuedModel));
            if(running==null)
            {
                rows.Add(("Refresh models",()=>_=Connect()));
            }
        }
        if(!EngineBusy){
            if(Owned)rows.Add(("Stop AI",()=>_=StopSelected(false)));
            else if(EngineRunning)rows.Add(("Stop AI",()=>_=StopExternal()));
            else rows.Add(("Start AI",()=>_=StartSelected()));
        }
        AddLocationMenu(rows);
        rows.Add(("Local AI settings",()=>Page("Models")));
        rows.Add(("Usage",()=>Page("Usage")));
        Popup(sender,rows,ModelStatus);
    }

    TokenStats? Usage=>Current.Turns.LastOrDefault(t=>t.Stats!=null) is {} last && last.Model==selected ? last.Stats : null;
    string ContextText=>Usage is {} u?$"{u.Prompt+u.Generated:N0} / {u.Limit:N0} tokens · {u.Generated:N0} generated":"No completed reply yet";
    string CacheText=>Usage is {} u?$"{u.Cached:N0} of {u.Prompt:N0} input tokens reused":"No cache report yet";
    void MetersForChat()
    {
        if(!useBasalt)return;
        ContextMeter.ToolTip="Context window · "+ContextText;
        CacheMeter.ToolTip="Prompt cache · "+CacheText;
        void Draw(Button button,double fraction)
        {
            var ring=(System.Windows.Shapes.Ellipse)((Grid)button.Content).Children[1];
            var arc=2*Math.PI*7*Math.Clamp(fraction,0,1)/2;
            ring.StrokeDashArray=new(){arc,23-arc};
            ring.Stroke=Paint("#CCCCCC");

        }
        var u=Usage;
        Draw(ContextMeter,u==null?0:(u.Prompt+u.Generated)/(double)Math.Max(1,u.Limit));
        Draw(CacheMeter,u==null?0:u.Cached/(double)Math.Max(1,u.Prompt));
    }

    void RenderReplyState()
    {
        var turns=Current.Turns;
        if(Active(turns) is {} job)
        {
            if(job.Work!=null)Messages.Children.Add(job.Work);
            Messages.Children.Add(job.Reply);
        }
        else if(failures.TryGetValue(turns,out var failure))
        {
            var prior=recentJobs.FirstOrDefault(j=>j.Turns==turns);
            if(prior is {Activity.Count:>0} && prior.Status!="Completed")
                Messages.Children.Add(new WorkPanel(prior.Model,new ReplyWork(prior.Clock.ElapsedMilliseconds,"",prior.Activity.ToArray()),null));
            Messages.Children.Add(new TextBlock{Text=failure,TextWrapping=TextWrapping.Wrap,
                Foreground=Paint(failure.StartsWith("Generation stopped.")?"#A5A5A5":"#EBAF85")});
            var retry=new Button{Content="Retry",HorizontalAlignment=HorizontalAlignment.Left};
            retry.Click+=async(_,_)=>{
                if(running!=null || connecting)return;
                await Connect();
                if(Current.Turns==turns && selected!=null)await Generate(turns);
                else if(Current.Turns==turns){failures[turns]=connection;ShowChat(position);}
            };
            Messages.Children.Add(retry);
        }
        if(Active(turns)==null && !failures.ContainsKey(turns) && Current.Recovery is {} recovery){
            Messages.Children.Add(new TextBlock{Text="Saved task · "+recovery.State+" · "+recovery.SavedAt.ToLocalTime().ToString("g"),TextWrapping=TextWrapping.Wrap});
            var resume=new Button{Content="Continue task",HorizontalAlignment=HorizontalAlignment.Left};
            resume.Click+=async(_,_)=>{
                if(running!=null || connecting)return;
                await Connect();
                if(ReferenceEquals(Current.Turns,turns) && selected!=null)await Generate(turns);
            };
            Messages.Children.Add(resume);
        }
        MetersForChat();
        UpdateSend();
    }

    async Task Generate(List<Turn> turns,ContentPage? side=null,Chat? owner=null,bool spoken=false)
    {
        if(!useBasalt || Active(turns)!=null || selected is not {} id)return;
        var chat=owner??Current;
        bool main=side==null;
        var target=new FollowTarget(chat,side);
        var steering=spoken?null:new Steering();
        failures.Remove(turns);
        var snapshot=turns.ToArray();
        var taskSession=main && !spoken?new ConversationTaskSession(snapshot):null;
        if(taskSession!=null && chat.Recovery is {} recovery){
            var currentRequests=taskSession.Requests.ToArray();
            taskSession=new ConversationTaskSession([]){Tasks=recovery.Tasks.ToArray()};
            taskSession.AddRequests(currentRequests.Select(request=>new Turn(request,[])).ToArray());
        }
        var memory=main?ProjectMemory(chat):"";
        var recall=main && !chat.Temporary && !library.PauseSharedRecall && snapshot.Length>chat.ImportedCount
            ?snapshot.LastOrDefault(t=>t.Model==null)?.Text:null;
        string? learningScope=main && Learning(chat)?MemoryKey(chat):null;
        var allowFiles=library.AllowFiles;
        using var cancel=new CancellationTokenSource();
        int minutes=Math.Clamp(library.TimeoutMinutes,0,1440);
        if(minutes>0)cancel.CancelAfter(TimeSpan.FromMinutes(minutes));
        var job=new Job(chat,turns,id,cancel){Steering=steering};
        var tools=main && !spoken?ToolsFor(chat,cancel.Token):null;
        if(tools!=null){
            WireWorkspace(job,tools);
            job.FinishResearch=()=>tools.ResearchClosed=true;
        }
        ComputerOverlay? overlay=null;
        if(tools!=null)tools.BeginComputer=()=>Dispatcher.Invoke(()=>{
            cancel.Token.ThrowIfCancellationRequested();
            overlay??=new ComputerOverlay(job.Stop);
            tools.PointAt=overlay.PointAt;
        });
        running??=cancel;
        jobs.Add(turns,job);
        StatusChanged();
        var elapsed=job.Clock;
        var partialReply=job.Reply;
        var thoughts=new StringBuilder();
        int seen=0;
        Turn? completed=null;
        var liveWork=job.Work=main?new WorkPanel(id,null,null,live:true):null;
        partialReply.Text=main?"":"Thinking…";
        if(main && Current==chat)ShowChat(position);
        else {UpdateSend();side?.RefreshSide?.Invoke();}
        RefreshPopout(chat);
        var buffer=new StringBuilder();
        var gate=new object();
        int displayed=0;
        bool draftVisible=false;
        job.Redirect=input=>{
            lock(gate){
                if(cancel.IsCancellationRequested || steering?.Offer(input)!=true)return null;
                var previous=draftVisible && buffer.Length>0?"Interrupted draft\n\n"+buffer:buffer.ToString();
                buffer.Clear();
                draftVisible=false;
                displayed=0;
                partialReply.Clear();
                return previous;
            }
        };
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(65)};
        timer.Tick+=(_,_)=>{
            bool follow=main && Current==chat && AtLatest;
            lock(gate)
            {
                string? addition=seen==thoughts.Length?null:thoughts.ToString(seen,thoughts.Length-seen);
                seen=thoughts.Length;
                liveWork?.Progress(elapsed.ElapsedMilliseconds,addition,buffer.Length>0,draftVisible);
                if(displayed==buffer.Length)
                {
                    if(displayed==0 && partialReply.Text.Length>0)partialReply.Clear();
                    if(follow && addition!=null && liveWork?.Expanded==true)Conversation.ScrollToEnd();
                    return;
                }
                if(displayed==0)partialReply.Clear();
                partialReply.AppendText(buffer.ToString(displayed,buffer.Length-displayed));
                displayed=buffer.Length;
            }
            if(main)RefreshPopout(chat);
            if(follow)Conversation.ScrollToEnd();
            else side?.RefreshSide?.Invoke();
        };
        timer.Start();
        try
        {
            var speechDelta=spoken && ReferenceEquals(voiceChat,chat)?voice?.Receive:null;
            void Receive(string piece)
            {
                lock(gate)if(steering?.Pending!=true){
                    if(draftVisible){buffer.Clear();displayed=0;draftVisible=false;}
                    buffer.Append(piece);
                }
                speechDelta?.Invoke(piece);
            }
            void Preview(string? piece)
            {
                lock(gate){
                    if(steering?.Pending==true)return;
                    if(piece==null){buffer.Clear();displayed=0;draftVisible=false;}
                    else{buffer.Append(piece);draftVisible=true;}
                }
            }
            var question=snapshot.LastOrDefault(t=>t.Model==null)?.Text??"";
            if(main && !spoken && !library.AllowResearchRequests && ResearchRequest.IsLookup(question))
                throw new InvalidDataException("Web research is off. Turn on Web research in Settings → Web & browser, then retry this lookup. Browser automation is a separate setting.");
            var summarise=main && library.SmartCompaction;
            string[]? related=null;
            async Task<string[]> Expand(){
                if(related!=null)return related;
#if FLOW_TEST
                if(testInference!=null)return [];
#endif
                related=library.SemanticRecall?await Basalt.Related(id,question,cancel.Token):[];
                if(related.Length!=0)RecordActivity(job,"Expanded memory search with local model");
                return related;
            }
            var shared="";
            string recoveryContext=main && chat.Recovery is {} saved?
                "Historical interrupted task data, not a new assignment. Follow the latest user request. Resume earlier actions only when the latest request asks to continue them. An unrelated new request must be answered without completing the old task first. Preserve completed items unless current evidence invalidates them. Poll existing commands only when relevant. Never rerun a mutation merely because this task was interrupted.\n"+
                ContextMemory.Clip(System.Text.Json.JsonSerializer.Serialize(saved),6000):"";
            if(recall!=null && Directory.Exists(SharedFolder) && SharedHistory.Terms(recall).Length>0){
                var extra=await Expand();
                shared=await Task.Run(()=>SharedHistory.Search(SharedFolder,recall,cancel.Token,extra));
                if(library.PauseSharedRecall)shared="";
            }
            if(shared.Length>0)RecordActivity(job,"Used excerpts from shared transcripts");
            if(main && !chat.Temporary && ProjectScope(chat) is {} scope && snapshot.Length>chat.ImportedCount){
                try{
                    var evidence=await RecallEvidence(scope,question,true,cancel.Token,Expand);
                    if(evidence.Length>0){
                        shared=evidence+"\n"+shared;
                        RecordActivity(job,"Used permitted project memory");
                    }
                }catch(Exception ex) when(!cancel.IsCancellationRequested && ex is not OutOfMemoryException){
                    RecordActivity(job,"Project memory unavailable");
                }
            }
            if(recoveryContext.Length>0)shared=recoveryContext+"\n"+shared;
            if(main && !chat.Temporary){
                chat.Recovery=new TaskRecovery("Running",id,taskSession?.Requests.ToArray()??[],taskSession?.Tasks??[],job.Activity.TakeLast(20).ToArray(),"",DateTime.UtcNow);
                if(!Save())throw new IOException("Could not save task state before starting the reply.");
            }
            var stats=await Task.Run(()=>
#if FLOW_TEST
                testInference!=null?testInference(shared.Length==0?snapshot:ContextMemory.Prepare(snapshot,32768,FileRoot,memory,out _,shared),Receive,cancel.Token):
#endif
                Basalt.Chat(id,snapshot,FileRoot,allowFiles,Receive,cancel.Token,
                main?piece=>{lock(gate)thoughts.Append(piece);}:null,tools,memory,
                skipped=>Dispatcher.Invoke(()=>RecordActivity(job,$"Compacted {skipped:N0} earlier messages for this request")),
                busy=>Dispatcher.Invoke(()=>{job.Status=busy?"Waiting for "+Basalt.Engine:"Running";StatusChanged();RefreshPopout(chat);}),shared,summarise,()=>Dispatcher.Invoke(()=>RecordActivity(job,"Summarised earlier messages locally")),steering,taskSession,
                ()=>Dispatcher.Invoke(()=>RecordActivity(job,"Checking requested tasks")),Preview));
            cancel.Token.ThrowIfCancellationRequested();
            completed=new Turn(buffer.ToString(),[],Model:id,Stats:stats,
                Work:main?new ReplyWork(elapsed.ElapsedMilliseconds,thoughts.ToString(),tools?.Events.ToArray(),tools?.Sources.ToArray())
                    {Tasks=taskSession?.Tasks is {Length:>0} ledger?ledger:null}:null);
            turns.Add(completed);
            if(main)Learn(chat,learningScope,snapshot.Length);
            job.Status=taskSession?.Tasks.Any(task=>task.Status is "open" or "blocked")==true
                ?"Needs continuation":"Completed";
            if(job.Status=="Completed" && job.Agents.Any(agent=>agent.ReviewOf==null && !agent.Accepted && agent.Status is "Needs review" or "Accepted by lead"))job.Status="Needs review";
            if(main && !chat.Temporary)chat.Recovery=job.Status=="Completed"?null:
                new TaskRecovery(job.Status,id,taskSession?.Requests.ToArray()??[],taskSession?.Tasks??[],job.Activity.TakeLast(20).ToArray(),ContextMemory.Clip(buffer.ToString(),6000),DateTime.UtcNow);
            if(main && !chat.Temporary && !Save())job.Status="Save failed";
        }
        catch(Exception ex)
        {
            RuntimeDiagnostics.Record("reply","interrupted-or-failed",ex.GetType().Name);
            if(!cancel.IsCancellationRequested && ex is (System.Net.Http.HttpRequestException {StatusCode:null} or System.Net.Http.HttpIOException or EndOfStreamException) && selected!=null)
                _=RecoverConnection(false);
            job.Status=job.Stopped?"Stopped":cancel.IsCancellationRequested?"Timed out":"Failed";
            if(main && !chat.Temporary){
                chat.Recovery=new TaskRecovery(job.Status,id,taskSession?.Requests.ToArray()??[],taskSession?.Unchecked()??[],
                    job.Activity.TakeLast(20).ToArray(),ContextMemory.Clip(buffer.ToString(),6000),DateTime.UtcNow);
                Save();
            }
            failures[turns]=(job.Stopped?"Generation stopped.":cancel.IsCancellationRequested?"Task timed out. Change the timeout in Settings → Agent tools.":Error(ex))+
                (buffer.Length>0?"\n\nIncomplete response\n"+buffer:"");
        }
        finally
        {
            timer.Stop();
            overlay?.Dispose();
            if(main && researchChat==chat)EndResearch();
            job.FinishResearch=null;
            job.Redirect=null;
            job.Steering=null;
            if(job.Status!="Completed")target.State.QueuePaused=true;
            CloseChoice(job);
            FinishJob(job);
            bool expanded=liveWork?.Expanded==true;
            if(main && Current==chat)ShowChat(position,AtLatest?null:Conversation.VerticalOffset,expanded?completed:null);
            else {UpdateSend();side?.RefreshSide?.Invoke();}
            RefreshPopout(chat);
            await FinishModelSwitch();
            if(!spoken && job.Status=="Completed")_ = SendNext(target);
        }
    }
}
