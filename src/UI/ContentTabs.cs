using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    sealed class ContentState
    {
        public bool Visible, Full;
        public double Ratio=.48;
        public int Index;
        public readonly List<ContentPage> Items=[];
        public readonly List<ContentPage> Closed=[];
    }
    sealed class ContentPage
    {
        public string Title="New tab";
        public string? Text;
        public string? ImagePath;
        public string Filter="";
        public bool Customizing,SidebarPin;
        public string? Tool;
        public ResearchView? Browser;
        public Uri? Address;
        public string Draft="";

        public readonly Chat SideChat=new("",[]){Temporary=true};
        public List<Turn> SideMessages=>SideChat.Turns;
        public Action? RefreshSide;
    }
    readonly Dictionary<Chat,ContentState> panes=new(ReferenceEqualityComparer.Instance);
    ContentState Pane
    {
        get
        {
            if(!panes.TryGetValue(Current,out var state))
                panes[Current]=state=new ContentState();
            return state;
        }
    }
    void SizeContent()
    {
        if(position<0 || !IsInitialized) return;
        bool visible=Pane.Visible;
        bool split=visible && !Pane.Full && SplitHost.ActualWidth>=704;
        bool contentOnly=visible && !split;
        Workspace.Visibility=contentOnly || SplitHost.Visibility==Visibility.Collapsed ? Visibility.Collapsed : Visibility.Visible;
        ContentPane.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        Divider.Visibility=split?Visibility.Visible:Visibility.Collapsed;
        double ratio=Math.Clamp(Pane.Ratio, .34, .66);
        ChatColumn.MinWidth=split?370:0;
        ContentColumn.MinWidth=split?308:0;
        ChatColumn.Width=new GridLength(contentOnly?0:1-ratio,GridUnitType.Star);
        ContentColumn.Width=new GridLength(visible?ratio:0,GridUnitType.Star);
        FullView.Content=new System.Windows.Shapes.Path {Stroke=Brushes.White,StrokeThickness=1.4,Data=Geometry.Parse(contentOnly?"M0,4 H4 V0 M8,12 V8 H12":"M8,0 H12 V4 M0,8 V12 H4")};
        FullView.ToolTip=contentOnly?(SplitHost.ActualWidth<704?"Focus Chat":"Restore split view"):"Enter full view";
        TabSwitch.ToolTip=visible?(Pane.Full && SplitHost.ActualWidth>=704?"Enter split view":"Hide tabs"):"Show tabs";
        System.Windows.Automation.AutomationProperties.SetName(TabSwitch,(string)TabSwitch.ToolTip);
    }
    void SplitResized(object sender,SizeChangedEventArgs e)=>SizeContent();
    void SplitMoved(object sender,System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        Pane.Ratio=ContentColumn.ActualWidth/Math.Max(1,ChatColumn.ActualWidth+ContentColumn.ActualWidth);
    }
    void TabsClick(object sender,RoutedEventArgs e)
    {
        if(!Pane.Visible && research!=null && Current==researchChat){ShowResearch();return;}
        if(Pane.Visible && Pane.Full && SplitHost.ActualWidth>=704) Pane.Full=false;
        else { Pane.Visible=!Pane.Visible; Pane.Full=false; }
        DrawTabs();
    }
    void ExpandContent(object sender,RoutedEventArgs e)
    {
        if(SplitHost.ActualWidth<704) {Pane.Visible=false;Pane.Full=false;}
        else Pane.Full=!Pane.Full;
        DrawTabs();
    }
    void AddContent(object sender,RoutedEventArgs e)=>NewTab();
    void NewTab()
    {
        Pane.Visible=true;
        Pane.Items.Add(new());
        Pane.Index=Pane.Items.Count-1;
        DrawTabs();
    }
    void StepTab(int delta)
    {
        if(!Pane.Visible || Pane.Items.Count<2) return;
        Pane.Index=(Pane.Index+Pane.Items.Count+delta)%Pane.Items.Count;
        DrawTabs();
    }
    void CloseContent(int index)
    {
        if(index<0 || index>=Pane.Items.Count) return;
        if(Pane.Items[index]==researchPage){Active(Current.Turns)?.Stop();EndResearch();return;}
        Pane.Items[index].Browser?.Dispose();
        Pane.Items[index].Browser=null;
        bool pinned=Pane.Items[index].SidebarPin;
        Pane.Items[index].SidebarPin=false;
        Pane.Closed.Add(Pane.Items[index]);
        if(Pane.Closed.Count>10)Pane.Closed.RemoveAt(0);
        Pane.Items.RemoveAt(index);
        if(pinned)RefreshHistory();
        if(Pane.Index>index) Pane.Index--;
        Pane.Index=Math.Max(0,Math.Min(Pane.Index,Pane.Items.Count-1));
        if(Pane.Items.Count==0) Pane.Visible=Pane.Full=false;
        DrawTabs();
    }
    void HideContentClick(object sender,RoutedEventArgs e)
    {
        Pane.Visible=Pane.Full=false;DrawTabs();Prompt.Focus();
    }
    void ToggleFullView()
    {
        Pane.Full=!Pane.Visible || !Pane.Full;
        Pane.Visible=true;
        DrawTabs();
    }
    void ReopenTab()
    {
        if(Pane.Closed.Count==0)return;
        Pane.Visible=true;
        Pane.Items.Add(Pane.Closed[^1]);
        Pane.Closed.RemoveAt(Pane.Closed.Count-1);
        Pane.Index=Pane.Items.Count-1;
        DrawTabs();
    }
    void ShowTabMenu(Button anchor,int index)
    {
        var tab=Pane.Items[index];
        Popup(anchor,[
            (tab.SidebarPin?"Unpin from sidebar":"Pin to sidebar",tab==researchPage?null:()=>{
                tab.SidebarPin=!tab.SidebarPin;
                RefreshHistory();
            }),
            ("-",null),
            ("Close",()=>CloseContent(index)),
            ("Close other tabs",Pane.Items.Count<=1?null:()=> {
                for(int j=Pane.Items.Count-1;j>=0;j--) if(j!=index)CloseContent(j);
            }),
            ("Close tabs to the right",index+1>=Pane.Items.Count?null:()=>{
                while(Pane.Items.Count>index+1) CloseContent(Pane.Items.Count-1);
            }),
            ("Close all tabs",()=>{while(Pane.Items.Count>0)CloseContent(Pane.Items.Count-1);}),
            ("-",null),("Reopen closed tab",Pane.Closed.Count>0?ReopenTab:null)]);
    }
    void SidebarTabs(){
        foreach(var page in Pane.Items.Where(p=>p.SidebarPin)){
            var row=Row("\uE718",page.Title,()=>{
                int index=Pane.Items.IndexOf(page);
                if(index<0)return;
                Pane.Index=index;Pane.Visible=true;DrawTabs();
            },"Open pinned tab · "+page.Title);
            row.MouseRightButtonUp+=(_,e)=>{
                e.Handled=true;
                int index=Pane.Items.IndexOf(page);
                if(index>=0)ShowTabMenu(row,index);
            };
            History.Children.Add(row);
        }
    }
    void DrawTabs()
    {
        if(position<0) return;
        Tabs.Children.Clear();
        TabPage.Content=null;
        if(Pane.Visible && SummaryPane.Visibility==Visibility.Visible && Desk.ActualWidth<820)
            HideSummaryForNavigation();
        SizeContent();
        TabSwitch.Background=Pane.Visible?Paint("#353535"):Brushes.Transparent;
        if(!Pane.Visible) return;
        if(Pane.Items.Count==0) Pane.Items.Add(new());
        foreach(var page in Pane.Items)
        {
            int index=Tabs.Children.Count;
            var header=new DockPanel();
            var row=new Border {Child=header,CornerRadius=new(10),Width=252,Margin=new(0,0,4,0),
                Background=index==Pane.Index?Paint("#2B2B2B"):Brushes.Transparent};
            var close=new Button {Content="×",ToolTip="Close tab (Ctrl+W)",Width=32,Padding=new(0),Foreground=Paint("#B4B4B4")};
            close.Click+=(_,_)=>CloseContent(index);
            DockPanel.SetDock(close,Dock.Right);
            header.Children.Add(close);
            var b=Row(page.Title=="New tab"?"\uE710":"\uE8A5",page.Title,()=>{Pane.Index=index;DrawTabs();});
            b.MouseRightButtonUp+=(_,e)=>{
                e.Handled=true;
                ShowTabMenu(b,index);
            };
            header.Children.Add(b);
            Tabs.Children.Add(row);
            if(index==Pane.Index) row.Loaded+=(_,_)=>row.BringIntoView();
        }
        var active=Pane.Items[Pane.Index];
        NewContent.Visibility=active.Tool==null && active.Text==null && active.ImagePath==null?Visibility.Collapsed:Visibility.Visible;
        if(active.Tool=="Browser")TabPage.Content=active.Browser??=ResearchView.Open(active.Address!);
        else if(active.Tool!=null) TabPage.Content=ToolContent(active);
        else if(active.Text!=null)
            TabPage.Content=new TextBox {Text=active.Text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontFamily=new("Consolas"),FontSize=12,Padding=new(10)};
        else if(active.ImagePath!=null)
            TabPage.Content=Thumbnail(active.ImagePath,1400) is { } image ? new Image {Source=image,Stretch=Stretch.Uniform}
                : new TextBlock {Text="Picture unavailable"};
        else TabPage.Content=TabLauncher(active);
    }
    void OpenContent(string name,string? text,string? imagePath=null)
    {
        if(Pane.Items.Count==0 || Pane.Items[Pane.Index].Tool!=null || Pane.Items[Pane.Index].Text!=null || Pane.Items[Pane.Index].ImagePath!=null)
        {
            Pane.Items.Add(new());
            Pane.Index=Pane.Items.Count-1;
        }
        Pane.Visible=true;
        Pane.Items[Pane.Index]=new ContentPage {Title=name,Text=text,ImagePath=imagePath};
        DrawTabs();
    }
    void PreviewFile(string path)
    {
        try
        {
            if(Thumbnail(path,32)!=null) {OpenContent(Path.GetFileName(path),null,path);return;}
            using var reader=File.OpenText(path);
            var chars=new char[131073];
            int n=reader.ReadBlock(chars,0,chars.Length);
            if(Array.IndexOf(chars,'\0',0,n)>=0) {desktop.Notice(this,"Choose a text file or a supported picture.","Preview unavailable");return;}
            var text=new string(chars,0,Math.Min(n,131072));
            if(n==chars.Length) text+="\n\n[Preview truncated after 131,072 characters]";
            OpenContent(Path.GetFileName(path),text);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {desktop.Notice(this,ex.Message,"Unable to open file");}
    }
}
