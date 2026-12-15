using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace LocDex;

public partial class Shell
{
    ScrollViewer? panViewer;
    DispatcherTimer? panTimer;
    double panOrigin;
    bool panDragged;
    Cursor? previousCursor;

    void EnablePan(ScrollViewer viewer)
    {
        viewer.PreviewMouseDown-=PanDown;
        viewer.PreviewMouseDown+=PanDown;
    }

    void PanDown(object sender,MouseButtonEventArgs e)
    {
        if(panViewer!=null)
        {
            StopPan();
            e.Handled=true;
            return;
        }
        var viewer=(ScrollViewer)sender;
        if(e.ChangedButton!=MouseButton.Middle || viewer.ScrollableHeight<=0)return;
        if(!viewer.CaptureMouse())return;
        e.Handled=true;
        panOrigin=Mouse.GetPosition(viewer).Y;
        panDragged=false;
        panViewer=viewer;
        previousCursor=viewer.Cursor;
        viewer.Cursor=Cursors.ScrollNS;
        viewer.PreviewMouseUp+=PanUp;
        viewer.PreviewMouseWheel+=PanWheel;
        viewer.LostMouseCapture+=PanLost;
        panTimer=new DispatcherTimer(TimeSpan.FromMilliseconds(16),DispatcherPriority.Input,PanTick,Dispatcher);
    }

    static double PanStep(double distance)=>Math.Sign(distance)*Math.Clamp((Math.Abs(distance)-5)*0.14,0,85);

    void PanTick(object? sender,EventArgs e)
    {
        var viewer=panViewer;
        if(viewer==null || !viewer.IsVisible || !viewer.IsMouseCaptured){StopPan();return;}
        var step=PanStep(Mouse.GetPosition(viewer).Y-panOrigin);
        viewer.Cursor=step<0?Cursors.ScrollN:step>0?Cursors.ScrollS:Cursors.ScrollNS;
        if(step==0)return;
        panDragged=true;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset+step);
    }

    void PanUp(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Middle)return;
        e.Handled=true;
        // A stationary click latches auto-scroll. A held drag ends on release.
        if(panDragged || PanStep(e.GetPosition(panViewer).Y-panOrigin)!=0)StopPan();
    }

    void PanWheel(object sender,MouseWheelEventArgs e)=>StopPan();
    void PanLost(object sender,MouseEventArgs e)=>StopPan();

    void StopPan()
    {
        if(panViewer is not { } viewer)return;
        panViewer=null;
        panTimer?.Stop();
        panTimer=null;
        viewer.PreviewMouseUp-=PanUp;
        viewer.PreviewMouseWheel-=PanWheel;
        viewer.LostMouseCapture-=PanLost;
        viewer.Cursor=previousCursor;
        if(viewer.IsMouseCaptured)viewer.ReleaseMouseCapture();
    }
}
