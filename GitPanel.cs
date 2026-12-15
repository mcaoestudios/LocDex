using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using static LocDex.MigrationPolicy;

namespace LocDex;

public partial class Shell
{
    internal static async Task<string> RunProjectGit(string root,params string[] args)
    {
        if(!Path.Exists(Path.Combine(root,".git")))throw new IOException("Open the root folder of a Git repository.");
        var exe=(Environment.GetEnvironmentVariable("PATH")??"").Split(';')
            .Where(p=>Path.IsPathFullyQualified(p) && !p.StartsWith('\\')).Select(p=>Path.Combine(p,"git.exe")).FirstOrDefault(File.Exists)
            ??throw new IOException("Install Git for Windows and restart LocDex.");
        var info=new ProcessStartInfo(exe){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var key in info.Environment.Keys.Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())info.Environment.Remove(key);
        info.Environment["GIT_TERMINAL_PROMPT"]="0";
        info.Environment["GIT_NO_LAZY_FETCH"]="1";
        foreach(string arg in new[]{"--no-pager","--no-optional-locks","-c","core.fsmonitor=false"}.Concat(args))info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Could not run Git.");
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var cleanup=stop.Token.Register(()=>{try{process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
        var stdout=process.StandardOutput.ReadToEndAsync();
        var stderr=process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string output=(await stdout+"\n"+await stderr).Trim();
        stop.Token.ThrowIfCancellationRequested();
        if(process.ExitCode!=0)throw new IOException(output.Length>800?output[..800]:output);
        return output;
    }

    void GitPanel(){
        var chat=Current;
        string root=Primary(chat.Folder);
        var dialog=new Window{Owner=this,Title="Git · "+NameOf(chat.Folder),Width=760,Height=600,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var body=new DockPanel();
        var panel=new StackPanel();DockPanel.SetDock(panel,Dock.Top);body.Children.Add(panel);
        var actions=new WrapPanel();
        var field=new TextBox{ToolTip="Local branch name or commit message",Margin=new(0,5,0,6),MaxLength=240};
        panel.Children.Add(new TextBlock{Text="Branch name or commit message",Margin=new(0,6,0,0)});
        panel.Children.Add(field);panel.Children.Add(actions);
        var output=new TextBox{IsReadOnly=true,FontFamily=new("Consolas"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
            Text="Choose an action. Only use Git in trusted projects. Local Git hooks and filters can run.",Margin=new(0,8,0,0)};
        body.Children.Add(output);
        void Action(string label,string[] permissions,Func<string,Task<string>> run){
            var button=new Button{Content=label,Margin=new(0,4,5,0)};
            actions.Children.Add(button);
            button.Click+=async (_,_)=>{
                if(BusyChat(chat) || Current!=chat || !Available(chat) || Primary(chat.Folder)!=root){output.Text="Finish active work and reopen Git.";return;}
                var policy=ProjectScope(chat) is {} scope?Policy(scope):null;
                if(policy!=null && permissions.Any(p=>policy.Get(p)==Off)){output.Text="Disabled in Migration permissions · "+string.Join(", ",permissions);return;}
                if(policy!=null && permissions.Any(p=>policy.Get(p)==Ask) && !desktop.Confirm(dialog,string.Join("\n",permissions),label))return;
                panel.IsEnabled=false;
                try{
                    var result=await run(field.Text.Trim());
                    output.Text=result.Length>40000?result[..40000]+"\n[Display truncated]":result;
                }catch(Exception ex){output.Text=ex.Message;}
                finally{panel.IsEnabled=true;}
            };
        }
        dialog.Closing+=(_,e)=>e.Cancel=!panel.IsEnabled;
        Action("Status",[Status],_=>RunProjectGit(root,"status","--short","--branch","--untracked-files=normal"));
        Action("Branches",[Git],_=>RunProjectGit(root,"branch","--list","--no-color"));
        Action("Worktrees",[Git],_=>RunProjectGit(root,"worktree","list"));
        Action("History",[Git],_=>RunProjectGit(root,"log","-40","--oneline","--no-decorate"));
        Action("Staged changes",[Status,Diff],_=>RunProjectGit(root,"diff","--cached","--no-ext-diff","--no-textconv","--stat"));
        foreach(var label in new[]{"Create branch","Switch branch","Add worktree"}){
            Action(label,[Git,Write,Status],async name=>{
                if(!Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9_./-]{0,99}\z") || name.Contains("..") || name.EndsWith('/'))return "Enter a valid local branch name.";
                string target=Path.Combine(Path.GetDirectoryName(root)??root,Path.GetFileName(root)+"-"+name.Replace('/','-'));
                bool tree=label=="Add worktree";
                if(tree && Path.Exists(target))return "The worktree destination already exists.";
                if(!desktop.Confirm(dialog,$"{label} · {name}\n{(tree?target:root)}\nOnly proceed in a trusted repository. Git hooks and filters may run.",label))return "Cancelled.";
                if(tree)return await RunProjectGit(root,"worktree","add","-b",name,target,"HEAD");
                if(label=="Create branch")return await RunProjectGit(root,"switch","-c",name);
                return await RunProjectGit(root,"switch","--no-guess",name);
            });
        }
        Action("Commit staged",[Git,Write,Status,Diff],async message=>{
            if(message=="")return "Enter a commit message first.";
            var tree=await RunProjectGit(root,"write-tree");
            var changes=await RunProjectGit(root,"diff","--cached","--no-ext-diff","--no-textconv","--stat");
            if(changes.Length==0)return "Stage files in your Git client first.";
            if(changes.Length>1500)return "Too many staged changes for a safe preview. Review in your Git client.";
            if(!desktop.Confirm(dialog,$"{root}\n{changes}\n\n{message}\nCommit all staged files? Local Git hooks may run.","Commit staged"))return "Cancelled.";
            if(tree!=await RunProjectGit(root,"write-tree"))return "Staged files changed. Review again.";
            return await RunProjectGit(root,"commit","-m",message);
        });
        StyleDialog(dialog,body);
        dialog.ShowDialog();
    }
}
