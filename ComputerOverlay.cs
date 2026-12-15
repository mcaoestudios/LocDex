using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;

namespace LocDex;

// Created and disposed on the Shell dispatcher. It must never take focus or intercept a click.
internal sealed class ComputerOverlay : IDisposable
{
    readonly Window window;
    readonly Canvas pointer=new(){Visibility=Visibility.Hidden,IsHitTestVisible=false};
    readonly HwndSource source;
    const int StopId=0x42AF;
    readonly Action stop;
    [DllImport("user32.dll")] static extern int GetWindowLong(nint h,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(nint h,int index,int value);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint h,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint h,int id);

    internal ComputerOverlay(Action stop)
    {
        this.stop=stop;
        var violet=Color.FromRgb(120,67,238);
        var lilac=Color.FromRgb(180,154,255);
        var teal=Color.FromRgb(20,196,173);
        var grid=new Grid {IsHitTestVisible=false};
        foreach(var edge in new[]{Dock.Left,Dock.Top,Dock.Right,Dock.Bottom})
        {
            bool horizontal=edge is Dock.Top or Dock.Bottom;
            // Mirror opposite edges so the glow always fades inward and corner colors meet.
            var start=edge is Dock.Right or Dock.Bottom ? new Point(1,1) : new Point(0,0);
            var across=new Point(1-start.X,start.Y);
            var down=new Point(start.X,1-start.Y);
            var bar=new Border {
                Background=new LinearGradientBrush(lilac,teal,start,horizontal?across:down)
                    {GradientStops={new GradientStop(violet,0.38)}},
                OpacityMask=new LinearGradientBrush(Colors.Black,Colors.Transparent,start,horizontal?down:across),
                HorizontalAlignment=horizontal?HorizontalAlignment.Stretch:edge==Dock.Left?HorizontalAlignment.Left:HorizontalAlignment.Right,
                VerticalAlignment=!horizontal?VerticalAlignment.Stretch:edge==Dock.Top?VerticalAlignment.Top:VerticalAlignment.Bottom
            };
            if(horizontal)bar.Height=54;else bar.Width=22;
            grid.Children.Add(bar);
        }
        var halo=new Border {Width=86,Height=86,
            Background=new RadialGradientBrush(new GradientStopCollection {
                new(lilac,0),new(teal,0.28),new(Color.FromArgb(125,120,67,238),0.58),
                new(Color.FromArgb(0,120,67,238),1)}) {Opacity=0.68}};
        Canvas.SetLeft(halo,-43);
        Canvas.SetTop(halo,-43);
        pointer.Children.Add(halo);
        pointer.Children.Add(new System.Windows.Shapes.Path {
            Data=Geometry.Parse("M 0,0 L 4,25 L 10,18 L 15,28 L 20,25 L 15,16 L 24,15 Z"),
            Fill=new LinearGradientBrush(violet,teal,65),Stroke=Brushes.White,StrokeThickness=1.7,
            StrokeLineJoin=PenLineJoin.Round,Effect=new DropShadowEffect {BlurRadius=6,ShadowDepth=1}
        });
        var layer=new Canvas();
        layer.Children.Add(pointer);
        grid.Children.Add(layer);
        grid.Children.Add(new Border {
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,
            Background=new SolidColorBrush(violet),BorderBrush=new LinearGradientBrush(lilac,teal,0),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Margin=new Thickness(0,28,0,0),
            Padding=new Thickness(17,10,17,10),Effect=new DropShadowEffect{Color=teal,BlurRadius=20,ShadowDepth=0},
            Child=new TextBlock {Text="LocDex is using your computer   ·   Esc to cancel",FontSize=15,
                FontWeight=FontWeights.SemiBold,Foreground=Brushes.White}
        });
        window=new Window {WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
            Background=Brushes.Transparent,Topmost=true,ShowActivated=false,ShowInTaskbar=false,Focusable=false,
            Left=SystemParameters.VirtualScreenLeft,Top=SystemParameters.VirtualScreenTop,
            Width=SystemParameters.VirtualScreenWidth,Height=SystemParameters.VirtualScreenHeight,Content=grid};
        var h=new WindowInteropHelper(window).EnsureHandle();
        source=HwndSource.FromHwnd(h)!;
        SetWindowLong(h,-20,GetWindowLong(h,-20)|0x080000A0);
        source.AddHook(Hook);
        if(!RegisterHotKey(h,StopId,0x4000,27))
        {
            window.Close();
            throw new InvalidOperationException("Escape is unavailable.");
        }
        try
        {
            window.Show();
        }
        catch {Dispose();throw;}
    }

    internal void PointAt(int x,int y)=>window.Dispatcher.Invoke(()=>{
        var p=window.PointFromScreen(new Point(x,y));
        void Move(DependencyProperty property,double value)
        {
            var old=(double)pointer.GetValue(property);
            pointer.SetValue(property,value);
            if(double.IsFinite(old))
                pointer.BeginAnimation(property,new DoubleAnimation(old,value,TimeSpan.FromMilliseconds(80))
                    {FillBehavior=FillBehavior.Stop});
        }
        Move(Canvas.LeftProperty,p.X);
        Move(Canvas.TopProperty,p.Y);
        pointer.Visibility=Visibility.Visible;
    });

    nint Hook(nint h,int msg,nint w,nint l,ref bool handled)
    {
        if(msg==0x312 && w==StopId){handled=true;stop();}
        return 0;
    }

#if COMPUTER_TEST
    internal void TestEscape()
    {
        bool handled=false;
        Hook(source.Handle,0x312,StopId,27<<16,ref handled);
    }
#endif

    public void Dispose()
    {
        UnregisterHotKey(source.Handle,StopId);
        source.RemoveHook(Hook);
        window.Close();
    }
}
