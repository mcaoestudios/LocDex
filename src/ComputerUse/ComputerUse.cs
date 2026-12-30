using System.IO;
using System.Text.Json;
using System.Windows.Automation;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LocDex;

// One instance per generation. Never accept a model-supplied HWND.
internal sealed class ComputerUse
{
    sealed record Window(AutomationElement Root,int Pid,int Handle,string Title,string App);
    sealed record Control(Window Owner,AutomationElement Element,string Type,string Name,string? Value,string[] Actions);
    readonly Dictionary<int,Window> windows=[];
    readonly Dictionary<int,Control> controls=[];
    int serial;
    internal Action<int,int>? PointAt;
    internal Func<bool>? BrowserAutomationAllowed;
    internal sealed class BrowserPermissionException : InvalidOperationException
    {
        internal BrowserPermissionException():base("Browser automation is off. Enable Browser automation in Settings → Web & browser before interacting with a browser. Do not retry through commands or another tool."){}
    }
    static bool BrowserWindow(Window window)
    {
        // Identify the actual target process, never a model-supplied application label.
        string app=window.App.ToLowerInvariant();
        return app is "chrome" or "msedge" or "firefox" or "brave" or "opera" or "vivaldi" or "chromium"
            or "arc" or "zen" or "waterfox" or "librewolf" or "floorp" or "thorium" or "duckduckgo" or "iexplore"
            or "browser" or "mullvadbrowser" or "palemoon";
    }
    internal bool Sensitive(JsonElement args)
    {
        var op=args.GetProperty("action").GetString();
        if(op=="press_key")return ComputerKeys.Parse(args.GetProperty("key").GetString()!)[^1]==46;
        if(op is not ("invoke" or "toggle" or "select"))return false;
        var name=controls[args.GetProperty("id").GetInt32()].Name;
        return System.Text.RegularExpressions.Regex.IsMatch(name,
            @"\b(delete|erase|remove|send|publish|pay|purchase|buy|submit|transfer|uninstall|discard)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
    sealed record Snapshot(int Id,Window Owner,NativeInput.Bounds Rect,AutomationElement? Focus,string FocusName,bool Pixels,uint Stamp);
    Snapshot? latest;
    byte[]? image;
    internal byte[]? TakeImage()=>Interlocked.Exchange(ref image,null);
    internal void Reset(){
        windows.Clear();
        controls.Clear();
        latest=null;
        image=null;
    }
#if COMPUTER_TEST || FLOW_TEST
    internal static int TestProcess;
#endif

    static string Clip(string s,int limit)=>s.Length<=limit?s:s[..limit]+"…";
    static InvalidDataException Invalid()=>new("Unavailable computer target.");
    static string Label(Window w)=>$"{w.App} (PID {w.Pid}, window {w.Handle})\nTitle: {JsonSerializer.Serialize(w.Title)}";

    internal (string Description,Func<string> Run) Prepare(JsonElement args,CancellationToken ct,bool vision)
    {
        var op=args.GetProperty("action").GetString()??throw Invalid();
        Window? target=null;
        if(op is not ("list_windows" or "get_window_state" or "screenshot"))
        {
            int id=args.GetProperty("id").GetInt32();
            if(op is "press_key" or "type_text" or "click" or "move" or "drag" or "scroll")
                target=latest is {} snapshot && snapshot.Id==id?snapshot.Owner:throw Invalid();
            else target=controls.TryGetValue(id,out var control)?control.Owner:throw Invalid();
        }
        void CheckPermission(){
            ct.ThrowIfCancellationRequested();
            if(target!=null && BrowserWindow(target) && BrowserAutomationAllowed?.Invoke()!=true)
                throw new BrowserPermissionException();
        }
        CheckPermission();
        var plan=PrepareCore(args,ct,vision);
        return (plan.Description,()=>{CheckPermission();return plan.Run();});
    }

    (string Description,Func<string> Run) PrepareCore(JsonElement args,CancellationToken ct,bool vision)
    {
        var op=args.GetProperty("action").GetString()??throw Invalid();
        if(op=="list_windows")
            return ("Share open application names and window titles with the local model.",()=>ListWindows(ct));

        if(!args.GetProperty("id").TryGetInt32(out int id))throw Invalid();
        if(op is "get_window_state" or "screenshot")
        {
            if(!windows.TryGetValue(id,out var window))throw new InvalidDataException("Window ID expired. List windows again before inspecting a window.");
            bool pixels=op=="screenshot";
            if(pixels && !vision)throw Invalid();
            var ask=pixels?"Capture this entire window and share its pixels with the local vision model. Visible private content will be included."
                :"Share accessible control names and editable values with the local model.";
            return (ask+"\n"+Label(window),()=>Observe(window,pixels,ct));
        }
        if(op is "press_key" or "type_text" or "click" or "move" or "drag" or "scroll")
            return InputPlan(args,id,op,ct);

        if(!controls.TryGetValue(id,out var target) || !ReferenceEquals(target.Owner,latest?.Owner) ||
           !target.Actions.Contains(op))throw Invalid();
        var text=op=="set_value"?args.GetProperty("text").GetString()??throw Invalid():"";
        if(text.Length>2048 || text.Contains('\0'))throw Invalid();
        string description="Computer action: "+op+"\n"+Label(target.Owner)+
            $"\n{target.Type} #{id}: "+JsonSerializer.Serialize(target.Name);
        if(op=="set_value")description+="\nReplace entire value with "+JsonSerializer.Serialize(text);
        return (description,()=>{
            controls.Clear();
            latest=null;
            Validate(target.Owner);
            var e=target.Element;
            var bounds=e.Current.BoundingRectangle;
            if(!bounds.IsEmpty)PointAt?.Invoke((int)(bounds.Left+bounds.Width/2),(int)(bounds.Top+bounds.Height/2));
            if(e.Current.IsPassword || e.Current.IsOffscreen || e.Current.Name!=target.Name ||
                e.Current.ControlType.ProgrammaticName!=target.Type || e.Current.ProcessId!=target.Owner.Pid ||
                (op=="set_value" && ReadValue(e)!=target.Value))
                throw Invalid();
            var ancestor=e;
            for(int i=0;i<40 && ancestor!=null;i++)
            {
                if(Automation.Compare(ancestor,target.Owner.Root))
                {
                    ct.ThrowIfCancellationRequested();
                    DesktopPatterns.Apply(e,op,text);
                    return "Action dispatched. Inspect again to verify. Previous control IDs expired.";
                }
                ancestor=TreeWalker.ControlViewWalker.GetParent(ancestor);
            }
            throw Invalid();
        });
    }

    string Observe(Window w,bool pixels,CancellationToken ct)
    {
        // A passive capture of the same window doesn't invalidate inspected controls.
        // Input still consumes them and Prepare revalidates the exact target at dispatch.
        bool keepControls=pixels && ReferenceEquals(latest?.Owner,w) && controls.Count>0;
        if(!keepControls)controls.Clear();
        latest=null;
        image=null;
        Validate(w);
        ct.ThrowIfCancellationRequested();
        var stamp=NativeInput.InputStamp();
        var rect=NativeInput.Rect(w.Handle);
        var focus=NativeInput.Focus(w.Handle,w.Pid);
        var snapshot=++serial;
        object? focused=focus==null?null:new {name=Clip(focus.Current.Name,160),type=focus.Current.ControlType.ProgrammaticName};
        string result;
        if(pixels)
        {
            var png=WindowCapture.Read(w.Handle,rect.Width,rect.Height,ct).GetAwaiter().GetResult();
            Validate(w);
            image=png;
            result=JsonSerializer.Serialize(new {snapshot,focused,width=rect.Width,height=rect.Height,
                controls=keepControls?"Use the control IDs from the last get_window_state for this window.":"Use get_window_state for control IDs."});
        }
        else result=Inspect(w,ct,snapshot,focused);
        latest=new(snapshot,w,rect,focus,focus?.Current.Name??"",pixels,stamp);
        return result;
    }

    (string,Func<string>) InputPlan(JsonElement args,int id,string op,CancellationToken ct)
    {
        if(latest is not {} s || s.Id!=id)throw Invalid();
        var w=s.Owner;
        string description="Native input · "+op+"\n"+Label(w);
        Action run;
        if(op is "type_text" or "press_key")
        {
            if(s.Stamp!=NativeInput.InputStamp())throw Invalid();
            if(s.Focus is not {} focus)throw Invalid();
            var value=args.GetProperty(op=="press_key"?"key":"text").GetString()??throw Invalid();
            if(value.Length is 0 or >2048 || value.Any(char.IsControl))throw Invalid();
            var keys=op=="press_key"?ComputerKeys.Parse(value):null;
            description+="\nFocused control: "+JsonSerializer.Serialize(s.FocusName)+"\nInput: "+JsonSerializer.Serialize(value);
            run=()=>NativeInput.Type(w.Handle,w.Pid,focus,keys,value,ct);
        }
        else
        {
            if(!s.Pixels)throw Invalid();
            int Number(string name)=>args.GetProperty(name).TryGetInt32(out int n)?n:throw Invalid();
            int x=Number("x"),y=Number("y"),ex=op=="drag"?Number("end_x"):x,ey=op=="drag"?Number("end_y"):y;
            int delta=op=="scroll"?Number("delta"):0;
            if(delta is <-1200 or >1200)throw Invalid();
            description+=$"\nWindow pixel ({x}, {y})"+(op=="drag"?$" to ({ex}, {ey})":op=="scroll"?$" · delta {delta}":"");
            run=()=>NativeInput.Pointer(w.Handle,s.Rect,op,x,y,ex,ey,delta,PointAt,ct);
        }
        return (description,()=>{
            latest=null;
            controls.Clear();
            Validate(w);
            run();
            return "Input dispatched. Refresh window state to verify.";
        });
    }

    static void Validate(Window w)
    {
        var current=AutomationElement.FromHandle((IntPtr)w.Handle);
        if(!Automation.Compare(current,w.Root) || current.Current.ProcessId!=w.Pid ||
           current.Current.Name!=w.Title || current.Current.IsOffscreen || !current.Current.IsEnabled)
            throw Invalid();
    }

    delegate bool Visitor(nint h,nint context);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor visit,nint context);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h,out int pid);

    string ListWindows(CancellationToken ct)
    {
        Reset();
        var rows=new List<object>();
        var handles=new List<nint>();
        EnumWindows((h,_)=>{if(IsWindowVisible(h))handles.Add(h);return handles.Count<200;},0);
        foreach(var h in handles)
        {
            if(rows.Count>=60)break;
            ct.ThrowIfCancellationRequested();
            GetWindowThreadProcessId(h,out int pid);
#if COMPUTER_TEST || FLOW_TEST
            if(TestProcess!=0 && pid!=TestProcess)continue;
#endif
            if(pid<=0 || pid==Environment.ProcessId)continue;
            try
            {
                var e=AutomationElement.FromHandle(h);
                if(e.Current.ProcessId!=pid || e.Current.IsOffscreen || e.Current.NativeWindowHandle!=h)continue;
                var title=e.Current.Name;
                if(string.IsNullOrWhiteSpace(title))continue;
                using var process=Process.GetProcessById(pid);
                var app=process.ProcessName;
                windows[++serial]=new(e,pid,(int)h,title,app);
                rows.Add(new {id=serial,app,title=Clip(title,160)});
            }
            catch(Exception ex) when(ex is COMException or ElementNotAvailableException or InvalidOperationException
                or ArgumentException or System.ComponentModel.Win32Exception) { /* closed or inaccessible */ }
        }
        return JsonSerializer.Serialize(new {windows=rows});
    }

    static string? ReadValue(AutomationElement e)=>e.TryGetCurrentPattern(ValuePattern.Pattern,out var p)
        ? ((ValuePattern)p).Current.Value:null;

    string Inspect(Window w,CancellationToken ct,int snapshot,object? focused)
    {
        controls.Clear();
        Validate(w);
        var walker=TreeWalker.ControlViewWalker;
        var rows=new List<object>();
        var queue=new Queue<AutomationElement>();
        queue.Enqueue(w.Root);
        var count=0;
        while(queue.TryDequeue(out var parent))
        {
            for(var e=walker.GetFirstChild(parent);e!=null;e=walker.GetNextSibling(e))
            {
                ct.ThrowIfCancellationRequested();
                if(++count>350 || rows.Count>=100)return JsonSerializer.Serialize(new {snapshot,focused,controls=rows,truncated=true});
                if(e.Current.ProcessId!=w.Pid || e.Current.IsPassword)continue;
                queue.Enqueue(e);
                if(e.Current.IsOffscreen)continue;
                var name=e.Current.Name;
                var type=e.Current.ControlType.ProgrammaticName;
                var actions=DesktopPatterns.Actions(e);
                var value=ReadValue(e);
                var toggle=e.TryGetCurrentPattern(TogglePattern.Pattern,out var p)
                    ? ((TogglePattern)p).Current.ToggleState.ToString():null;
                if(actions.Length==0 && name.Length==0 && value==null)continue;
                controls[++serial]=new(w,e,type,name,value,actions);
                rows.Add(new {id=serial,type,name=Clip(name,160),value=value==null?null:Clip(value,256),toggle,actions});
            }
        }
        return JsonSerializer.Serialize(new {snapshot,focused,controls=rows,truncated=false});
    }
}
