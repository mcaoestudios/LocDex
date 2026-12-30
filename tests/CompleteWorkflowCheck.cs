#if FLOW_TEST
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace LocDex;

public partial class Shell
{
    static int CheckCompleteWorkflow(Application app,string root)
    {
        root=Path.GetFullPath(root);
        if(!Directory.Exists(root) || Directory.Exists(Path.Combine(root,"project")) ||
            File.Exists(Path.Combine(root,"workspace.json")))return 2;
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        var project=Path.Combine(root,"project");
        Directory.CreateDirectory(project);
        var workspace=Path.Combine(root,"workspace.json");
        File.WriteAllText(workspace,System.Text.Json.JsonSerializer.Serialize(new Library([project],[])));
        File.WriteAllText(Path.Combine(project,"inventory.py"),"def total(items):\n    return sum(items[:-1])\n");
        var windows=new List<Shell>();
        Shell Create()
        {
            var shell=new Shell(workspace,Path.Combine(root,"memory")){useBasalt=true,Opacity=0,ShowInTaskbar=false,ShowActivated=false};
            shell.desktop=new TestDesktop{yes=true};
            windows.Add(shell);
            return shell;
        }
        var first=Create();
        first.Loaded+=async (_,_)=>{
            int failed=0;
            void Check(string name,bool ok)
            {
                Console.WriteLine((ok?"PASS ":"FAIL ")+name);
                if(!ok)failed++;
            }
            async Task Configure(Shell shell)
            {
                var state=await Basalt.Health(default);
                if(!state.Loaded)throw new InvalidOperationException("A loaded Basalt model is required.");
                shell.selected=state.Name;
                shell.models=await Basalt.Models(default);
                shell.library.Engines.Selected="Basalt";
                shell.library.TimeoutMinutes=3;
            }
            async Task Send(Shell shell,string prompt)
            {
                if(!shell.library.Chats.Contains(shell.Current))shell.library.Chats.Insert(0,shell.Current);
                shell.Current.Turns.Add(new Turn(prompt,[]));
                if(!shell.Save())throw new IOException("Could not save the fixture chat.");
                await shell.Generate(shell.Current.Turns);
                Console.WriteLine("JOB "+shell.recentJobs.FirstOrDefault()?.Status);
                foreach(var activity in shell.recentJobs.FirstOrDefault()?.Activity.TakeLast(8)??[])
                    Console.WriteLine("ACTIVITY "+activity);
            }
            try
            {
                Basalt.Configure("Basalt",8080);
                await Configure(first);
                first.New(project);
                await Send(first,"Fix total in inventory.py to include every item. Add count(items) in the same file. Create test_inventory.py with unittest tests for empty lists and [3,4,7]. Run python -m unittest and report actual results. Only edit these files.");
                Check("fresh reply completed",first.recentJobs.FirstOrDefault()?.Status=="Completed");
                Check("source and test created",File.Exists(Path.Combine(project,"test_inventory.py")) &&
                    File.ReadAllText(Path.Combine(project,"inventory.py")).Contains("count"));

                // Reload the saved workspace before continuing the same conversation.
                first.Save();
                var loaded=System.Text.Json.JsonSerializer.Deserialize<Library>(File.ReadAllText(workspace));
                var saved=loaded?.Chats.FirstOrDefault(c=>c.Folder==project);
                Check("saved chat reloaded",saved!=null && saved.Turns.Count>0);
                if(saved==null)throw new InvalidOperationException("Saved chat missing.");
                var resumed=first;
                resumed.library.Chats.Remove(resumed.Current);
                resumed.library.Chats.Insert(0,saved);
                resumed.Open(saved);
                await Send(resumed,"Have a coder independently check the source and tests, then a reviewer check the changes. Correct any issues and report the lead's acceptance. Stay in this project.");
                Check("specialist reply completed",resumed.recentJobs.FirstOrDefault()?.Status=="Completed");
                Check("specialist accepted",resumed.recentJobs.FirstOrDefault()?.Agents.Any(a=>a.Accepted)==true);

                resumed.library.AllowResearchRequests=true;
                resumed.Current.AllowWebForChat=true;
                await Send(resumed,"Use web research to read https://example.com and report its page title with the source URL. Do not use shell commands.");
                Check("research reply completed",resumed.recentJobs.FirstOrDefault()?.Status=="Completed");
                Check("research tool recorded",resumed.recentJobs.FirstOrDefault()?.Activity.Any(a=>a.StartsWith("Read · GET https://example.com/",StringComparison.OrdinalIgnoreCase))==true);

                // Cancel only this fixture's active job, then continue with its recovery state.
                resumed.Current.Turns.Add(new Turn("Inspect the project files in detail and explain the implementation.",[]));
                var pending=resumed.Generate(resumed.Current.Turns);
                var active=resumed.Active(resumed.Current.Turns);
                if(active!=null)
                {
                    await Task.Delay(250);
                    active.Stop();
                }
                await pending;
                Check("interruption recorded",active?.Stopped==true && resumed.Current.Recovery!=null);
                await Send(resumed,"Continue from the interruption. Inspect current files and report what remains. Do not repeat edits.");
                Check("recovery reply completed",resumed.recentJobs.FirstOrDefault()?.Status=="Completed");
            }
            catch(Exception ex){Console.WriteLine("FAIL "+ex.GetType().Name+" "+ex.Message);failed++;}
            finally
            {
                foreach(var window in windows)window.Close();
                app.Shutdown(failed==0?0:1);
            }
        };
        return app.Run(first);
    }
}
#endif
