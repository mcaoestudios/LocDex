using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace LocDex;

public partial class Shell
{
    sealed class Job(Chat chat,List<Turn> turns,string model,CancellationTokenSource cancel)
    {
        public readonly Chat Chat=chat;
        public readonly List<Turn> Turns=turns;
        public readonly string Model=model;
        public readonly CancellationTokenSource Cancel=cancel;
        public Steering? Steering;
        public Func<Turn,string?>? Redirect;
        public readonly Stopwatch Clock=Stopwatch.StartNew();
        public readonly TextBox Reply=ChatMessage("");
        public WorkPanel? Work;
        public Action? FinishResearch;
        public string Status="Running";
        public string? ReviewOf;
        public Dictionary<string,string> ReviewFiles=new(StringComparer.OrdinalIgnoreCase);
        public string Label=>Chat.Title+(Turns==Chat.Turns?"":" · Side chat");
        public readonly List<string> Activity=[];
        public readonly List<WorkOutput> Outputs=[];
        public readonly List<AgentActivity> Agents=[];
        public TaskCompletionSource? Return;
        public bool Stopped;
        public void Stop()
        {
            if(!Clock.IsRunning)return;
            Stopped=true;
            Cancel.Cancel();
        }
    }

    readonly Dictionary<List<Turn>,Job> jobs=[];
    readonly List<Job> recentJobs=[];
    Job? Active(List<Turn> turns)=>jobs.GetValueOrDefault(turns);
    bool BusyChat(Chat chat)=>jobs.Values.Any(j=>ReferenceEquals(j.Chat,chat));
    Forms.NotifyIcon? taskTray;
    Window? taskWindow;
    StackPanel? taskList;
    Job? alerted;
    bool closing;

    void TaskTray(Forms.NotifyIcon tray)
    {
        taskTray=tray;
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Open LocDex",null,(_,_)=>OpenFromTray());
        menu.Items.Add("Tasks",null,(_,_)=>{OpenFromTray();if(pendingReview==null)ShowTasks();});
        menu.Items.Add("Exit",null,(_,_)=>Close());
        tray.ContextMenuStrip=menu;
        Closed+=(_,_)=>menu.Dispose();
        StateChanged+=(_,_)=>ShowInTaskbar=WindowState!=WindowState.Minimized || !library.TrayMinimise;
    }

    void NotifyJob(Job job)
    {
        if(taskTray==null || closing || pendingReview!=null || job.Stopped)return;
        bool waiting=job.Status.StartsWith("Waiting");
        if(!waiting && (!library.TaskNotifications || (IsActive && Current==job.Chat && WindowState!=WindowState.Minimized)))return;
        alerted=job;
        taskTray.ShowBalloonTip(8000,"LocDex · "+job.Status,
            waiting?"Open the task to continue.":job.Status=="Completed"?"Your reply is ready.":"Open the task for details.",
            waiting || job.Status!="Completed"?Forms.ToolTipIcon.Warning:Forms.ToolTipIcon.Info);
    }

    void VisitJob(Job job)
    {
        if(!Available(job.Chat) || pendingReview!=null || copying)return;
        if(inSettings)ReturnToChat(this,new());
        if(archiveSource!=null)CloseArchive(this,new());
        Open(job.Chat);
        if(job.Turns!=job.Chat.Turns && Pane.Items.FindIndex(p=>p.SideMessages==job.Turns) is int i && i>=0)
        {Pane.Index=i;Pane.Visible=true;DrawTabs();}
        Activate();
    }

    void StatusChanged()
    {
        TaskCount.Text=jobs.Count==0?"":jobs.Count+(jobs.Values.Any(j=>j.Status=="Waiting for chat")?" !":"");
        if(taskTray!=null && pendingReview==null)taskTray.Text=jobs.Count==0?"LocDex":$"LocDex · {jobs.Count} active";
        RefreshTasks();
    }

    void FinishJob(Job job)
    {
        job.Clock.Stop();
        jobs.Remove(job.Turns);
        running=jobs.Values.FirstOrDefault()?.Cancel;
        if(!job.Chat.Temporary)
        {
            foreach(var agent in job.Agents){
                var saved=job.Chat.Activity.Agents.FirstOrDefault(item=>item.Id==agent.Id);
                if(saved!=null && saved.Revision>agent.Revision)continue;
                job.Chat.Activity.Agents.RemoveAll(item=>item.Id==agent.Id);
                job.Chat.Activity.Agents.Add(agent);
            }
            Save();
            CountSessionJob(job);
            recentJobs.Insert(0,job);
            if(recentJobs.Count>20)recentJobs.RemoveAt(20);
        }
        job.Work=null;
        job.Reply.Clear();
        if(job.Chat.Temporary && alerted==job)alerted=null;
        StatusChanged();
        NotifyJob(job);
    }

    void ShowTasks()
    {
        if(taskWindow!=null){taskWindow.WindowState=WindowState.Normal;taskWindow.Activate();return;}
        taskList=new StackPanel();
        var win=new Window {Owner=this,Title="Tasks",Width=535,Height=520,MinWidth=380,MinHeight=280,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        taskWindow=win;
        var body=new DockPanel();
        body.Children.Add(new ScrollViewer {Content=taskList,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        StyleDialog(win,body);
        var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(_,_)=>{
            foreach(var t in times)t.label.Text=Duration(t.job);
        };
        win.Closed+=(_,_)=>{timer.Stop();taskWindow=null;taskList=null;times.Clear();};
        RefreshTasks();
        timer.Start();
        win.Show();
    }
    readonly List<(Job job,TextBlock label)> times=[];
    static string Duration(Job j)=>j.Status+"  ·  "+j.Clock.Elapsed.ToString(@"hh\:mm\:ss")+"  ·  "+j.Model;
    void RefreshTasks()
    {
        if(taskList==null)return;
        times.Clear();
        taskList.Children.Clear();
        if(jobs.Count+recentJobs.Count==0)taskList.Children.Add(new TextBlock {Text="No tasks yet this session.",Foreground=Paint("#BBB")});
        foreach(var job in jobs.Values.Concat(recentJobs))
        {
            var row=new DockPanel {Margin=new(0,6,0,12)};
            if(job.Clock.IsRunning)
            {
                var stop=new Button {Content="Stop",Foreground=Paint("#FF8989")};
                stop.Click+=(_,_)=>job.Stop();
                DockPanel.SetDock(stop,Dock.Right);row.Children.Add(stop);
            }
            var labels=new StackPanel();
            var open=new Button {Content=new TextBlock {Text=job.Label,TextTrimming=TextTrimming.CharacterEllipsis},HorizontalContentAlignment=HorizontalAlignment.Stretch};
            open.Click+=(_,_)=>{taskWindow?.Close();VisitJob(job);};
            labels.Children.Add(open);
            var state=new TextBlock {Text=Duration(job),Foreground=Paint("#AAA"),Margin=new(8,0,0,0),TextWrapping=TextWrapping.Wrap};
            times.Add((job,state));labels.Children.Add(state);
            foreach(string line in job.Activity)
                labels.Children.Add(new TextBlock {Text=line,TextWrapping=TextWrapping.Wrap,Margin=new(8,5,0,0)});
            foreach(var output in job.Outputs)
            {
                var inspect=new Button {Content=output.Title,HorizontalAlignment=HorizontalAlignment.Left};
                inspect.Click+=(_,_)=>OutputPreview(output);
                labels.Children.Add(inspect);
            }
            row.Children.Add(labels);
            taskList.Children.Add(row);
        }
    }

    async Task WaitForChat(Chat chat,CancellationToken ct,bool workspace=false)
    {
        if(ReferenceEquals(Current,chat) || Active(chat.Turns) is not {} job)return;
        if(workspace && chatWindows.TryGetValue(chat,out var pop) && pop.IsVisible)return;
        job.Return=new(TaskCreationOptions.RunContinuationsAsynchronously);
        job.Status="Waiting for chat";
        RefreshPopout(chat);
        StatusChanged();NotifyJob(job);
        try{await job.Return.Task.WaitAsync(ct);}
        finally{job.Return=null;if(!ct.IsCancellationRequested)job.Status="Running";StatusChanged();RefreshPopout(chat);}
    }

    void CancelAll()
    {
        closing=true;
        foreach(var window in chatWindows.Values.ToArray())window.Close();
        foreach(var job in jobs.Values.ToArray())job.Stop();
    }
}
