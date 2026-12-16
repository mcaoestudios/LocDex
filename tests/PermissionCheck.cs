#if FLOW_TEST
using System.IO;
using System.Text.Json;
namespace LocDex;

public partial class Shell
{
    static async Task CheckPermissions(Shell s,TestDesktop adapter,string dir,Action<bool,string> check)
    {
        string root=Directory.CreateDirectory(Path.Combine(dir,"project")).FullName;
        string sub=Directory.CreateDirectory(Path.Combine(root,"nested")).FullName;
        string file=Path.Combine(sub,"demo.cs");
        string outside=Path.Combine(dir,"example.txt");
        string marker=Path.Combine(dir,"marker.txt");
        string script="[IO.File]::WriteAllText('"+marker.Replace("'","''")+"','ran')";
        s.library.Projects.Add(root);
        s.New(root);
        adapter.yes=false;
        int before=adapter.approvals;
        async Task<(bool ok,string output)> Act(string kind,object args)
        {
            var tools=s.ToolsFor(s.Current,default)!;
            var result=await tools.Execute(kind,JsonSerializer.Serialize(args),default);
            bool success=!tools.Blocked && !tools.Events.Last().StartsWith("Failed");
            if(!success && result.StartsWith("Exit"))Console.WriteLine(result[..Math.Min(result.Length,300)]);
            return (success,result);
        }
        Task<(bool ok,string output)> Run(string command,bool unrestricted=false)=>Act("run_command",new {command,unrestricted,reason="verification"});
        Task<(bool ok,string output)> Write(string name,string text,bool replace=false)=>Act("write_file",new {name,text,replace});
        string content="Hello £ café\n$ignored 'quoted'";
        check((await Write("nested/demo.cs",content)).ok && File.ReadAllText(file)==content,"Sandbox UTF-8 source creation");
        check((await Act("read_file",new {name="nested/demo.cs"})).output==content,"Sandbox read exact contents");
        check((await Write("nested/demo.cs","new",true)).ok && File.ReadAllText(file)=="new","Sandbox existing file edit");
        var read=await Run("Get-Content -LiteralPath .\\nested\\demo.cs");
        check(read.ok && read.output.Trim()=="Exit 0\nnew" && adapter.approvals==before,"Sandbox command without prompts");
        check(!(await Write(outside,"deny")).ok && !File.Exists(outside) && adapter.approvals==before+1,"Ask denies outside edit");
        check(!(await Run(script,true)).ok && !File.Exists(marker),"Ask denies unrestricted command");
        check(!(await Act("fetch_url",new {url="https://example.invalid/"})).ok && adapter.approvals==before+(s.library.AllowResearchRequests?3:2),"Internet request denied before connection");
        adapter.yes=true;
        check((await Write(outside,"approved")).ok && File.ReadAllText(outside)=="approved","One-time external edit");
        s.SetAccess(1);
        adapter.yes=false;
        check(!(await Run(script,true)).ok && !File.Exists(marker),"Unrestricted command requires manual review");
        check(!(await Write(outside,"replace",true)).ok && File.ReadAllText(outside)=="approved","Reviewer routes external replacements to user");
        var captured=s.ToolsFor(s.Current,default)!;
        adapter.yes=true;
        s.SetAccess(2);
        adapter.yes=false;
        await captured.Execute("run_command",JsonSerializer.Serialize(new {command=script,unrestricted=true,reason="test mode change"}),default);
        check(captured.Blocked && !File.Exists(marker),"In-flight request cannot inherit Full access");
        s.SetAccess(1);
        int manual=adapter.approvals;
        check((await Run("Write-Output 123")).ok && adapter.approvals==manual,"Approve for me runs inside MXC");
        string note=Path.Combine(dir,"greeting.txt");
        s.Current.Turns.Add(new("Create a new plain text note at "+note+" containing exactly hello.",[]));
        var reviewed=await Write(note,"hello");
        check(reviewed.ok && File.ReadAllText(note)=="hello" && adapter.approvals==manual,"Fresh Basalt review approved explicit low-risk note");
        adapter.yes=true;
        s.SetAccess(2);
        adapter.yes=false;
        check((await Run(script,true)).ok && File.ReadAllText(marker)=="ran" && adapter.approvals==manual,"Full access executes external command");
        check((await Write(outside,"updated",true)).ok && File.ReadAllText(outside)=="updated" && adapter.approvals==manual,"Full access external overwrite without prompt");
        var prior=s.ToolsFor(s.Current,default)!;
        s.Start(true);
        await prior.Execute("list_files","{}",default);
        check(prior.Blocked && s.accessMode==0 && s.ToolsFor(s.Current,default)==null,"Leaving Code resets access");
        s.New(root);
        s.Prompt.Text="Use read_file on nested/demo.cs and respond with only its content.";
        await s.SubmitAsync();
        check(s.Current.Turns.Count==2 && s.Current.Turns.Last().Text.Contains("new") &&
            s.Current.Turns.Last().Work!.Actions!.Any(a=>a.StartsWith("Sandbox · Read")),"Live model tool call through MXC");
    }
}
#endif
