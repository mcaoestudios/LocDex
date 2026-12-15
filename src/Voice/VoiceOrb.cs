using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace LocDex;

// All geometry is in a 460 DIP square. Only the active call drives the animation.
public sealed class VoiceOrb : FrameworkElement
{
    internal enum Phase { Listening, Thinking, Speaking, Muted }
    internal Phase State {get;private set;}
    readonly DispatcherTimer frames=new(DispatcherPriority.Background);
    readonly Stopwatch clock=new();
    double time,drive,energy;
    internal bool Running=>frames.IsEnabled;
    static Color Hex(string value)=>(Color)ColorConverter.ConvertFromString("#"+value);
    static Brush Gradient(bool radial,params (double at,string color)[] colors)
    {
        GradientBrush b=radial?new RadialGradientBrush():new LinearGradientBrush{StartPoint=new(.09,.92),EndPoint=new(.91,.08)};
        foreach(var (at,c) in colors)b.GradientStops.Add(new(Hex(c),at));
        b.Freeze();return b;
    }
    static readonly Brush Halo=Gradient(true,(0,"44373FAB"),(.52,"388166FA"),(.72,"153F9DDD"),(1,"00181818"));
    static readonly Brush Glass=Gradient(false,(0,"9769FF"),(.18,"462886"),(.44,"1B1641"),(.62,"091F34"),(.86,"0C756F"),(1,"67F8DC"));
    static readonly Brush Tint=Gradient(true,(0,"00111A30"),(.76,"00111A30"),(.91,"18051032"),(.98,"4268BAFF"),(1,"98E2FBFF"));
    static readonly Brush Violet=Gradient(true,(0,"E7C395FF"),(.38,"A0723DF9"),(1,"007F40EE"));
    static readonly Brush Mint=Gradient(true,(0,"EA5EFCDC"),(.45,"A417C4B2"),(1,"0014C4AD"));
    static readonly Brush Cobalt=Gradient(true,(0,"C65082FF"),(1,"004965FF"));
    static readonly Brush Veil=Gradient(false,(0,"00C08FFF"),(.19,"AAB28AFF"),(.39,"FFE2CFFF"),(.56,"9884A9FF"),(.78,"C45BFFEE"),(1,"0023E0D9"));
    static readonly Brush Silk=Gradient(false,(0,"007D47FF"),(.18,"DE855CFF"),(.38,"C09775FE"),(.58,"FFA4FFF9"),(.77,"F743F7DA"),(1,"0000FFC4"));
    static readonly Brush Edge=Gradient(false,(0,"A4FBCFFF"),(.25,"70D4BFFF"),(.51,"107879FF"),(.76,"80AEFFF8"),(1,"D2D5FFF7"));
    static readonly EllipseGeometry Sphere=new(new Point(0,0),132,132);
    static readonly Pen Rim=new(Edge,1.35);
    static readonly Pen[] Strands=MakePens();

    static Pen[] MakePens()
    {
        var pens=new Pen[6];
        for(int i=0;i<pens.Length;i++){
            pens[i]=new Pen(i%2==0?Veil:Silk,i<2?.7:i<4?2:12);
            pens[i].Freeze();
        }
        return pens;
    }

    public VoiceOrb()
    {
        frames.Tick+=(_,_)=>{
            double dt=Math.Min(.1,clock.Elapsed.TotalSeconds);
            clock.Restart();
            time+=dt*(State==Phase.Thinking?1.9:State==Phase.Speaking?1.45:.82);
            energy+=(drive-energy)*(1-Math.Exp(-dt*(drive>energy?16:6)));
            drive*=Math.Exp(-dt*4);
            InvalidateVisual();
        };
        IsVisibleChanged+=(_,_)=>Refresh();
        Unloaded+=(_,_)=>frames.Stop();
        Loaded+=(_,_)=>Refresh();
    }

    internal void SetPhase(Phase state)
    {
        State=state;drive=energy=0;
        Refresh();InvalidateVisual();
    }
    internal void Pulse(double value)=>drive=Math.Max(drive,Math.Clamp(value,0,1));

    void Refresh()
    {
        if(!IsVisible || !IsLoaded || State==Phase.Muted || !SystemParameters.ClientAreaAnimation)
        {
            frames.Stop();clock.Reset();return;
        }
        frames.Interval=TimeSpan.FromMilliseconds(State==Phase.Listening?42:33);
        clock.Restart();frames.Start();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double t=time,beat=energy;
        double scale=State==Phase.Muted?.86:State==Phase.Thinking?.94+.026*Math.Sin(2*t):
            1+.022*Math.Sin(t*2)+.105*beat;
        dc.PushTransform(new TranslateTransform(230,230));
        dc.PushTransform(new ScaleTransform(scale,scale));
        dc.PushOpacity(State==Phase.Muted?.4:1);
        dc.DrawEllipse(Halo,null,new(),221,221);
        dc.DrawEllipse(Glass,null,new(),132,132);
        dc.PushClip(Sphere);
        dc.PushTransform(new RotateTransform(State==Phase.Thinking?25*t:9*Math.Sin(t*.8)));
        dc.DrawEllipse(Violet,null,new(-53+24*Math.Cos(t),64+20*Math.Sin(t)),135,108);
        dc.DrawEllipse(Mint,null,new(57+24*Math.Sin(t),-70+19*Math.Cos(t)),119,108);
        dc.DrawEllipse(Cobalt,null,new(31*Math.Sin(t),13*Math.Cos(t)),114,88);
        // Sweep two folded translucent sheets through the sphere. The outer fibres
        // converge at the silhouette, leaving depth between the two crests.
        for(int layer=0;layer<2;layer++)
        {
            double dir=layer==0?1:-1;
            double bend=dir*(42+14*Math.Sin(t+layer)+beat*35);
            double shift=dir*(22+19*Math.Cos(t*1.2+layer));
            for(int i=-2;i<=32;i++)
            {
                double f=Math.Max(0,i)/32d;
                double y=shift+dir*f*94;
                var curve=new StreamGeometry();
                using(var g=curve.Open())
                {
                    g.BeginFigure(new(-151,18*dir+15*Math.Sin(t)),false,false);
                    g.BezierTo(new(-98,y-bend*2.55),new(-64+f*34,y+bend),new(0,y*.68),true,true);
                    g.BezierTo(new(64-f*34,y*.36-bend),new(104,y-bend*2.25),new(151,-10*dir+15*Math.Cos(t)),true,true);
                }
                curve.Freeze();
                dc.PushOpacity(i==-2?.14:i==-1?.47:i==0?.96:.1+.33*Math.Pow(1-f,2));
                dc.DrawGeometry(null,Strands[layer+(i==-2?4:i==-1?2:0)],curve);
                dc.Pop();
            }
        }
        dc.Pop();dc.Pop();
        dc.DrawEllipse(Tint,Rim,new(),132,132);
        dc.Pop();dc.Pop();dc.Pop();
    }
}
