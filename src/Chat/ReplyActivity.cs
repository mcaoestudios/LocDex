using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LocDex;

public record ReplyWork(long Milliseconds,string Thinking,string[]? Actions=null,WebSource[]? Sources=null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ConversationTask[]? Tasks {get;init;}
}

public partial class Shell
{

    sealed class WorkPanel:StackPanel
    {
        readonly TextBlock label=new();
        readonly TextBlock arrow=new(){FontFamily=new("Segoe Fluent Icons"),FontSize=10,Margin=new(6,4,0,0)};
        readonly StackPanel body=new(){Margin=new(12,3,4,12)};
        readonly TextBlock info=new(){Foreground=Paint("#A5A5A5"),TextWrapping=TextWrapping.Wrap};
        readonly Button toggle;
        readonly WrapPanel website=new(){Visibility=Visibility.Collapsed};
        string thinking="";
        public void Activity(string message)=>body.Children.Add(new TextBlock {Text=message,TextWrapping=TextWrapping.Wrap});
        TextBox? details;
        public bool Expanded=>body.Visibility==Visibility.Visible;

        public WorkPanel(string model,ReplyWork? work,TokenStats? stats,bool live=false,bool expand=false)
        {
            var header=new StackPanel {Orientation=Orientation.Horizontal};
            header.Children.Add(label);
            header.Children.Add(arrow);
            toggle=new Button {Content=header,Foreground=Paint("#A5A5A5"),Cursor=Cursors.Hand,ToolTip=model,
                HorizontalAlignment=HorizontalAlignment.Left,Padding=new(2,0,4,0)};
            toggle.Click+=(_,_)=>SetExpanded(!Expanded);
            Children.Add(toggle);
            Children.Add(website);
            Children.Add(body);
            body.Children.Add(info);
            info.Text=model+(stats==null?"":$"  ·  {stats.Prompt:N0} input tokens  ·  {stats.Generated:N0} generated  ·  {stats.Cached:N0} reused");
            if(stats is {Generated:>0} && work is {Milliseconds:>0})
            {
                double rate=stats.Generated*1000d/work.Milliseconds;
                info.Text+=$"  ·  {rate:N1} tok/s";
                info.ToolTip="Generated tokens per second over the full reply time, including any tool activity.";
            }
            if(work?.Actions!=null)
                foreach(var action in work.Actions)body.Children.Add(new TextBlock {Text=action,TextWrapping=TextWrapping.Wrap,Margin=new(0,6,0,0)});
            if(work?.Tasks is {Length:>0} tasks)
                foreach(var task in tasks)
                {
                    var state=task.Status switch {"done"=>"Checked","blocked"=>"Blocked","superseded"=>"Replaced",_=>"Open"};
                    body.Children.Add(new TextBlock {Text=$"{state} · {task.Requirement}",
                        ToolTip=task.Evidence,TextWrapping=TextWrapping.Wrap,Margin=new(0,6,0,0)});
                }
            thinking=work?.Thinking??"";
            Update(live?"Thinking…":work==null?"Reply details":"Worked for "+Duration(work.Milliseconds));
            SetExpanded(expand);
        }

        static string Duration(long ms)
        {
            long seconds=Math.Max(1,ms/1000);
            return seconds>=60?$"{seconds/60}m {seconds%60}s":$"{seconds}s";
        }

        void Update(string title)
        {
            label.Text=title;
            System.Windows.Automation.AutomationProperties.SetName(toggle,title);
        }

        void SetExpanded(bool open)
        {
            body.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            arrow.Text=open?"\uE70D":"\uE76C";
            if(open && details==null)
            {
                details=new TextBox {Text=thinking,TextWrapping=TextWrapping.Wrap,IsReadOnly=true,
                    Foreground=Paint("#C0C0C0"),Margin=new(0,8,0,0),Visibility=thinking.Length==0?Visibility.Collapsed:Visibility.Visible};
                body.Children.Add(details);
            }
        }

        public void Website(bool waiting,Action show,Action finish)
        {
            website.Children.Clear();
            website.Visibility=waiting?Visibility.Visible:Visibility.Collapsed;
            if(!waiting)return;
            Update("Website needs your attention");
            var open=new Button {Content="Show website",Margin=new(0,4,10,6)};
            open.Click+=(_,_)=>show();
            var done=new Button {Content="Answer with what you have",Margin=new(0,4,0,6)};
            done.Click+=(_,_)=>finish();
            website.Children.Add(open);
            website.Children.Add(done);
        }

        public void Progress(long ms,string? text,bool answering,bool draft=false)
        {
            if(text!=null)
            {
                thinking+=text;
                if(details!=null){details.Visibility=Visibility.Visible;details.AppendText(text);}
            }
            if(website.Visibility==Visibility.Visible)return;
            var title=(draft?"Unverified draft":answering?"Responding":"Thinking")+" · "+Duration(ms);
            if(label.Text!=title)Update(title);
        }
    }
}
