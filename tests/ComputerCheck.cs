#if COMPUTER_TEST || FLOW_TEST
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace LocDex;

internal static class ComputerCheck
{
    internal static int Fixture(Application app)
    {
            var box=new TextBox {Text="original"};
            AutomationProperties.SetName(box,"Fixture input");
            var password=new PasswordBox();
            AutomationProperties.SetName(password,"Excluded field");
            var button=new Button {Content="Apply fixture"};
            var result=new TextBlock {Text="Waiting"};
            button.Click+=(_,_)=>result.Text="Applied "+box.Text;
            var option=new CheckBox {Content="Fixture option"};
            var list=new ListBox {Height=64};
            AutomationProperties.SetName(list,"Fixture list");
            for(int i=0;i<15;i++)list.Items.Add("Choice "+i);
            var tree=new TreeViewItem {Header="Branch",Items={"Leaf"}};
            AutomationProperties.SetName(tree,"Branch");
            var code=new TextBlock {Text="ORBIT 732",FontSize=27,HorizontalAlignment=HorizontalAlignment.Center};
            var selection=new TextBlock();
            AutomationProperties.SetAutomationId(selection,"selection");
            box.SelectionChanged+=(_,_)=>selection.Text="Selection "+box.SelectedText;
            var panel=new StackPanel {Children={box,password,button,result,option,list,new TreeView {Items={tree}},code,selection}};
            var fixture=new Window {Title="LocDex UIA fixture",Width=320,Height=340,
                Content=panel,ShowActivated=true};
            fixture.ContentRendered+=(_,_)=>Console.WriteLine("Fixture ready");
            return app.Run(fixture);
    }
#if COMPUTER_TEST
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Contains("--fixture"))return Fixture(new Application());
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async (_,_)=>{
            try {await Run(args.Contains("--live"));app.Shutdown(0);}
            catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}
        };
        return app.Run();
    }

    static async Task Run(bool live)
    {
        using var child=Process.Start(new ProcessStartInfo("dotnet")
            {ArgumentList={typeof(ComputerCheck).Assembly.Location,"--fixture"},UseShellExecute=false,RedirectStandardOutput=true})!;
        ComputerUse.TestProcess=child.Id;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(live?150:40));
        var ct=timeout.Token;
        try
        {
            if(await child.StandardOutput.ReadLineAsync(ct)!="Fixture ready")throw new Exception("Fixture failed to render.");
            while(child.MainWindowHandle==IntPtr.Zero){await Task.Delay(100,ct);child.Refresh();}
            using var overlay=new ComputerOverlay(timeout.Cancel);
            if(live)
            {
                var model=await Basalt.Health(ct);
                var test=new ProjectTools(Directory.GetCurrentDirectory(),"fixture",r=>
                    Task.FromResult(r.Computer && (r.Description.StartsWith("Share open") ||
                        r.Description.StartsWith("Capture this entire"))?ProjectTools.Grant.Manual:ProjectTools.Grant.Denied));
                var answer=new System.Text.StringBuilder();
                const string prompt="Use computer_use list_windows, then computer_use screenshot of the LocDex UIA fixture. Only those two actions are authorised. Read the large word and three digits near the bottom. Return just that text.";
                try {await Task.Run(()=>Basalt.Chat(model.Name,[new Turn(prompt,[])],"",false,
                    s=>answer.Append(s),ct,tools:test));}
                finally {Console.WriteLine(string.Join(" / ",test.Events.Where(e=>e.Contains("Computer use"))));}
                if(!answer.ToString().Contains("ORBIT 732") || !test.Events.Any(e=>e.EndsWith("screenshot")))
                    throw new Exception("Live screenshot reading failed");
                Console.WriteLine("PASS live model "+model.Name+" read ORBIT 732");
                var click=new ProjectTools(Directory.GetCurrentDirectory(),"fixture",r=>
                    Task.FromResult(r.Computer && (r.Description.StartsWith("Share open") ||
                        r.Description.StartsWith("Share accessible") ||
                        r.Description.StartsWith("Computer action: invoke\n") && r.Description.EndsWith("\"Apply fixture\""))
                        ?ProjectTools.Grant.Manual:ProjectTools.Grant.Denied));
                const string task="Use computer_use list_windows, get_window_state then invoke the Apply fixture button on the LocDex UIA fixture once. Then inspect the window to confirm the result.";
                try {await Task.Run(()=>Basalt.Chat(model.Name,[new Turn(task,[])],"",false,_=>{},ct,tools:click));}
                finally {Console.WriteLine(string.Join(" / ",click.Events.Where(e=>e.Contains("Computer use"))));}
                if(AutomationElement.FromHandle(child.MainWindowHandle).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty,"Applied original"))==null)
                    throw new Exception("Live invoke did not change the fixture");
                Console.WriteLine("PASS live model invoked Apply fixture");
                return;
            }
            var grant=ProjectTools.Grant.Denied;
            var tools=new ProjectTools(Directory.GetCurrentDirectory(),"fixture",r=>{
                if(!r.Computer || !r.External || r.Reviewable)throw new Exception("Unexpected permission flags");
                return Task.FromResult(grant);
            });
            tools.PointAt=overlay.PointAt;
            Task<string> Call(string action,int id=0,string text="")=>
                tools.Execute("computer_use",JsonSerializer.Serialize(new {action,id,text}),ct);
            static void Check(bool ok,string label)
            {
                if(!ok)throw new Exception(label);
                Console.WriteLine("PASS "+label);
            }
            static int Find(string json,string key,string prop,string expected,string? action=null)=>
                JsonSerializer.Deserialize<JsonElement>(json).GetProperty(key).EnumerateArray()
                    .Single(x=>x.GetProperty(prop).GetString()==expected &&
                        (action==null || x.GetProperty("actions").EnumerateArray().Any(a=>a.GetString()==action)))
                    .GetProperty("id").GetInt32();
            Check((await Call("list_windows")).Contains("denied"),"Deny before discovery");
            grant=ProjectTools.Grant.Full;
            Check((await Call("list_windows")).Contains("denied"),"Manual approval required");
            grant=ProjectTools.Grant.Manual;
            var window=Find(await Call("list_windows"),"windows","title","LocDex UIA fixture");
            Task<string> Read()=>Call("get_window_state",window);
            var state=await Read();
            Check(!state.Contains("Excluded field") && state.Contains("original"),"Read accessible controls, exclude password");
            var input=Find(state,"controls","name","Fixture input");
            grant=ProjectTools.Grant.Denied;
            Check((await Call("set_value",input,"denied")).Contains("denied"),"Denied edit");
            grant=ProjectTools.Grant.Manual;
            state=await Read();
            Check(state.Contains("original"),"Denied edit left value unchanged");
            await Call("set_value",input,"stale");
            Check(tools.Blocked,"Expired control rejected");
            var editResult=await Call("set_value",Find(state,"controls","name","Fixture input"),"café");
            if(tools.Blocked)throw new Exception(editResult);
            state=await Read();
            var button=Find(state,"controls","name","Apply fixture","invoke");
            var invoked=await Call("invoke",button);
            if(tools.Blocked)throw new Exception(invoked);
            await Task.Delay(200,ct);
            state=await Read();
            Find(state,"controls","name","Applied café");
            Check(true,"Set Unicode text, invoke and verify rendered result");
            state=await Read();
            await Call("toggle",Find(state,"controls","name","Fixture option","toggle"));
            Check((await Read()).Contains("\"toggle\":\"On\""),"Toggle and read back state");
            async Task Act(string name,string action)
            {
                var id=Find(await Read(),"controls","name",name,action);
                await Call(action,id);
                Check(!tools.Blocked,action);
                await Task.Delay(100,ct);
            }
            await Act("Branch","expand");
            Check((await Read()).Contains("Leaf"),"Expanded child visible");
            await Act("Branch","collapse");
            await Act("Choice 0","select");
            await Act("Fixture list","scroll_down");
            await Act("Fixture list","scroll_up");
            await Call("set_value",window,"wrong target");
            Check(tools.Blocked,"Reject window ID as control");
            await tools.Execute("computer_use","{\"action\":\"get_window_state\",\"id\":1.5}",ct);
            Check(tools.Blocked,"Reject fractional ID");
            tools.Vision=true;
            async Task<int> Capture()
            {
                var response=await Call("screenshot",window);
                var image=tools.TakeImage();
                if(image==null || image.Length<500 || image[0]!=137)throw new Exception(response);
                return JsonSerializer.Deserialize<JsonElement>(response).GetProperty("snapshot").GetInt32();
            }
            async Task Native(object args)
            {
                var reply=await tools.Execute("computer_use",JsonSerializer.Serialize(args),ct);
                if(tools.Blocked)throw new Exception(reply);
                await Task.Delay(180,ct);
            }
            var root=AutomationElement.FromHandle(child.MainWindowHandle);
            var field=root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"Fixture input"));
            var bounds=NativeInput.Rect(child.MainWindowHandle);
            var edit=field.Current.BoundingRectangle;
            int x=(int)edit.Left-bounds.Left+3,y=(int)(edit.Top+edit.Height/2)-bounds.Top;
            int shot=await Capture();
            var originalCursor=System.Windows.Forms.Cursor.Position;
            Check(true,"Windows Graphics Capture PNG");
            await Native(new {action="click",id=shot,x,y});
            await Call("click",shot);
            Check(tools.Blocked,"Consumed snapshot rejected");
            await Native(new {action="press_key",id=await Capture(),key="Control_L+a"});
            await Native(new {action="type_text",id=await Capture(),text="LocDex café 123"});
            Check(((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).Current.Value=="LocDex café 123","Native click, Ctrl+A and Unicode input");
            await Native(new {action="drag",id=await Capture(),x=x+3,y,end_x=x+210,end_y=y});
            var selected=root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"selection")).Current.Name;
            Check(selected=="Selection LocDex café 123","Drag selected full string · "+selected);
            var list=root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"Fixture list"));
            var pane=(ScrollPattern)list.GetCurrentPattern(ScrollPattern.Pattern);
            var listRect=list.Current.BoundingRectangle;
            var listY=(int)(listRect.Top+listRect.Height/2)-bounds.Top;
            await Native(new {action="move",id=await Capture(),x=50,y=listY});
            var before=pane.Current.VerticalScrollPercent;
            await Native(new {action="scroll",id=await Capture(),x=50,y=listY,delta=120});
            Check(pane.Current.VerticalScrollPercent>before,"Pointer move and native wheel scroll");
            Check(System.Windows.Forms.Cursor.Position==originalCursor,"Independent pointer left Windows cursor unchanged");
            foreach(string reserved in new[]{"Win+R","Alt+Tab","Ctrl+Ctrl+A","Escape","Alt+F4"})
            {
                try {ComputerKeys.Parse(reserved);throw new Exception("Accepted "+reserved);}
                catch(ArgumentException){}
            }
            Check(true,"Reserved and malformed chords rejected");
            await tools.Execute("computer_use",JsonSerializer.Serialize(new {action="click",id=await Capture(),x=-1,y}),ct);
            Check(tools.Blocked,"Reject outside pixel");
            child.CloseMainWindow();
            await child.WaitForExitAsync(ct);
            await Read();
            Check(tools.Blocked,"Reject closed window");
            overlay.TestEscape();
            Check(ct.IsCancellationRequested,"Overlay Escape handler cancelled turn");
            try { await Call("list_windows");throw new Exception("Expected cancellation"); }
            catch(OperationCanceledException){ Check(true,"Cancellation"); }
        }
        finally
        {
            if(!child.HasExited && (!child.CloseMainWindow() || !child.WaitForExit(3000)))child.Kill();
        }
    }
#endif
}
#endif
