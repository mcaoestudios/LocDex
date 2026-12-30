#if FLOW_TEST
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace LocDex;

public partial class Shell
{
    static int CheckProjectTools(Application app)
    {
        var root=Directory.CreateTempSubdirectory("LocDex-project-tools-");
        var ui=new TestDesktop{yes=true};
        var s=new Shell(Path.Combine(root.FullName,"state.json")){desktop=ui,Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        static void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        s.Loaded+=async (_,_)=>{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(100));
            var ct=timeout.Token;
            try{
                var folder=root.CreateSubdirectory("src");
                var tools=new ProjectTools(root.FullName,"list files",r=>Task.FromResult(
                    r.Description.StartsWith("Read applicable project instructions",StringComparison.Ordinal)?ProjectTools.Grant.Manual:
                    r.Tool=="list_files" && !r.External?ProjectTools.Grant.Sandbox:ProjectTools.Grant.Denied));
                await tools.RootInstructions(ct);
                async Task<string[]> List(int? offset=null){
                    var args=offset==null?"""{"name":"src"}""":JsonSerializer.Serialize(new{name="src",offset});
                    var output=await tools.Execute("list_files",args,ct);
                    if(tools.Blocked || output.StartsWith("Exit "))throw new Exception(output);
                    return output.Split(["\r\n","\n"],StringSplitOptions.RemoveEmptyEntries);
                }
                var names=new List<string>();
                void Add(int count){
                    while(names.Count<count){
                        string name=$"module {names.Count:D4} ü.txt";
                        File.WriteAllText(Path.Combine(folder.FullName,name),"");
                        names.Add(name);
                    }
                }
                Add(622);
                Check((await List()).SequenceEqual(names),"All 622 names returned in the sandbox");
                Add(750);
                Check((await List()).SequenceEqual(names),"Exactly 750 names without a continuation");
                Add(759);
                var page=await List();
                Check(page.Length==751 && page[^1].Contains("offset=750") &&
                    page[..^1].Concat(await List(750)).SequenceEqual(names),"Continuation returns every remaining file exactly once");
                var invalidOffset=await tools.Execute("list_files","""{"offset":-1}""",ct);
                Check(!tools.Blocked && invalidOffset.Contains("nonnegative"),"Invalid offset returns a correctable validation error");
                var emptyRoot=await tools.Execute("list_files","""{"name":""}""",ct);
                Check(!tools.Blocked && emptyRoot.Contains("src"),"Empty list name uses the authorized project root");
                var longNames=root.CreateSubdirectory("long");
                for(int i=0;i<510;i++)File.WriteAllText(Path.Combine(longNames.FullName,$"{i:D3}"+new string('a',135)),"");
                var first=await tools.Execute("list_files","""{"name":"long"}""",ct);
                int next=first.Split('\n').Length-2;
                Check(next is >0 and <510 && first.Contains($"offset={next}.") && !first.Contains("Output truncated"),
                    "Long names stop at a file boundary before the output cap");

                using var child=Process.Start(new ProcessStartInfo("dotnet"){
                    ArgumentList={typeof(Shell).Assembly.Location,"--desktop-fixture"},UseShellExecute=false,RedirectStandardOutput=true})!;
                ComputerUse.TestProcess=child.Id;
                try{
                    if(await child.StandardOutput.ReadLineAsync(ct)!="Fixture ready")throw new Exception("Fixture not ready");
                    s.library.Projects.Add(root.FullName);
                    s.New(root.FullName);
                    ProjectTools NewRequest()=>s.ToolsFor(s.Current,ct)!;
                    var desktop=NewRequest();
                    desktop.Vision=true;
                    Task<string> Call(string action,int id=0,bool confirm=false)=>
                        desktop.Execute("computer_use",JsonSerializer.Serialize(new{action,id,confirm}),ct);
                    static int Id(string result,string array,string key,string text)=>
                        JsonSerializer.Deserialize<JsonElement>(result).GetProperty(array).EnumerateArray()
                            .Single(row=>row.GetProperty(key).GetString()==text && (array=="windows" ||
                                row.GetProperty("actions").EnumerateArray().Any(a=>a.GetString()=="invoke"))).GetProperty("id").GetInt32();
                    int baseline=ui.approvals;
                    int window=Id(await Call("list_windows"),"windows","title","LocDex UIA fixture");
                    int button=Id(await Call("get_window_state",window),"controls","name","Apply fixture");
                    await Call("screenshot",window);
                    Check(!desktop.Blocked && desktop.TakeImage() is {Length:>100},"Screenshot delivered for the same window");
                    await Call("invoke",button);
                    Check(!desktop.Blocked,"Invoke the previously inspected button after capture");
                    await Task.Delay(150,ct);
                    await Call("invoke",button);
                    Check(desktop.Blocked,"Input expires the control IDs");
                    var result=await Call("get_window_state",window);
                    Check(result.Contains("Applied original") && ui.approvals==baseline+1,"Verified original field and applied status with one approval");
                    await Call("get_window_state",window,true);
                    Check(desktop.Blocked && ui.approvals==baseline+1,"Sensitive action excluded without another prompt");
                    ui.includeSensitive=true;
                    desktop=NewRequest();
                    window=Id(await Call("list_windows"),"windows","title","LocDex UIA fixture");
                    await Call("get_window_state",window,true);
                    Check(!desktop.Blocked && ui.approvals==baseline+2,"New request can include flagged actions in the first grant");
                    ui.yes=false;
                    desktop=NewRequest();
                    await Call("list_windows");await Call("list_windows");
                    Check(desktop.Blocked && ui.approvals==baseline+3,"Denial cannot prompt again within the same request");
                    ui.yes=true;
                    const string scope="Local/fixture";
                    s.library.MigrationRoots[scope]=root.FullName;
                    var policy=s.library.MigrationOverrides[scope]=new MigrationPolicy();
                    policy.Rules[MigrationPolicy.Write]=MigrationPolicy.Ask;
                    desktop=NewRequest();
                    window=Id(await Call("list_windows"),"windows","title","LocDex UIA fixture");
                    await Call("get_window_state",window);
                    Check(!desktop.Blocked && ui.approvals==baseline+4,"Migration and desktop access share one prompt");
                    policy.Rules[MigrationPolicy.Write]=MigrationPolicy.Off;
                    await Call("get_window_state",window);
                    Check(desktop.Blocked && ui.approvals==baseline+4,"Migration revocation blocks without prompting");
                    s.library.MigrationRoots.Remove(scope);
                    desktop.Steer("Inspect another application");
                    await Call("get_window_state",window);
                    Check(desktop.Blocked && ui.approvals==baseline+4,"Steering expires the previous window IDs");
                    await Call("list_windows");
                    Check(!desktop.Blocked && ui.approvals==baseline+5,"New steering instruction requires a fresh grant");
                }finally{
                    if(!child.HasExited && (!child.CloseMainWindow() || !child.WaitForExit(3000)))child.Kill();
                    ComputerUse.TestProcess=0;
                }
                app.Shutdown(0);
            }catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
        };
        try{return app.Run(s);}
        finally{root.Delete(true);}
    }
}
#endif
