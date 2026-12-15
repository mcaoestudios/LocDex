using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static LocDex.MigrationPolicy;

namespace LocDex;
public partial class Shell
{
    readonly Dictionary<string,List<Evidence>> sessionEvidence=[];
    readonly HashSet<string> collecting=[];
    string EvidenceFile(string scope)=>Path.Combine(memoryRoot,library.MemoryStore.ToString("N"),"Project imports",
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(scope)))+".json");

    void ProjectDataOptions(string scope,string title,MigrationPolicy policy)
    {
        bool local=scope.StartsWith("Local/",StringComparison.Ordinal);
        string? root=local?scope[6..]:library.MigrationRoots.GetValueOrDefault(scope);
        if(local)Option("Working folder",root!);
        else{
            Option("Working folder",root??"Choose a trusted project folder. Paths in imported conversations are never opened automatically.",
                root==null?"Connect…":"Change…",()=>{
                    var folder=desktop.PickFolders(this,new OpenFolderDialog{Title="Connect a trusted working folder"}).FirstOrDefault();
                    if(folder==null)return;
                    if(!ProjectEvidence.ValidRoot(folder) || library.MigrationRoots.Any(p=>p.Key!=scope && string.Equals(p.Value,folder,StringComparison.OrdinalIgnoreCase))){
                        desktop.Notice(this,"Choose a dedicated local project folder that is not linked to another archive.","Folder unavailable");return;
                    }
                    if(!desktop.Confirm(this,$"Connect {title} to\n{folder}\n\nProject permissions apply to this folder. Existing chats here may use this project's approved memory.","Connect working folder?"))return;
                    EditPolicy(()=>library.MigrationRoots[scope]=folder);
                });
            if(root!=null)Option("Disconnect","Stop reading this folder. Saved memory can be cleared separately.","Disconnect",()=>EditPolicy(()=>library.MigrationRoots.Remove(scope)));
        }
        var query=new TextBox{MinWidth=160,Padding=new(8),Margin=new(0,6,0,6),ToolTip="Search project evidence"};
        var result=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Visibility=Visibility.Collapsed,Padding=new(8)};
        var panel=new StackPanel();
        var actions=new WrapPanel();
        void ButtonFor(string label,Func<Task> run){
            var b=new Button{Content=label,Margin=new(0,0,6,6),Padding=new(10,0,10,0)};
            b.Click+=async (_,_)=>{
                if(!collecting.Add(scope))return;
                actions.IsEnabled=false;
                try{await run();}
                catch(Exception ex) when(ex is not OutOfMemoryException){desktop.Notice(this,"Check the project folder, permissions and available history. Existing chats are unchanged.","Project data unavailable");}
                finally{actions.IsEnabled=true;collecting.Remove(scope);}
            };
            actions.Children.Add(b);
        }
        void Show(string text){result.Text=text;result.Visibility=Visibility.Visible;}
        ButtonFor("Refresh memory",async ()=>{
            int version=policyVersion;
            var data=await CollectEvidence(scope,policy.Copy(),false,default);
            if(data==null || version!=policyVersion)return;
            if(policy.Mode==Full && !desktop.Confirm(this,$"Duplicate {data.Count:N0} approved project records on this PC? Estimated storage: {Space(JsonSerializer.SerializeToUtf8Bytes(data).Length)}.","Full migration · storage warning"))return;
            await SaveEvidence(scope,data,policy.Mode!=Live);
            Show($"{data.Count:N0} records · "+(policy.Mode==Live?"Session only":"Stored locally")+
                (data.Any(e=>e.Kind==Memory)?" · Some records exceeded size limits.":""));
        });
        ButtonFor("Search",async ()=>{
            if(string.IsNullOrWhiteSpace(query.Text)){query.Focus();return;}
            var answer=await RecallEvidence(scope,query.Text,false,default);
            Show(answer.Length>0?answer:"No matching permitted records. Refresh memory or review permissions.");
        });
        ButtonFor("Clear memory",()=>{
            if(desktop.Confirm(this,"Remove this project's searchable memory on this PC? Imported chats, original files and other projects are kept.","Clear project memory?")){
                policyVersion++;syncCancel?.Cancel();
                AppPaths.CheckParents(EvidenceFile(scope));File.Delete(EvidenceFile(scope));sessionEvidence.Remove(scope);
                Show("Project memory cleared.");
            }
            return Task.CompletedTask;
        });
        panel.Children.Add(query);panel.Children.Add(actions);panel.Children.Add(result);
        Option("Search project memory","Search approved text excerpts, file paths, Git records and reported work. Sensitive patterns and large files are skipped. Live results last until exit.",extra:panel);
    }

    async Task SaveEvidence(string scope,List<Evidence> data,bool persist)
    {
        if(persist){
            if(!Save())return;
            var file=EvidenceFile(scope);
            AppPaths.CheckParents(file);
            var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            int version=policyVersion;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            try{
                await using(var target=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))await JsonSerializer.SerializeAsync(target,data);
                if(version!=policyVersion)return;
                File.Move(temp,file,true);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            sessionEvidence.Remove(scope);
        }else sessionEvidence[scope]=data;
    }

    async Task<List<Evidence>> LoadEvidence(string scope,MigrationPolicy policy,CancellationToken token){
        if(sessionEvidence.TryGetValue(scope,out var data))return data;
        string file=EvidenceFile(scope);
        if(policy.Mode==Live || !File.Exists(file))return [];
        AppPaths.CheckParents(file);
        await using var input=File.OpenRead(file);
        return await JsonSerializer.DeserializeAsync<List<Evidence>>(input,cancellationToken:token)??[];
    }

    async Task<List<Evidence>?> CollectEvidence(string scope,MigrationPolicy policy,bool automatic,CancellationToken token,
        HistoryBatch? batch=null,string? selectedHome=null,bool? batchAsk=null)
    {
        var parts=scope.Split('/',2);
        if(parts.Length!=2 || policy.Get(Memory)==Off){
            if(!automatic)desktop.Notice(this,"Enable searchable project memory to collect records.","Project memory disabled");
            return null;
        }
        bool local=parts[0]=="Local";
        string? root=local?parts[1]:library.MigrationRoots.GetValueOrDefault(scope);
        var allowed=new HashSet<string>();
        var ask=new List<string>();
        foreach(var name in Defaults.Keys){
            if(name is Write or Auto)continue;
            if(name is Code or Layout or Git or Status && root==null)continue;
            if(name is Commands or Agents && !CodeHistory(parts[0]))continue;
            if(name==Diff && root==null && !CodeHistory(parts[0]))continue;
            if(local && name is Chats or Decisions or Issues)continue;
            if(policy.Get(name)==On)allowed.Add(name);
            else if(!automatic && policy.Get(name)==Ask)ask.Add(name);
        }
        if(ask.Count>0 && (batchAsk??desktop.Confirm(this,$"Allow once for {scope}?\n{root}\n\n"+string.Join("\n",ask)+
            "\n\nApproved excerpts may be stored and used in local project replies. No commands from history will run.","Allow project data?")))allowed.UnionWith(ask);
        if(!allowed.Contains(Memory))return null;
        var prior=await LoadEvidence(scope,policy,token);
        if(batch!=null)prior=[];
        var store=local?null:ArchiveFor(parts[0]);
        var home=selectedHome??(CodeHistory(parts[0])?HistoryHome(parts[0]):null);
        return await Task.Run(async ()=>{
            var scan=new ProjectEvidence(allowed,token);
            token.ThrowIfCancellationRequested();
            if(store!=null){
                var index=batch?.Index??store.Index();
                scan.Conversations(index,parts[1],id=>batch==null?store.Lines(id):batch.Lines[id]);
                var ids=index.Chats.Values.Where(e=>e.Group==parts[1]).Select(c=>c.Id).ToHashSet();
                if(home!=null && parts[0]=="Codex")scan.CodexEvents(home,ids);
                if(home!=null && parts[0]=="Claude Code")scan.ClaudeEvents(home,parts[1],ids);
            }
            if(root!=null)await scan.WorkingTree(root,prior);
            return scan.Finish();
        },token);
    }

    async Task<string> RecallEvidence(string scope,string question,bool automatic,CancellationToken token,Func<Task<string[]>>? expand=null)
    {
        int version=policyVersion;
        var policy=Policy(scope).Copy();
        if(policy.Get(Memory)==Off)return "";
        bool hasData=sessionEvidence.ContainsKey(scope) || policy.Mode!=Live && File.Exists(EvidenceFile(scope));
        if(!hasData && (!automatic || policy.Get(Auto)!=On))return "";
        bool approve=policy.Get(Memory)!=Ask;
        if(!approve){
            approve=desktop.Confirm(this,"Use project memory for this request? Only permitted excerpts will be searched.","Use project memory?");
            if(!approve || version!=policyVersion)return "";
            policy.Rules[Memory]=On;
        }
        if(automatic && policy.Get(Auto)==On && !syncing && collecting.Add(scope)){
            try{
                var fresh=await CollectEvidence(scope,policy,true,token);
                if(fresh!=null && version==policyVersion)await SaveEvidence(scope,fresh,policy.Mode!=Live);
            }finally{collecting.Remove(scope);}
        }
        var items=await LoadEvidence(scope,policy,token);
        var pending=items.Select(item=>item.Kind).Where(rule=>policy.Get(rule)==Ask).Distinct().ToArray();
        bool once=pending.Length>0 && desktop.Confirm(this,"Search saved excerpts from these categories for this request?\n\n"+string.Join("\n",pending),"Search project memory?");
        bool Allowed(string rule)=>policy.Get(rule)==On || once && policy.Get(rule)==Ask;
        var allowed=items.Where(e=>Allowed(e.Kind) && (e.Kind is not (Issues or Decisions) || Allowed(Chats))).ToArray();
        if(allowed.Length==0)return "";
        var related=expand!=null?await expand():!automatic && library.SemanticRecall && selected!=null?await Basalt.Related(selected,question,token):[];
        var hits=await Task.Run(()=>ProjectEvidence.Search(allowed,question,related),token);
        return version==policyVersion?hits:"";
    }
}
