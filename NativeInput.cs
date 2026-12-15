using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Drawing;

namespace LocDex;

internal static class NativeInput
{
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Bounds(int Left,int Top,int Right,int Bottom)
    {
        internal int Width=>Right-Left;
        internal int Height=>Bottom-Top;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Mouse { public int X,Y,Data; public uint Flags,Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Keyboard { public ushort Key,Scan; public uint Flags,Time; public nuint Extra; }
    [StructLayout(LayoutKind.Explicit)]
    struct Payload { [FieldOffset(0)]public Mouse Mouse; [FieldOffset(0)]public Keyboard Keyboard; }
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint Type; public Payload Data; }

    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h,int attribute,out Bounds rect,int size);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint h,int kind);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    [DllImport("user32.dll")] static extern nint SetThreadDpiAwarenessContext(nint context);
    [StructLayout(LayoutKind.Sequential)]
    struct LastInput { public uint Size,Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
    internal static uint InputStamp()
    {
        var info=new LastInput {Size=8};
        if(!GetLastInputInfo(ref info))throw new InvalidOperationException();
        return info.Time;
    }

    internal static Bounds Rect(nint h)
    {
        Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(h,9,out var r,16));
        return r;
    }

    internal static void Activate(nint h,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(GetForegroundWindow()!=h)SetForegroundWindow(h);
        for(int i=0;i<20 && GetForegroundWindow()!=h;i++)Thread.Sleep(15);
        Check(h,ct);
    }

    static void Check(nint h,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(GetForegroundWindow()!=h || GetAsyncKeyState(27)<0)
            throw new InvalidOperationException("Lost focus or interrupted.");
    }

    internal static AutomationElement? Focus(nint h,int pid)
    {
        var e=AutomationElement.FocusedElement;
        if(e==null || e.Current.ProcessId!=pid || e.Current.IsPassword)return null;
        var parent=e;
        for(int n=0;n<40 && parent!=null;n++,parent=TreeWalker.RawViewWalker.GetParent(parent))
            if(parent.Current.NativeWindowHandle==h)return e;
        return null;
    }

    static void Send(params Input[] events)
    {
        if(SendInput((uint)events.Length,events,Marshal.SizeOf<Input>())!=events.Length)
            throw new InvalidOperationException("Input was refused.");
    }

    static Input Key(ushort code,bool unicode,bool up)=>new(){Type=1,Data=new(){Keyboard=new(){
        Key=unicode?(ushort)0:code,Scan=unicode?code:(ushort)0,
        Flags=(unicode?4u:code is >=33 and <=40 or 45 or 46?1u:0u)|(up?2u:0u)}}};

    static void Idle()
    {
        foreach(int k in new[]{1,2,4,16,17,18,91,92})
            if(GetAsyncKeyState(k)<0)throw new InvalidOperationException("Release mouse and modifiers.");
    }

    internal static void Type(nint h,int pid,AutomationElement focus,ushort[]? chord,string text,CancellationToken ct)
    {
        Activate(h,ct);
        if(Focus(h,pid) is not {} now || !Automation.Compare(focus,now))throw new InvalidOperationException();
        Idle();
        Check(h,ct);
        if(chord!=null)
        {
            Send(chord.Select(k=>Key(k,false,false)).Concat(chord.Reverse().Select(k=>Key(k,false,true))).ToArray());
            return;
        }
        foreach(var chunk in text.Chunk(16))
        {
            if(!focus.Current.HasKeyboardFocus || focus.Current.IsPassword)throw new InvalidOperationException();
            Check(h,ct);
            Send(chunk.SelectMany(c=>new[]{Key(c,true,false),Key(c,true,true)}).ToArray());
        }
    }

    [DllImport("user32.dll")] static extern bool ScreenToClient(nint h,ref Point p);
    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint h,uint message,nuint w,nint l,
        uint flags,uint timeout,out nuint result);

    // Address only the selected client. Never synthesize system mouse input.
    internal static void Pointer(nint h,Bounds rect,string action,int x,int y,int endX,int endY,int delta,
        Action<int,int>? pointAt,CancellationToken ct)
    {
        var previous=SetThreadDpiAwarenessContext(-4);
        try
        {
            Point Target(int a,int b)
            {
                var p=new Point(rect.Left+a,rect.Top+b);
                Check(h,ct);
                if(a<0 || b<0 || a>=rect.Width || b>=rect.Height || Rect(h)!=rect ||
                    GetAncestor(WindowFromPoint(p),2)!=h)throw new InvalidOperationException("Point outside target.");
                return p;
            }
            var start=Target(x,y);
            var client=WindowFromPoint(start);
            if(client==0 || GetAncestor(client,2)!=h)throw new InvalidOperationException();
            void Message(uint code,Point p,nuint state=0)
            {
                if(GetAncestor(client,2)!=h || (code!=0x20A && !ScreenToClient(client,ref p)))
                    throw new InvalidOperationException();
                int location=(p.X&65535)|(p.Y<<16);
                if(SendMessageTimeoutW(client,code,state,location,0x22,500,out _)==0)
                    throw new InvalidOperationException("Window did not respond.");
            }
            var end=action=="drag"?Target(endX,endY):start;
            pointAt?.Invoke(start.X,start.Y);
            Thread.Sleep(90);
            Target(x,y);
            if(action=="move")return;
            var element=AutomationElement.FromPoint(new System.Windows.Point(start.X,start.Y));
            var root=AutomationElement.FromHandle(h);
            var chain=new List<AutomationElement>();
            for(var e=element;e!=null && chain.Count<40;e=TreeWalker.RawViewWalker.GetParent(e))
            {
                if(e.Current.IsPassword || e.Current.ProcessId!=root.Current.ProcessId)throw new InvalidOperationException();
                chain.Add(e);
                if(Automation.Compare(e,root))break;
            }
            if(chain.Count==0 || !Automation.Compare(chain[^1],root))throw new InvalidOperationException();
            foreach(var e in chain)
            {
                Target(x,y);
                if(action=="click")
                {
                    if(e.Current.ControlType==ControlType.Edit && e.Current.IsKeyboardFocusable)
                    {
                        e.SetFocus();
                        if(e.TryGetCurrentPattern(TextPattern.Pattern,out var value))
                            ((TextPattern)value).RangeFromPoint(new System.Windows.Point(start.X,start.Y)).Select();
                        return;
                    }
                    var primary=DesktopPatterns.Actions(e).FirstOrDefault(a=>a is "invoke" or "toggle" or "select");
                    if(primary!=null){DesktopPatterns.Apply(e,primary,"");return;}
                }
                if(action=="drag" && e.Current.BoundingRectangle.Contains(end.X,end.Y) &&
                    e.TryGetCurrentPattern(TextPattern.Pattern,out var pattern))
                {
                    var text=(TextPattern)pattern;
                    var a=text.RangeFromPoint(new System.Windows.Point(start.X,start.Y));
                    var b=text.RangeFromPoint(new System.Windows.Point(end.X,end.Y));
                    const System.Windows.Automation.Text.TextPatternRangeEndpoint first=System.Windows.Automation.Text.TextPatternRangeEndpoint.Start;
                    if(a.CompareEndpoints(first,b,first)>0)(a,b)=(b,a);
                    a.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.End,b,first);
                    pointAt?.Invoke(end.X,end.Y);
                    Target(endX,endY);
                    a.Select();
                    return;
                }
                if(action=="scroll" && e.TryGetCurrentPattern(ScrollPattern.Pattern,out var scroll) &&
                    ((ScrollPattern)scroll).Current.VerticallyScrollable)
                {
                    for(int i=0;i<Math.Abs(delta);i+=120)
                    {
                        Target(x,y);
                        ((ScrollPattern)scroll).Scroll(ScrollAmount.NoAmount,delta>0?ScrollAmount.SmallIncrement:ScrollAmount.SmallDecrement);
                    }
                    return;
                }
            }
            Message(0x200,start);
            if(action=="scroll"){Message(0x20A,start,(uint)(-delta<<16));return;}
            if(action is not ("click" or "drag"))throw new InvalidOperationException();
            var last=start;
            Message(0x201,start,1);
            try
            {
                if(action=="click")return;
                for(int i=1;i<=24;i++)
                {
                    Thread.Sleep(12);
                    last=Target(x+(endX-x)*i/24,y+(endY-y)*i/24);
                    pointAt?.Invoke(last.X,last.Y);
                    Message(0x200,last,1);
                }
            }
            finally {Message(0x202,last);}
        }
        finally {SetThreadDpiAwarenessContext(previous);}
    }
}
