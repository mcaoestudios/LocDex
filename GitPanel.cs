using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static LocDex.MigrationPolicy;

namespace LocDex;

public partial class Shell
{
    internal static Task<string> RunProjectGit(string root,params string[] args)=>GitClient.Run(root,args);

    void GitPanel(string initial="Changes"){
        var chat=Current;
        string root=chat.General?"":Primary(chat.Folder);
        var dialog=new Window{Owner=this,Title=chat.General?"Git":"Git · "+NameOf(chat.Folder),
            Width=Math.Min(850,SystemParameters.WorkArea.Width-30),Height=Math.Min(740,SystemParameters.WorkArea.Height-30),
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var body=new DockPanel();
        var panel=new StackPanel();DockPanel.SetDock(panel,Dock.Top);body.Children.Add(panel);
        var nav=new WrapPanel();panel.Children.Add(nav);
        var holder=new Grid();panel.Children.Add(new ScrollViewer{Content=holder,MaxHeight=Math.Max(205,dialog.Height-340),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var output=new TextBox{IsReadOnly=true,FontFamily=new("Consolas"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            TextWrapping=TextWrapping.Wrap,Background=Paint("#181818"),Padding=new(12),
            Text="Only use trusted repositories. Git hooks, filters and commands can change files. Remote actions use the network.",Margin=new(0,10,0,0)};
        var cancel=new Button{Content="Cancel operation",Visibility=Visibility.Collapsed,HorizontalAlignment=HorizontalAlignment.Right};
        DockPanel.SetDock(cancel,Dock.Bottom);body.Children.Add(cancel);body.Children.Add(output);
        CancellationTokenSource? operation=null;
        CancellationToken Token()=>operation?.Token??default;
        cancel.Click+=(_,_)=>operation?.Cancel();
        var sections=new Dictionary<string,(Button button,StackPanel page)>();
        void Select(string name){
            foreach(var pair in sections){
                pair.Value.page.Visibility=name==pair.Key?Visibility.Visible:Visibility.Collapsed;
                pair.Value.button.Background=Paint(name==pair.Key?"#464646":"#292929");
            }
        }
        StackPanel PageFor(string name){
            var page=new StackPanel();
            var button=new Button{Content=name,Margin=new(0,0,6,6),Padding=new(15,0,15,0)};
            sections.Add(name,(button,page));
            nav.Children.Add(button);holder.Children.Add(page);
            button.Click+=(_,_)=>Select(name);
            return page;
        }
        var section=PageFor("Changes");
        void Hint(string text)=>section.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Foreground=Paint("#B9B9B9"),Margin=new(0,8,0,4)});
        TextBox Field(string label,string value="",bool multiline=false){
            Hint(label);
            var box=new TextBox{Text=value,ToolTip=label,Background=Paint("#343434"),Padding=new(8,6,8,6),
                AcceptsReturn=multiline,Height=multiline?74:34,MaxLength=multiline?12000:1024,
                TextWrapping=multiline?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled};
            section.Children.Add(box);
            return box;
        }
        WrapPanel Buttons(){var bar=new WrapPanel();section.Children.Add(bar);return bar;}
        var actions=Buttons();
        string? cloned=null;
        void Action(string label,string[] permissions,Func<string,Task<string>> run,TextBox? input=null,bool global=false){
            var button=new Button{Content=label,Margin=new(0,5,6,0),Background=Paint("#303030")};
            actions.Children.Add(button);
            button.Click+=async (_,_)=>{
                if(operation!=null)return;
                if(!global && chat.General){output.Text="Select a Code project first.";return;}
                if(!global && (BusyChat(chat) || !ReferenceEquals(Current,chat) || !Available(chat) || Primary(chat.Folder)!=root)){
                    output.Text="Finish active work and reopen Git.";return;
                }
                var policy=!global && ProjectScope(chat) is {} scope?Policy(scope):null;
                if(policy!=null && permissions.Any(p=>policy.Get(p)==Off)){output.Text="Disabled in Migration permissions · "+string.Join(", ",permissions);return;}
                if(policy!=null && permissions.Any(p=>policy.Get(p)==Ask) && !desktop.Confirm(dialog,string.Join("\n",permissions),label))return;
                panel.IsEnabled=false;operation=new();cancel.Visibility=Visibility.Visible;
                output.Text=label+"…";
                try{
                    var result=GitClient.Redact(await run(input?.Text.Trim()??""));
                    output.Text=result.Length>40000?result[..40000]+"\n[Display truncated]":result.Length==0?"Done.":result;
                }catch(OperationCanceledException){output.Text="Cancelled or timed out. Check the repository before retrying.";}
                catch(Exception ex){output.Text=GitClient.Redact(ex.Message);}
                finally{panel.IsEnabled=true;operation.Dispose();operation=null;cancel.Visibility=Visibility.Collapsed;output.ScrollToHome();}
                if(cloned!=null)dialog.Close();
            };
        }
        dialog.Closing+=(_,e)=>e.Cancel=operation!=null;
        Task<string> Run(params string[] args)=>GitClient.Run(root,args,ct:Token());
        bool Confirm(string label,string details)=>desktop.Confirm(dialog,details,label);
        Action("Initialise repository",[Write,Git],async _=>{
            if(Path.Exists(Path.Combine(root,".git")))return "This folder already contains a repository.";
            if(!Confirm("Initialise Git","Create a new Git repository in "+root+"?\nNo files will be staged."))return "Cancelled.";
            return await GitClient.Run(root,["init","-b","main"],setup:true,ct:Token());
        });
        Action("Status",[Status],_=>Run("status","--short","--branch","--untracked-files=all"));
        Action("Staged changes",[Status,Diff],_=>Run("diff","--cached","--no-ext-diff","--no-textconv","--stat"));
        Action("Staged diff",[Status,Diff,Code],_=>Run("diff","--cached","--no-ext-diff","--no-textconv"));
        var file=Field("File path relative to this project");
        actions=Buttons();
        foreach(var undo in new[]{false,true}){
            var label=undo?"Unstage":"Stage";
            Action(label,[Status,Write],async path=>{
                path=GitClient.FileName(path);
                if(Directory.Exists(Path.Combine(root,path)))return "Enter a file, not a directory.";
                if(!Confirm(label,label+" this path?\n"+root+"\n"+path))return "Cancelled.";
                return await GitClient.Stage(root,path,undo,Token());
            },file);
        }
        Action("File diff",[Diff,Code],path=>Run("--literal-pathspecs","diff","--no-ext-diff","--no-textconv","--",GitClient.FileName(path)),file);
        var messageBox=Field("Commit message");
        actions=Buttons();
        async Task<string> Draft(bool pr,string[] args,TextBox title,TextBox? details=null){
            if(selected==null || connecting || jobs.Count>0)return "Connect an idle local model under Models first.";
            var model=selected;
            if(!Confirm("Draft with "+model,"Send an excerpt of the "+(pr?"branch":"staged")+" diff to the selected local model?\nReview sensitive changes first. Nothing will be published."))return "Cancelled.";
            var changes=await Run(["diff","--no-ext-diff","--no-textconv",..args]);
            if(changes.Length==0)return "No changes to summarise.";
            var draft=await Basalt.GitDraft(model,GitClient.Redact(changes),pr,Token());
            Token().ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(draft))return "No draft returned. Check the model and try again.";
            var lines=draft.Split('\n',2);
            title.Text=lines[0].Trim();
            if(details!=null)details.Text=lines.Length>1?lines[1].Trim():"";
            return "Draft ready. Review the text and verify any claims before submitting.";
        }
        Action("Draft commit with AI",[Code,Diff,Status],_=>Draft(false,["--cached"],messageBox));
        Action("Commit staged",[Git,Write,Status,Diff],async message=>{
            if(message=="")return "Enter a commit message first.";
            var tree=await Run("write-tree");
            var changes=await Run("diff","--cached","--no-ext-diff","--no-textconv","--stat");
            if(changes.Length==0)return "Stage files first.";
            if(changes.Length>1500)return "Too many staged changes for a safe preview. Review in your Git client.";
            if(!Confirm("Commit staged",$"{root}\n{changes}\n\n{message}\nCommit all staged files? Local Git hooks may run."))return "Cancelled.";
            if(tree!=await Run("write-tree"))return "Staged files changed. Review again.";
            return await Run("commit","-m",message);
        },messageBox);
        var author=Field("Commit author for this repository");
        var email=Field("Commit email · use a private relay address if preferred");
        actions=Buttons();
        Action("Save author",[Git,Write],async _=>{
            var user=author.Text.Trim();
            var address=email.Text.Trim();
            if(user.Length==0 || !Regex.IsMatch(address,@"^[^\s<>@]+@[^\s<>@]+$") || user.IndexOfAny(['<','>'])>=0)return "Enter a name and email address.";
            if(!Confirm("Set Git identity",$"Save {user} <{address}> in {root}? Future commits can make this information public."))return "Cancelled.";
            await Run("config","--local","user.name",user);
            await Run("config","--local","user.email",address);
            return "Commit identity saved for this repository.";
        });
        section=PageFor("Branches");
        var branchField=Field("Local branch name");
        actions=Buttons();
        Action("Branches",[Git],_=>Run("branch","--list","--no-color"));
        Action("Worktrees",[Git],_=>Run("worktree","list"));
        Action("History",[Git],_=>Run("log","-40","--oneline","--no-decorate"));
        foreach(var label in new[]{"Create branch","Switch branch","Add worktree"}){
            Action(label,[Git,Write,Status],async name=>{
                if(!Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9_./-]{0,99}\z") || name.Contains("..") || name.EndsWith('/'))return "Enter a valid local branch name.";
                string target=Path.Combine(Path.GetDirectoryName(root)??root,Path.GetFileName(root)+"-"+name.Replace('/','-'));
                bool tree=label=="Add worktree";
                if(tree && Path.Exists(target))return "The worktree destination already exists.";
                if(!desktop.Confirm(dialog,$"{label} · {name}\n{(tree?target:root)}\nOnly proceed in a trusted repository. Git hooks and filters may run.",label))return "Cancelled.";
                if(tree)return await Run("worktree","add","-b",name,target,"HEAD");
                if(label=="Create branch")return await Run("switch","-c",name);
                return await Run("switch","--no-guess",name);
            },branchField);
        }
        section=PageFor("Remotes");
        Hint("GitHub, GitLab, Bitbucket and self-hosted Git · Use HTTPS with a credential helper or SSH with an existing key. Never paste secrets.");
        var remote=Field("Remote name","origin");
        var url=Field("Repository URL");
        actions=Buttons();
        Action("Clone…",[],async _=>{
            var source=GitClient.Url(url.Text);
            var parent=desktop.PickFolders(dialog,new OpenFolderDialog{Title="Choose the parent folder for the new repository"}).FirstOrDefault();
            if(parent==null)return "Cancelled.";
            var leaf=Regex.Replace(source.TrimEnd('/').Split('/',':').Last(),@"\.git$","",RegexOptions.IgnoreCase);
            if(!PcSetup.Local(parent) || !Regex.IsMatch(leaf,@"\A[\w-][\w.-]{0,120}\z") || leaf.EndsWith('.'))return "Use a local parent and a valid repository name.";
            var target=Path.Combine(parent,leaf);
            if(Path.Exists(target))return "Destination already exists. Choose another parent.";
            if(!Confirm("Clone repository",$"Clone {source}\ninto {target}?\nOnly clone trusted repositories. Git filters may run."))return "Cancelled.";
            await GitClient.Run(parent,["clone","--no-recurse-submodules","--",source,target],setup:true,network:true,ct:Token());
            if(Confirm("Open project","Open the cloned repository as a LocDex project?\n"+target))cloned=target;
            return "Cloned into "+target;
        },global:true);
        Action("List remotes",[Git],async _=>{
            var names=await Run("remote");
            if(names=="")return "No remotes. Enter a URL and use Add remote.";
            var rows=new List<string>();
            foreach(var name in names.Split('\n').Take(30)){
                try{rows.Add(name+" · "+await GitClient.Remote(root,name.Trim(),false,Token()));}
                catch(IOException){rows.Add(name+" · URL hidden or unsupported");}
            }
            return string.Join("\n",rows);
        });
        foreach(var add in new[]{true,false}){
            string label=add?"Add remote":"Change URL";
            Action(label,[Git,Write],async _=>{
                var name=GitClient.Ref(remote.Text.Trim());
                var target=GitClient.Url(url.Text);
                if(!Confirm(label,$"{name} → {target}\n{root}\nThis updates the local fetch URL. Separate push URLs stay in place."))return "Cancelled.";
                return await Run("remote",add?"add":"set-url",name,target);
            });
        }
        Hint("Fetch updates remote references. Pull fast-forwards a clean branch. Push publishes its current commit to the same branch name.");
        actions=Buttons();
        foreach(var label in new[]{"Fetch","Pull","Push"}){
            Action(label,label=="Fetch"?[Git,Write]:[Git,Status,Write,Diff],async _=>{
                var name=GitClient.Ref(remote.Text.Trim());
                var target=await GitClient.Remote(root,name,label=="Push",Token());
                var branch=label=="Fetch"?"":GitClient.Ref(await Run("branch","--show-current"));
                var head=branch==""?"":await Run("rev-parse","HEAD");
                if(label=="Pull" && (await Run("status","--porcelain")).Length>0)return "Commit or set aside local changes before pulling.";
                string effect=label switch{
                    "Push"=>"Publish the committed history of this branch? Anyone with repository access may see it.",
                    "Pull"=>"Fetch and fast-forward the working tree? Hooks and filters can run.",
                    _=>"Contact this repository and update remote references?"
                };
                if(!Confirm(label,$"{effect}\n\n{root}\n{name} · {target}\n{branch}  {head}"))return "Cancelled.";
                return await GitClient.Sync(root,label,name,branch,target,head,Token());
            });
        }
        section=PageFor("GitHub");
        actions=Buttons();
        Action("Sign in via browser",[],async _=>{
            if(!Confirm("GitHub sign-in","Open Git Credential Manager for github.com? Your account will be available to other Git clients on this PC."))return "Cancelled.";
            try{await GitClient.Run(Environment.SystemDirectory,["credential-manager","github","login","--browser"],setup:true,network:true,ct:Token());}
            catch(IOException){return "Could not sign in. Check Git Credential Manager is installed with Git for Windows.";}
            using var account=new GitHubClient();
            return "Connected to GitHub as "+await account.Account(Token());
        },global:true);
        Action("Check account",[],async _=>{
            using var account=new GitHubClient();
            return "GitHub · "+await account.Account(Token());
        },global:true);
        var gitRemote=Field("GitHub remote name","origin");
        actions=Buttons();
        Task<string> GitHubAddress()=>GitClient.Remote(root,GitClient.Ref(gitRemote.Text.Trim()),false,Token());
        foreach(bool prs in new[]{false,true}){
            Action(prs?"Pull requests":"Issues",[Git],async _=>{
                string repo=GitHubClient.Repository(await GitHubAddress());
                using var client=new GitHubClient();
                var account=await client.Account(Token());
                return account+" · "+await client.List(repo,prs,Token());
            });
        }
        var targetBranch=Field("PR base branch · head is the current branch on this remote","main");
        var title=Field("Title for a new issue or pull request");
        var description=Field("Description or comment","",true);
        actions=Buttons();
        Action("Draft PR with AI",[Git,Diff,Code],async _=>{
            string reference="refs/remotes/"+GitClient.Ref(gitRemote.Text.Trim())+"/"+GitClient.Ref(targetBranch.Text.Trim());
            return await Draft(true,[reference+"...HEAD"],title,description);
        });
        var number=Field("Issue number for comments and status changes");
        actions=Buttons();
        foreach(var label in new[]{"Create PR","New issue","Comment","Close issue","Reopen issue"}){
            Action(label,[Git,Write],async _=>{
                var name=GitClient.Ref(gitRemote.Text.Trim());
                string repo=GitHubClient.Repository(await GitHubAddress());
                bool create=label is "Create PR" or "New issue";
                var subject=create?title.Text.Trim():"";
                var bodyText=create || label=="Comment"?description.Text.Trim():"";
                int id=0;
                if(create && subject=="")return "Enter a title first.";
                if(!create && (!int.TryParse(number.Text.Trim(),out id) || id<=0))return "Enter a positive issue number.";
                if(label=="Comment" && bodyText=="")return "Enter a comment first.";
                string head="",target="",range="";
                if(label=="Create PR"){
                    head=GitClient.Ref(await Run("branch","--show-current"));
                    target=GitClient.Ref(targetBranch.Text.Trim());
                    if(head==target)return "Switch to a separate branch and push it first.";
                    var remoteCommit=await Run("rev-parse","--verify","refs/remotes/"+name+"/"+head);
                    if(remoteCommit!=await Run("rev-parse","HEAD"))return "Push your branch and fetch this remote before creating the PR.";
                    range=$"\n{head} → {target}";
                }
                using var client=new GitHubClient();
                var account=await client.Account(Token());
                if(!Confirm(label,$"Send to github.com/{repo} as {account}?{range}\n{(create?subject:"#"+id)}\n\n{bodyText}\n\nThis action may be public and notify other people."))return "Cancelled.";
                return await client.Submit(repo,label,id,subject,bodyText,head,target,Token());
            });
        }
        Select(initial);
        StyleDialog(dialog,body);
        dialog.ShowDialog();
        if(cloned!=null){
            var key="project-"+Guid.NewGuid().ToString("N");
            if(StoreProject(key,Path.GetFileName(cloned),[cloned])){
                if(inSettings)ReturnToChat(this,new());
                New(key);
            }
        }else if(inSettings)Page("Git");
    }
}
