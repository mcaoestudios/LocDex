using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LocDex;

public partial class Shell
{
    TextBlock? monitorModels;
    readonly Dictionary<string, TextBlock> monitorLabels = [];
    readonly Dictionary<string, Rectangle> monitorBars = [];
    CancellationTokenSource? monitorSession;

    void InitMonitor()
    {
        MonitorPane.IsVisibleChanged += (_, _) => UpdateMonitorSession();
        StateChanged += (_, _) => {UpdateMonitorSession();UpdateEspPolling();};
        Preferences.IsVisibleChanged += (_, _) => UpdateMonitorSession();
        Closed += (_, _) => {monitorSession?.Cancel();espPolling?.Cancel();};
        Desk.SizeChanged += (_, _) => FitMonitor();
    }

    void FitMonitor()
    {
        if(MonitorPane.Visibility==Visibility.Visible)
            MonitorPane.Width = Desk.ActualWidth<740 ? Math.Max(180, Desk.ActualWidth-20) : 360;
    }

    void ToggleMonitor(object sender,RoutedEventArgs e)
    {
        bool show=MonitorPane.Visibility!=Visibility.Visible;
        if(show)
        {
            if(SummaryPane.Visibility==Visibility.Visible) HideSummaryForNavigation();
            if(MonitorPane.Child==null) BuildMonitor();
        }
        MonitorPane.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        MonitorButton.Background=show?Paint("#333333"):Brushes.Transparent;
        MonitorButton.ToolTip=show?"Hide local AI monitor":"Show local AI monitor";
        System.Windows.Automation.AutomationProperties.SetName(MonitorButton,(string)MonitorButton.ToolTip);
        FitMonitor();
        SizeSummary();
    }

    void BuildMonitor()
    {
        var panel=new DockPanel { Margin=new(14,10,12,12) };
        var head=new DockPanel { Margin=new(0,0,0,4) };
        var close=new Button {Style=(Style)FindResource("Icon"),Content="\uE711",ToolTip="Close local AI monitor"};
        close.Click+=ToggleMonitor;
        DockPanel.SetDock(close,Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock{Text="Local AI monitor",FontSize=17,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        DockPanel.SetDock(head,Dock.Top);
        panel.Children.Add(head);
        var stack=new StackPanel {Margin=new(0,0,6,0)};
        TextBlock Text(string value,string? key=null,bool muted=false)
        {
            var item=new TextBlock {Text=value,FontSize=12,VerticalAlignment=VerticalAlignment.Center,
                Foreground=Paint(muted?"#ADADAD":"#F1F1F1"),TextTrimming=TextTrimming.CharacterEllipsis};
            if(key!=null)monitorLabels.Add(key,item);
            return item;
        }
        void Heading(string name)
        {
            var title=Text(name);
            title.FontWeight=FontWeights.SemiBold;
            title.FontSize=14;
            stack.Children.Add(new Border{Child=title,BorderBrush=Paint("#353535"),BorderThickness=new(0,1,0,0),
                Margin=new(0,11,0,6),Padding=new(0,10,0,0)});
        }
        void Metric(string name,string key,string? tint=null)
        {
            var line=new DockPanel{MinHeight=24};
            var value=Text("—",key);
            value.FontWeight=FontWeights.Medium;
            value.MaxWidth=190;
            DockPanel.SetDock(value,Dock.Right);
            line.Children.Add(value);
            var label=Text(name,null,true);
            if(tint!=null)label.Width=79;
            line.Children.Add(label);
            if(tint!=null)
            {
                var bar=new Rectangle {RadiusX=2.5,RadiusY=2.5,Fill=Paint(tint),
                    RenderTransform=new ScaleTransform(0,1)};
                monitorBars.Add(key,bar);
                line.Children.Add(new Border{Child=bar,Background=Paint("#393939"),CornerRadius=new(3),
                    Margin=new(0,0,10,0),Height=5,VerticalAlignment=VerticalAlignment.Center});
            }
            stack.Children.Add(line);
        }
        void TableRow(string name,string? key,bool activity=false)
        {
            var row=new Grid {MinHeight=24};
            foreach(int size in activity?new[]{35,35,21,22}:new[]{45,25,25})
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(size,GridUnitType.Star)});
            for(int i=0;i<row.ColumnDefinitions.Count;i++)
            {
                string label=i==0?name:key!=null?"—":activity?new[]{"","Current","Last","Average"}[i]:i==1?"OK":"Failed";
                var field=Text(label,i==0||key==null?null:key+i,key==null||i==0);
                if(i>0)field.TextAlignment=TextAlignment.Right;
                Grid.SetColumn(field,i);
                row.Children.Add(field);
            }
            stack.Children.Add(row);
        }
        var model=Text("Connecting…","model");
        model.FontSize=14;
        model.FontWeight=FontWeights.Medium;
        stack.Children.Add(model);
        Metric("Status","state");
        Metric("Models","catalog");
        monitorModels=Text("",null,true);
        monitorModels.TextWrapping=TextWrapping.Wrap;
        monitorModels.Margin=new(0,0,0,6);
        stack.Children.Add(monitorModels);
        stack.Children.Add(EngineControls(monitor:true));
        var espRow=new DockPanel{Margin=new(0,2,0,2)};
        monitorEsp=EspButton();
        DockPanel.SetDock(monitorEsp,Dock.Right);
        espRow.Children.Add(monitorEsp);
        espRow.Children.Add(Text("ESP",null,true));
        stack.Children.Add(espRow);
        monitorEspHint=new TextBlock{FontSize=12,Foreground=Paint("#AAAAAA"),TextWrapping=TextWrapping.Wrap,
            Margin=new(0,0,0,6),Visibility=Visibility.Collapsed};
        stack.Children.Add(monitorEspHint);
        Metric("Session tokens","tokens");
        TableRow("Jobs",null);
        TableRow("Today","today");
        TableRow("Session","history");
        Heading("Hardware");
        Metric("GPU power","power","#7EBCE5");
        Metric("CPU","cpu","#62AAE5");
        Metric("CPU temp","cpuTemp","#86C89C");
        Metric("GPU","gpu","#62AAE5");
        Metric("GPU temp","gpuTemp","#86C89C");
        Metric("VRAM","vram","#70C4D1");
        Metric("RAM","ram","#70C4D1");
        foreach(string key in new[]{"cpuName","gpuName"})
        {
            var device=Text("",key,true);
            device.Margin=new(0,3,0,0);
            stack.Children.Add(device);
        }
        Heading("Model activity");
        Metric("Prompt","prompt");
        Metric("Last prompt","previous");
        Metric("Queue","queued");
        TableRow("",null,true);
        TableRow("Tokens/sec","speed",true);
        TableRow("Cache hit","hit",true);
        TableRow("Server ctx","server",true);
        Heading("LocDex");
        Metric("Active tasks","runner");
        Metric("Specialists","agents");
        Metric("Working set","workingSet");
        var note=Text("","stamp",true);
        note.Margin=new(0,10,0,0);
        note.TextWrapping=TextWrapping.Wrap;
        stack.Children.Add(note);
        panel.Children.Add(new ScrollViewer {Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        MonitorPane.Child=panel;
    }

    void UpdateMonitorSession()
    {
        if(!MonitorPane.IsVisible || WindowState==WindowState.Minimized || Preferences.IsVisible)
        {
            monitorSession?.Cancel();
            monitorSession=null;
            return;
        }
        if(monitorSession!=null || MonitorPane.Child==null)return;
        foreach(var item in monitorLabels.Values)item.Text="—";
        foreach(var item in monitorBars.Values)((ScaleTransform)item.RenderTransform).ScaleX=0;
        monitorLabels["stamp"].Text="Refreshing…";
        SetEsp(null);
        monitorSession=new();
        _=RunMonitor(monitorSession);
    }

    void DisplayCatalog(){
        if(!monitorLabels.TryGetValue("catalog",out var label))return;
        if(monitorModels!=null){
            monitorModels.Text=string.Join(Environment.NewLine,models);
            monitorModels.Visibility=models.Length==0?Visibility.Collapsed:Visibility.Visible;
        }
        label.Text=CatalogStatus;
        label.ToolTip=CurrentUpdate?.Config??label.Text;
    }

    async Task RunMonitor(CancellationTokenSource session)
    {
        var ct=session.Token;
        try
        {
            using var reader=new MonitorReader();
            var nextCatalog=DateTime.MinValue;
            while(!ct.IsCancellationRequested)
            {
                try
                {
                    int revision=espRevision,engineRevision=connectionRevision;
                    var sample=await Task.Run(()=>reader.Read(ct),ct);
                    if(ct.IsCancellationRequested)break;
                    if(revision==espRevision && engineRevision==connectionRevision && !espSaving){
                        SetEsp(sample.Esp);
                        ObserveEngine(sample.EngineOnline,engineRevision);
                    }
                    if(engineRevision!=connectionRevision)continue;
                    if(Basalt.Engine=="Basalt" && DateTime.UtcNow>=nextCatalog){
                        nextCatalog=DateTime.UtcNow.AddSeconds(10);
                        await RefreshCatalog(ct);
                        if(ct.IsCancellationRequested || engineRevision!=connectionRevision)continue;
                    }
                    SessionMetrics(sample.Values);
                    foreach(var (key,label) in monitorLabels)
                    {
                        if(key=="catalog"){DisplayCatalog();continue;}
                        string text=sample.Values.GetValueOrDefault(key,"—");
                        if(label.Text!=text)label.Text=text;
                        label.ToolTip=text;
                    }
                    foreach(var (key,bar) in monitorBars)
                        ((ScaleTransform)bar.RenderTransform).ScaleX=Math.Clamp(sample.Bars.GetValueOrDefault(key),0,1);
                }
                catch(Exception) when(!ct.IsCancellationRequested)
                {
                    if(!espSaving)SetEsp(null);
                    monitorLabels["stamp"].Text="Monitor unavailable · retrying";
                }
                await Task.Delay(2000,ct);
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
        catch(Exception) { if(!ct.IsCancellationRequested)monitorLabels["stamp"].Text="Monitor unavailable"; }
        finally
        {
            if(ReferenceEquals(session,monitorSession)) monitorSession=null;
            session.Dispose();
        }
    }
}

