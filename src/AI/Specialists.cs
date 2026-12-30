using System.Windows;
using System.Windows.Controls;

namespace LocDex;

public partial class Shell
{
    async void AskSpecialist(WorkOutput[]? changes=null)
    {
        var chat=Current;
        if(!useBasalt || selected==null || connecting){
            desktop.Notice(this,"Connect to a local model first.","Specialists");return;
        }
        var dialog=new Window {Owner=this,Width=530,SizeToContent=SizeToContent.Height,
            Title=changes==null?"Ask a specialist":"Review session changes",WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var body=new StackPanel();
        var roles=new ComboBox{ItemsSource=new[]{"Reviewer","Explorer","Planner","Tester","Coder","Test runner","Troubleshooter"},SelectedIndex=0,Margin=new(0,0,0,10)};
        if(changes==null)body.Children.Add(roles);
        var prompt=new TextBox {Text=changes==null?"":"Review the following session edits, newest tasks first. Verify against the current files.",
            TextWrapping=TextWrapping.Wrap,Height=145,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxLength=12000};
        body.Children.Add(prompt);
        var info=new TextBlock {Margin=new(0,12,0,12),TextWrapping=TextWrapping.Wrap};
        body.Children.Add(info);
        var run=new Button{Content=changes==null?"Run specialist":"Start review",HorizontalAlignment=HorizontalAlignment.Right};
        body.Children.Add(run);
        string context="";
        if(changes!=null)
        {
            foreach(var change in changes)
            {
                context+="\n\n"+change.Content;
                if(context.Length>10000){context=context[..10000]+"\n[Remaining changes omitted]";break;}
            }
        }
        void Update()
        {
            string access=roles.SelectedItem switch{
                "Coder"=>"Each file edit requires approval in ",
                "Test runner"=>"Approve each sandbox command. Tests can modify files in ",
                _=>"Read-only access to "};
            info.Text=selected+" · "+access+Primary(chat.Folder)+". Results appear in Summary for this session."+
                (context.EndsWith("[Remaining changes omitted]")?" Only the first 10,000 characters of edits will be sent.":"");
            run.IsEnabled=!string.IsNullOrWhiteSpace(prompt.Text);
        }
        roles.SelectionChanged+=(_,_)=>Update();
        prompt.MaxLength=12000-context.Length;
        prompt.TextChanged+=(_,_)=>Update();
        Update();
        run.Click+=(_,_)=>dialog.DialogResult=true;
        StyleDialog(dialog,body);
        if(dialog.ShowDialog()==true && ReferenceEquals(Current,chat))
            await RunSpecialist(chat,(string)roles.SelectedItem,prompt.Text.Trim()+context);
    }

    async Task RunSpecialist(Chat chat,string role,string task,string? reviewOf=null,Dictionary<string,string>? reviewFiles=null)
    {
        if(selected==null || connecting || BusyChat(chat) || chat.General || !ReferenceEquals(chat,Current))return;
        using var cancel=new CancellationTokenSource();
        if(library.TimeoutMinutes>0)cancel.CancelAfter(TimeSpan.FromMinutes(Math.Min(library.TimeoutMinutes,1440)));
        var tools=ToolsFor(chat,cancel.Token,projectTask:true);
        if(tools==null)return;
        var job=new Job(chat,chat.Turns,selected,cancel);
        job.ReviewOf=reviewOf;
        job.ReviewFiles=reviewFiles??new(StringComparer.OrdinalIgnoreCase);
        WireWorkspace(job,tools);
        jobs.Add(chat.Turns,job);
        running??=cancel;
        StatusChanged();UpdateSend();
        try
        {
            await Task.Run(()=>tools.Consult!(role,task,cancel.Token));
            job.Status=job.Agents.Any(agent=>agent.ReviewOf==null) && job.Agents.Where(agent=>agent.ReviewOf==null).All(agent=>agent.Accepted)?"Completed":"Needs review";
        }
        catch(Exception ex)
        {
            job.Status=job.Stopped?"Stopped":cancel.IsCancellationRequested?"Timed out":"Failed";
            RecordActivity(job,job.Status+(cancel.IsCancellationRequested?"":" · "+Error(ex)));
        }
        finally
        {
            FinishJob(job);
            if(Current==chat){ShowChat(position,Conversation.VerticalOffset);RenderSummary();}
            RefreshPopout(chat);
            await FinishModelSwitch();
        }
    }
}
