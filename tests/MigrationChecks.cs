#if FLOW_TEST
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using static LocDex.MigrationPolicy;

namespace LocDex;

public partial class Shell
{
    static void VerifyMigration(Shell owner,string sandbox,TestDesktop env,Action<bool,string> check,Action<Task> pump,
        Action<Action,string,Action<Window>> dialog)
    {
        bool prior=env.yes;
        string root=Directory.CreateDirectory(Path.Combine(sandbox,"migration tests")).FullName;
        string input=Path.Combine(root,"conversations.json");
        string workspace=Path.Combine(root,"fixture.json");
        var w=new Shell(workspace){desktop=env};
        try{
            var defaults=w.library.MigrationDefaults;
            check(defaults.Mode==Hybrid && Defaults.Count==13 && defaults.Get(Chats)==On && defaults.Get(Write)==Off &&
                defaults.Get(Auto)==Off && defaults.Get(Code)==Ask,"Hybrid and 13 permission defaults");
            File.WriteAllText(input,"""
                [{"uuid":"chat","project_uuid":"test","project_name":"Studio","chat_messages":[
                {"sender":"human","text":"What did we choose?"},{"sender":"assistant","text":"We decided to use sunflowers."},
                {"sender":"assistant","text":"Outstanding bug in flowerbed."}]}]
                """);
            string scope="Claude/test";
            defaults.Mode=Live;
            var archive=w.ArchiveFor("Claude");
            pump(w.ImportHistory("Claude",input));
            check(archive.IsLive("chat") && archive.Lines("chat").Count==3 &&
                !File.Exists(Path.Combine(root,"History","Claude.zip")),"Live session avoids archive writes");
            var policy=w.library.MigrationOverrides[scope]=defaults.Copy();
            policy.Mode=Full;
            policy.Rules[Memory]=Off;
            defaults.Mode=Hybrid;
            check(w.Policy(scope).Mode==Full && w.Policy("Claude/other").Mode==Hybrid,"Per-project override survives changed defaults");
            env.yes=false;
            pump(w.ImportHistory("Claude",input));
            check(!Directory.Exists(Path.Combine(root,"History")) && File.Exists(input),"Full migration cancelled before storage");
            env.yes=true;
            pump(w.ImportHistory("Claude",input));
            var receipt=w.verifiedOriginals["Claude"].Single();
            check(File.Exists(input) && File.ReadAllBytes(input).SequenceEqual(File.ReadAllBytes(receipt.CopyPath))
                && !archive.IsLive("chat"),"Verified exact duplicate without removal");
            var deniedScope=policy.Copy();
            deniedScope.Rules[Chats]=Off;
            w.library.MigrationOverrides[scope]=deniedScope;
            var suppressed=archive.Scan(input,_=>false);
            check(suppressed.Excluded && suppressed.Index.Chats.Count==0,"Disabled project excluded before importing content");
            w.library.MigrationOverrides[scope]=policy;
            var project=Directory.CreateDirectory(Path.Combine(root,"source")).FullName;
            File.WriteAllText(Path.Combine(project,"main.cs"),"class Orchard { }");
            File.WriteAllText(Path.Combine(project,"credentials.txt"),"do-not-index");
            File.WriteAllText(Path.Combine(project,".env"),"do-not-index");
            w.library.MigrationRoots[scope]=project;
            policy.Rules[Memory]=On;
            policy.Rules[Code]=Ask;
            env.yes=false;
            var read=w.CollectEvidence(scope,policy,false,default);pump(read);
            check(read.Result!.All(e=>e.Kind!=Code) && read.Result!.Any(e=>e.Kind==Decisions) &&
                read.Result!.Any(e=>e.Kind==Issues),"Denied source read keeps only allowed history evidence");
            policy.Rules[Code]=On;
            policy.Rules[Layout]=On;
            read=w.CollectEvidence(scope,policy,true,default);pump(read);
            check(read.Result!.Any(e=>e.Kind==Code && e.Text.Contains("Orchard")) &&
                !read.Result!.Any(e=>e.Text.Contains("do-not-index")),"Project indexing excludes credential files");
            pump(w.SaveEvidence(scope,read.Result!,true));
            var hits=w.RecallEvidence(scope,"Orchard",true,default);pump(hits);
            check(hits.Result.Contains("main.cs"),"Project recall with provenance");
            policy.Rules[Code]=Off;
            hits=w.RecallEvidence(scope,"Orchard",true,default);pump(hits);
            check(hits.Result=="","Revoked permission filters saved evidence");
            var testChat=new Chat(project,[new("make a change",[])]){MigrationScope=scope};
            w.library.Projects.Add(project);w.Open(testChat);
            var tools=w.ToolsFor(testChat,default)!;
            var write=tools.Execute("write_file","""{"name":"denied.txt","text":"test","replace":false}""",default);
            pump(write);
            check(write.Result.Contains("denied") && !File.Exists(Path.Combine(project,"denied.txt")),"Migration blocks file writes by default");
            policy.Rules[Code]=On;policy.Rules[Auto]=On;
            File.WriteAllText(Path.Combine(project,"main.cs"),"class TangerineTree { }");
            File.SetLastWriteTimeUtc(Path.Combine(project,"main.cs"),DateTime.UtcNow.AddSeconds(5));
            hits=w.RecallEvidence(scope,"TangerineTree",true,default);pump(hits);
            check(hits.Result.Contains("TangerineTree"),"Opt-in refresh reads changed code");
            var gitFixture=Environment.GetEnvironmentVariable("LOCDEX_TEST_GIT");
            if(gitFixture!=null){
                var repo=new ProjectEvidence([Git,Status,Diff],default);
                pump(repo.WorkingTree(gitFixture,[]));
                var facts=repo.Finish();
                check(facts.Any(e=>e.Kind==Git && e.Text.Contains("Orchid fixture")) &&
                    facts.Any(e=>e.Kind==Status && e.Text.Contains("flower.cs")) &&
                    facts.Any(e=>e.Kind==Diff && e.Text.Contains("daffodil")),"Git branches, commit, uncommitted state and diff");
            }
            var sessions=Directory.CreateDirectory(Path.Combine(root,"claude","projects","Studio"));
            File.WriteAllLines(Path.Combine(sessions.FullName,"task.jsonl"),[
                """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Bash","id":"r","input":{"command":"echo petal"}},{"type":"tool_use","name":"Task","id":"a","input":{}},{"type":"tool_use","name":"Edit","id":"d","input":{"new_string":"marigold"}}]}}""",
                """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"r","content":"petal output"},{"type":"tool_result","tool_use_id":"a","content":"agent report"}]}}"""
            ]);
            var logs=new ProjectEvidence([Commands,Agents,Diff],default);
            logs.ClaudeEvents(Path.Combine(root,"claude"),ArchiveStore.ClaudeGroup(sessions.FullName),["task"]);
            check(logs.Finish().Any(e=>e.Kind==Commands && e.Text.Contains("petal output")) &&
                logs.Finish().Any(e=>e.Kind==Agents && e.Text.Contains("agent report")) &&
                logs.Finish().Any(e=>e.Kind==Diff && e.Text.Contains("marigold")),"Scoped command results, agent reports and edits");
            bool answer=false;
            dialog(()=>answer=owner.ConfirmOriginal(receipt,false),"Remove original history file?",d=>{
                var row=Nodes<UniformGrid>(d).Single();
                var yes=(Button)row.Children[1];
                check(Equals(yes.Content,"Yes"),"First Yes is on right");
                yes.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            check(answer && File.Exists(input),"First Yes leaves original intact");
            dialog(()=>answer=owner.ConfirmOriginal(receipt,true),"Final confirmation",d=>{
                var row=Nodes<UniformGrid>(d).Single();
                var yes=(Button)row.Children[0];
                check(Equals(yes.Content,"Yes") && !yes.IsEnabled && Equals(((Button)row.Children[1]).Content,"No"),"Second Yes moves left and blocks double click");
                d.Close();
            });
            check(!answer && File.Exists(input),"Cancelled second confirmation retains original");
            File.AppendAllText(receipt.CopyPath,"changed");
            bool refused=false;
            try{receipt.RemoveVerified();}catch(IOException){refused=true;}
            check(refused && File.Exists(input),"Changed backup blocks removal");
            File.Copy(input,receipt.CopyPath,true);
            File.AppendAllText(input," ");
            refused=false;
            try{receipt.RemoveVerified();}catch(IOException){refused=true;}
            check(refused && File.Exists(input),"Changed original blocks removal");
            env.yes=true;policy.Rules[Memory]=Off;
            pump(w.ImportHistory("Claude",input));
            var copy=w.verifiedOriginals["Claude"].Single();
            using(var busy=File.OpenRead(input)){
                bool locked=false;
                try{copy.RemoveVerified();}catch(System.ComponentModel.Win32Exception){locked=true;}
                check(locked && File.Exists(input),"Busy source cannot be removed");
            }
            string savedOriginal=Path.Combine(root,"moved-original.json");
            File.Move(input,savedOriginal);
            File.Copy(savedOriginal,input);
            bool replaced=false;
            try{copy.RemoveVerified();}catch(IOException){replaced=true;}
            check(replaced && File.Exists(input),"Identical replacement at the same path blocked");
            File.Move(input,Path.Combine(root,"replacement.json"));
            File.Move(savedOriginal,input);
            owner.verifiedOriginals["Claude"]=[copy];
            int confirmations=0;
            var press=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(70)};
            var until=DateTime.UtcNow.AddSeconds(4);
            press.Tick+=(_,_)=>{
                var window=owner.OwnedWindows.OfType<Window>().FirstOrDefault(win=>win.IsVisible);
                if(DateTime.UtcNow>until){press.Stop();window?.Close();return;}
                if(window==null)return;
                string expected=confirmations==0?"Remove original history file?":"Final confirmation";
                if(window.Title!=expected){press.Stop();window.Close();return;}
                var row=Nodes<UniformGrid>(window).Single();
                var button=(Button)row.Children[confirmations==0?1:0];
                if(!button.IsEnabled)return;
                confirmations++;
                if(confirmations==2)press.Stop();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            press.Start();
            try{pump(owner.RemoveOriginal("Claude",copy));}
            finally{press.Stop();owner.verifiedOriginals.Remove("Claude");}
            check(confirmations==2,"Removal needs two separate enabled Yes clicks");
            check(!File.Exists(input) && File.Exists(copy.CopyPath) && File.Exists(Path.Combine(project,"main.cs")) &&
                archive.Lines("chat").Count==3,"Removal affects only verified fixture, local copy survives");
        }finally{env.yes=prior;w.Close();}
    }
}
#endif
