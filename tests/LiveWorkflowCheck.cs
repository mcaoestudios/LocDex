#if FLOW_TEST
using System.IO;
using System.Text.Json;
using System.Windows;

namespace LocDex;

public partial class Shell
{
    static int CheckLiveWorkflow(Application app,string root,bool conversation=false)
    {
        root=Path.GetFullPath(root);
        if(!Directory.Exists(root))return 2;
        var workspace=Path.Combine(root,"workspace.json");
        var project=Path.Combine(root,"project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project,"inventory.py"),"def total(items):\n    return sum(items[:-1])\n");
        File.WriteAllText(Path.Combine(workspace),JsonSerializer.Serialize(new Library([project],[])));
        var shell=new Shell(workspace,Path.Combine(root,"memory")){useBasalt=true,Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        shell.desktop=new TestDesktop{yes=true};
        shell.Loaded+=async (_,_)=>{
            try{
                Basalt.Configure("Basalt",8080);
                var state=await Basalt.Health(default);
                if(!state.Loaded){await Basalt.Load(state.Name,default);state=await Basalt.Health(default);}
                shell.selected=state.Name;
                shell.models=await Basalt.Models(default);
                shell.library.Engines.Selected="Basalt";
                shell.New(project);
                if(conversation){
                    shell.library.TimeoutMinutes=3;
                    var turns=shell.Current.Turns;
                    string[] prompts=[
                        "Work through these numbered tasks in order. 1. Fix total in inventory.py so it sums every item. 2. Add a separate count function returning the number of items. 3. Read the source after editing to verify both changes. Do not run tests or create test files yet. I will request tests next.",
                        "Now add test_inventory.py with tests for empty lists and [3, 4, 7] covering total and count. Run the tests if available. Report actual results.",
                        "Review the changes and correct any failures. Summarise completed and outstanding tasks. Do not change anything outside this project."
                    ];
                    for(int i=0;i<prompts.Length;i++){
                        Console.WriteLine("TURN START "+(i+1));Console.Out.Flush();
                        turns.Add(new Turn(prompts[i],[]));
                        await shell.Generate(turns);
                        Console.WriteLine("TURN STATUS "+(i+1)+" "+shell.recentJobs.FirstOrDefault()?.Status);
                        foreach(var task in turns.LastOrDefault()?.Work?.Tasks??[])
                            Console.WriteLine("TASK "+task.Id+" "+task.Status+" "+task.Requirement);
                        foreach(var activity in shell.recentJobs.FirstOrDefault()?.Activity??[])
                            Console.WriteLine("ACTIVITY "+activity);
                        foreach(var output in shell.recentJobs.FirstOrDefault()?.Outputs??[])
                            Console.WriteLine("OUTPUT "+output.Title+" "+ContextMemory.Clip(output.Content,1200));
                        Console.WriteLine("REPLY "+turns.LastOrDefault()?.Text);
                        foreach(var file in Directory.EnumerateFiles(project))
                            Console.WriteLine("FILE "+Path.GetFileName(file)+"\n"+File.ReadAllText(file));
                        Console.Out.Flush();
                    }
                    return;
                }
                shell.Current.Turns.Add(new Turn("In inventory.py, fix total so it includes all items. Delegate the edit to a coder, have a reviewer check it, and report the result. Only change inventory.py. Do not use external tools.",[]));
                await shell.Generate(shell.Current.Turns);
                Console.WriteLine("LIVE FILE "+File.ReadAllText(Path.Combine(project,"inventory.py")));
                foreach(var job in shell.recentJobs){
                    Console.WriteLine("LIVE STATUS "+job.Status);
                    foreach(var agent in job.Agents)Console.WriteLine("LIVE AGENT "+agent.Name+" "+agent.Status+" accepted="+agent.Accepted);
                }
                foreach(var task in shell.Current.Turns.LastOrDefault()?.Work?.Tasks??[])
                    Console.WriteLine("LIVE TASK "+task.Status+" "+task.Requirement+" "+task.Evidence);
                Console.WriteLine("LIVE REPLY "+shell.Current.Turns.LastOrDefault()?.Text);
            }catch(Exception ex){Console.WriteLine("LIVE ERROR "+ex.GetType().Name+" "+ex.Message);}
            finally{shell.Close();}
        };
        return app.Run(shell);
    }
}
#endif
