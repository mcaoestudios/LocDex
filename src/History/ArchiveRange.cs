using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace LocDex;

public partial class Shell
{
    sealed class HistoryRow(ArchiveLine line,int number):DependencyObject
    {
        public string Role=>line.Role;
        public string Text=>line.Text;
        public int Number=>number;
        public string Label=>Number==0?"":"#"+Number;
        public static readonly DependencyProperty HighlightProperty=
            DependencyProperty.Register(nameof(Highlight),typeof(bool),typeof(HistoryRow));
        public bool Highlight {get=>(bool)GetValue(HighlightProperty);set=>SetValue(HighlightProperty,value);}
    }

    HistoryRow[] numbered=[];
    int rangeFirst,rangeLast,anchor;
    bool rangeCode,writingRange,showAfterDrag;
    DispatcherTimer? edgeTimer;

    void ContinueArchive(object sender,RoutedEventArgs e)
    {
        if(reading==null || numbered.Length==0)return;
        rangeCode=sender==ContinueCode;
        RangeApply.Content=rangeCode?"Copy to Code":"Copy to LocDex Chat";
        if(RangePanel.Visibility==Visibility.Visible)return;
        RangePanel.Visibility=Visibility.Visible;
        SetBounds(1,numbered.Length);
        (numbered.Length<=40?RangeAll:RangeLast).IsChecked=true;
    }

    void ClearRange()
    {
        EndDrag();
        RangePanel.Visibility=Visibility.Collapsed;
        HighlightRange(0,0);
        RangeAll.IsChecked=RangeLast.IsChecked=RangeCustom.IsChecked=false;
    }

    void CancelRange(object sender,RoutedEventArgs e)=>ClearRange();

    void HighlightRange(int first,int last)
    {
        // Change only the edges of the contiguous selection while dragging.
        void Mark(int from,int to,bool value)
        {
            for(int i=Math.Max(1,from);i<=to;i++)numbered[i-1].Highlight=value;
        }
        Mark(rangeFirst,Math.Min(rangeLast,first-1),false);
        Mark(Math.Max(rangeFirst,last+1),rangeLast,false);
        Mark(first,Math.Min(last,rangeFirst-1),true);
        Mark(Math.Max(first,rangeLast+1),last,true);
        rangeFirst=first;
        rangeLast=last;
    }

    void SetBounds(int first,int last)
    {
        writingRange=true;
        RangeStart.Text=first.ToString();
        RangeEnd.Text=last.ToString();
        writingRange=false;
        UpdateBounds();
    }

    void RangeChanged(object sender,RoutedEventArgs e)
    {
        if(!writingRange && RangePanel.Visibility==Visibility.Visible)UpdateBounds();
    }

    void UpdateBounds()
    {
        int count=numbered.Length;
        bool custom=RangeCustom.IsChecked==true;
        if(!showAfterDrag)RangeInputs.Visibility=custom?Visibility.Visible:Visibility.Collapsed;
        int first=RangeLast.IsChecked==true?Math.Max(1,count-39):1,last=count;
        if(custom)
        {
            int.TryParse(RangeStart.Text,out first);
            int.TryParse(RangeEnd.Text,out last);
        }
        bool valid=first>=1 && first<=last && last<=count;
        RangeApply.IsEnabled=valid;
        RangeCount.Text=valid?$"#{first}–#{last}  ·  {last-first+1:N0} of {count:N0}":
            $"Enter a range from 1 to {count}, in order";
        if(!valid)HighlightRange(0,0);
        else HighlightRange(first,last);
    }

    void StartRange(object sender,MouseButtonEventArgs e)
    {
        if(sender is not Grid {DataContext:HistoryRow {Number:>0} row} || panViewer!=null)return;
        if(RangeCustom.IsChecked!=true && e.OriginalSource is not TextBlock {Name:"NumberGrip"})return;
        if(anchor!=0 || numbered.Length==0)return;
        if(!ArchiveThread.CaptureMouse())return;
        e.Handled=true;
        // Keep the row under the pointer while a drag starts from the number gutter.
        showAfterDrag=RangePanel.Visibility!=Visibility.Visible || RangeInputs.Visibility!=Visibility.Visible;
        if(RangePanel.Visibility!=Visibility.Visible)
        {
            rangeCode=false;
            RangeApply.Content="Copy to LocDex Chat";
        }
        writingRange=true;
        RangeCustom.IsChecked=true;
        writingRange=false;
        anchor=row.Number;
        SetBounds(anchor,anchor);
        edgeTimer=new DispatcherTimer(TimeSpan.FromMilliseconds(32),DispatcherPriority.Input,EdgeTick,Dispatcher);
    }

    void ExtendRange(Point point)
    {
        var viewer=ArchiveReader;
        if(viewer.ActualHeight<2)return;
        var hit=viewer.InputHitTest(new Point(viewer.ActualWidth/2,Math.Clamp(point.Y,1,viewer.ActualHeight-1)));
        if(hit is not FrameworkElement {DataContext:HistoryRow {Number:>0} row})return;
        int first=Math.Min(anchor,row.Number),last=Math.Max(anchor,row.Number);
        if(first!=rangeFirst || last!=rangeLast)SetBounds(first,last);
    }

    void MoveRange(object sender,MouseEventArgs e)
    {
        if(anchor!=0 && e.LeftButton==MouseButtonState.Pressed)ExtendRange(e.GetPosition(ArchiveReader));
    }

    void EdgeTick(object? sender,EventArgs e)
    {
        if(anchor==0 || Mouse.LeftButton!=MouseButtonState.Pressed || !ArchiveThread.IsVisible){EndDrag();return;}
        var viewer=ArchiveReader;
        var point=Mouse.GetPosition(viewer);
        double step=point.Y<30?point.Y-30:Math.Max(0,point.Y-viewer.ActualHeight+30);
        if(step==0)return;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset+Math.Clamp(step,-60,60));
        ExtendRange(point);
    }

    void ReleaseRange(object sender,MouseButtonEventArgs e)
    {
        if(anchor==0)return;
        e.Handled=true;
        EndDrag();
    }

    void LostRange(object sender,MouseEventArgs e)
    {
        if(anchor!=0 && !ArchiveThread.IsMouseCaptured)EndDrag();
    }

    void EndDrag()
    {
        anchor=0;
        edgeTimer?.Stop();
        edgeTimer=null;
        if(ArchiveThread.IsMouseCaptured)ArchiveThread.ReleaseMouseCapture();
        if(showAfterDrag)
        {
            showAfterDrag=false;
            RangePanel.Visibility=RangeInputs.Visibility=Visibility.Visible;
        }
    }
}
