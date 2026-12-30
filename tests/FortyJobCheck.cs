#if FLOW_TEST
using System.IO;
using System.Windows;

namespace LocDex;

public partial class Shell
{
    static int CheckFortyJobs(Application app,string root)
    {
        root=Path.GetFullPath(root);
        if(!Directory.Exists(root) || Directory.Exists(Path.Combine(root,"project")) ||
            File.Exists(Path.Combine(root,"workspace.json")))return 2;
        var project=Path.Combine(root,"project");
        Directory.CreateDirectory(project);
        var workspace=Path.Combine(root,"workspace.json");
        File.WriteAllText(workspace,System.Text.Json.JsonSerializer.Serialize(new Library([project],[])));
        for(int i=1;i<=40;i++)File.WriteAllText(Path.Combine(project,$"item-{i}.txt"),$"Value {i}\n");
        var shell=new Shell(workspace,Path.Combine(root,"memory")){useBasalt=true,Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        shell.desktop=new TestDesktop{yes=true};
        shell.Loaded+=async (_,_)=>{
            int passed=0,failed=0;
            try
            {
                Basalt.Configure("Basalt",8080);
                var state=await Basalt.Health(default);
                if(!state.Loaded)throw new InvalidOperationException("A loaded model is required.");
                shell.selected=state.Name;
                shell.models=await Basalt.Models(default);
                shell.library.Engines.Selected="Basalt";
                for(int i=1;i<=40;i++)
                {
                    shell.New(project);
                    var chat=shell.Current;
                    shell.library.Chats.Insert(0,chat);
                    chat.Turns.Add(new Turn($"Read item-{i}.txt in the project. Reply with the exact line in the file. Do not change any files.",[]));
                    var pending=shell.Generate(chat.Turns);
                    using var deadline=new CancellationTokenSource();
                    var timeout=Task.Delay(TimeSpan.FromSeconds(90),deadline.Token);
                    if(await Task.WhenAny(pending,timeout)!=pending)
                    {
                        shell.Active(chat.Turns)?.Stop();
                    }
                    deadline.Cancel();
                    await pending;
                    var job=shell.recentJobs.FirstOrDefault();
                    bool ok=job?.Status=="Completed" && chat.Turns.LastOrDefault()?.Text.Contains($"Value {i}",StringComparison.Ordinal)==true &&
                        job.Activity.Any(a=>a.Contains("read",StringComparison.OrdinalIgnoreCase));
                    Console.WriteLine($"JOB {i:D2} {(ok?"PASS":"FAIL")} {job?.Status}");
                    Console.Out.Flush();
                    if(ok)passed++;else failed++;
                }
            }
            catch(Exception ex){Console.WriteLine("FAIL "+ex.GetType().Name+" "+ex.Message);failed++;}
            finally
            {
                Console.WriteLine($"TOTAL {passed} passed, {failed} failed");
                shell.Close();
                app.Shutdown(failed==0 && passed==40?0:1);
            }
        };
        return app.Run(shell);
    }
}
#endif
