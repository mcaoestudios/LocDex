using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LocDex;

public record AgentActivity(string Name,string Task,string Status,string Model,string Result){
    public string Id {get;init;}=Guid.NewGuid().ToString("N");
    public string? ReviewOf {get;init;}
    public Dictionary<string,string> ReviewedFiles {get;init;}=new(StringComparer.OrdinalIgnoreCase);
    public bool Accepted {get;set;}
    public bool SourceReadObserved {get;init;}
    public string? ReviewRoot {get;init;}
    public int Revision {get;init;}=1;
    public int ReviewRevision {get;init;}=1;
    public string[] PriorReports {get;init;}=[];
}
public record WorkOutput(string Title,string Kind,string Content){
    internal SessionEdit? Edit {get;init;}
}
internal record SessionEdit(string Root,string Path,string Before,string After){
    internal bool Reverted;
}
public record ProgressStep(string Task,string Status);
public class ActivityLog
{
    public List<AgentActivity> Agents {get;init;}=[];
    public List<WorkOutput> Outputs {get;init;}=[];
    public List<ProgressStep> Steps {get;init;}=[];
    public List<string> Sources {get;init;}=[];
}

public partial class Shell
{
    void TogglePinned(object sender,RoutedEventArgs e)
    {
        if (SummaryPane.Visibility!=Visibility.Visible) ToggleSummary();
        Change(()=>library.SummaryPinned=!library.SummaryPinned);
        RenderSummary();
    }
    void HideSummaryForNavigation()
    {
        SummaryPane.Visibility=Visibility.Collapsed;
        SummaryButton.Background=Brushes.Transparent;
        SizeSummary();
    }
    void RevealComposer()
    {
        if(SummaryPane.IsVisible && Desk.ActualWidth<820) HideSummaryForNavigation();
        if(Pane.Visible && (Pane.Full || SplitHost.ActualWidth<704)) { Pane.Visible=false; DrawTabs(); }
        Prompt.Focus();
    }
    void ToggleSummary()
    {
        if(MonitorPane.Visibility==Visibility.Visible)ToggleMonitor(this,new());
        bool show=SummaryPane.Visibility!=Visibility.Visible;
        if (!show && library.SummaryPinned) { library.SummaryPinned=false; Save(); }
        SummaryPane.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        SummaryButton.Background=show?Paint("#333333"):Brushes.Transparent;
        SizeSummary();
        if(show) RenderSummary(); else Prompt.Focus();
    }
    void SizeSummary()
    {
        bool narrow=(Desk.ActualWidth<820 && SummaryPane.Visibility==Visibility.Visible) || (Desk.ActualWidth<740 && MonitorPane.Visibility==Visibility.Visible);
        SplitHost.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        SizeContent();
        SummaryPane.Width=narrow?Math.Max(180,Desk.ActualWidth-20):336;
    }
    void SummaryLine(string value,bool strong=false)
    {
        SummaryBody.Children.Add(new TextBlock {Text=value,TextWrapping=TextWrapping.Wrap,
            FontSize=13, Foreground=Paint(strong?"#F1F1F1":"#ADADAD"), Margin=new(3,3,3,6)});
    }
    void SummarySection(string icon,string label,int? count=null)
    {
        var header=new StackPanel {Orientation=Orientation.Horizontal, Margin=new(3,12,0,7)};
        header.Children.Add(new TextBlock {Text=icon,FontFamily=new("Segoe Fluent Icons"),Margin=new(0,3,9,0)});
        header.Children.Add(new TextBlock {Text=label,FontWeight=FontWeights.SemiBold});
        if(count.HasValue) header.Children.Add(new TextBlock {Text=count.ToString(),Margin=new(8,0,0,0),Foreground=Paint("#AAAAAA")});
        SummaryBody.Children.Add(new Border {BorderThickness=new(0,1,0,0),BorderBrush=Paint("#353535"),Margin=new(0,8,0,0),Child=header});
    }
    void SummaryAction(string glyph,string title,Action click,string? tooltip=null)
    {
        SummaryBody.Children.Add(Row(glyph,title,click,tooltip));
    }
    void RenderSummary()
    {
        if(SummaryPane.Visibility!=Visibility.Visible) return;
        PinSummary.Content=library.SummaryPinned?"\uE77A":"\uE718";
        PinSummary.ToolTip=library.SummaryPinned?"Unpin summary":"Pin summary";
        SummaryBody.Children.Clear();
        SummaryScroll.ScrollToTop();
        var log=Current.Activity;
        SummarySection("\uE7C1","Goal");
        SummaryLine(Current.Turns.Count==0?"No messages yet":Current.Title,true);
        SummarySection("\uE9D9","Progress");
        var session=jobs.Values.Concat(recentJobs).Where(j=>ReferenceEquals(j.Chat,Current)).ToList();
        foreach(var task in session.Take(3))
        {
            SummaryLine(Duration(task),true);
            foreach(var line in task.Activity.TakeLast(5))SummaryLine(line);
        }
        if(log.Steps.Count==0 && session.Count==0) SummaryLine("No agent activity yet");
        foreach(var step in log.Steps) SummaryLine(step.Status+" · "+step.Task,true);
        var agentsForChat=session.SelectMany(j=>j.Agents).Concat(log.Agents).DistinctBy(agent=>agent.Id).ToList();
        foreach(var agent in agentsForChat.Where(agent=>agent.Accepted && agent.ReviewOf==null)){
            var acceptedReview=agentsForChat.LastOrDefault(review=>review.ReviewOf==agent.Id && review.ReviewRevision==agent.Revision && review.Accepted);
            if(acceptedReview==null){
                agent.Accepted=false;
            }
            else TrackAcceptedReview(agent,acceptedReview);
        }
        SummarySection("\uE716","Subagents",agentsForChat.Count);
        if(!Current.General && Available(Current) && library.Projects.Contains(Current.Folder) && !BusyChat(Current))
        {
            SummaryAction("\uE710","Ask a specialist…",()=>AskSpecialist());
            var changes=session.SelectMany(j=>j.Outputs).Where(o=>o.Kind=="Diff").ToArray();
            if(changes.Length>0)SummaryAction("\uE8A5","Review session changes…",()=>AskSpecialist(changes));
        }
        var active=agentsForChat.Where(a=>a.Status is "Working" or "Waiting").ToList();
        var done=agentsForChat.Where(a=>a.Status is not ("Working" or "Waiting")).ToList();
        if(active.Count==0) SummaryLine("No active subagents");
        foreach(var (label,agents) in new[]{("Active",active),("Done",done)})
        {
            if(agents.Count==0) continue;
            SummaryLine($"{label} · {agents.Count}");
            foreach(var a in agents)
                SummaryAction("\uE77B",a.Name+" · "+(a.Accepted?"Accepted by lead":a.Status=="Accepted by lead"?"Needs review":a.Status),()=>AgentDetails(a),a.Task);
        }
        var sessionFiles=session.SelectMany(j=>j.Outputs).ToList();
        SummarySection("\uE8A5","Outputs",log.Outputs.Count+sessionFiles.Count);
        foreach(var item in sessionFiles)SummaryAction("\uE8A5",item.Title,()=>OutputPreview(item),item.Kind);
        if(log.Outputs.Count+sessionFiles.Count==0) SummaryLine("No outputs yet");
        foreach(var output in log.Outputs)
            SummaryAction("\uE8A5",output.Title,()=>OpenContent(output.Title,output.Content),output.Kind+" · "+output.Title);
        if(Current.Turns.Count>0) SummaryAction("\uE710","Save local summary",SaveSummary);
        SummarySection("\uE71B","Sources",log.Sources.Count);
        if(log.Sources.Count==0) SummaryLine("No sources yet");
        foreach(string source in log.Sources) SummaryLine(source,true);
        var files=Current.Turns.SelectMany(t=>t.Files.Select(f=>(t,f))).ToList();
        if(files.Count>0)
        {
            SummarySection("\uE723","Attachments",files.Count);
            foreach(var (t,f) in files) SummaryBody.Children.Add(SavedFile(t,f));
        }
    }
    void SaveSummary()
    {
        var outputs=Current.Activity.Outputs;
        var text=Digest(Current);
        var existing=outputs.FirstOrDefault(o=>o.Kind=="Local extract" && o.Content==text);
        if(existing==null)
        {
            existing=new($"Conversation summary · {Current.Turns.Count} messages","Local extract",text);
            outputs.Add(existing);
            if(!Save()) {outputs.Remove(existing);return;}
            RenderSummary();
        }
        Export("Summary",text,"Local extract from saved messages");
    }
    void AgentDetails(AgentActivity agent)
    {
        SummaryBody.Children.Clear();
        SummaryScroll.ScrollToTop();
        SummaryAction("\uE72B","Back to subagents",RenderSummary);
        SummarySection("\uE77B",agent.Name);
        SummaryLine(agent.Status+" · "+agent.Model);
        SummarySection("\uE7C1","Task");
        SummaryLine(agent.Task,true);
        SummarySection("\uE8A5","Result");
        SummaryLine(string.IsNullOrEmpty(agent.Result)?"No result yet":agent.Result,true);
        if(agent.ReviewOf==null && agent.Status=="Needs review")
            SummaryLine("The lead has not accepted this work. It must resolve the review findings before claiming completion.");
    }
}
