using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LocDex;

public sealed class MigrationPolicy
{
    public const string Hybrid="Hybrid",Live="Live project access",Full="Full migration";
    public const string On="On",Ask="Ask",Off="Off";
    internal const string Chats="Conversation history",Decisions="Technical decisions and explanations",
        Code="Read source code",Diff="Read file changes and diffs",Commands="Read terminal commands and results",
        Agents="Read available subagent reports",Issues="Read outstanding work and known issues",
        Layout="Analyse project structure and architecture",Git="Read Git history and branches",
        Status="Read current uncommitted changes",Memory="Create searchable project memory",
        Auto="Automatically refresh project memory",Write="Modify project files";
    public string Mode {get;set;}=Hybrid;
    public Dictionary<string,string> Rules {get;set;}=[];
    internal static readonly Dictionary<string,string> Defaults=new(){
        [Chats]=On,[Decisions]=On,[Code]=Ask,[Diff]=Ask,[Commands]=Ask,[Agents]=Ask,[Issues]=On,
        [Layout]=Ask,[Git]=Ask,[Status]=Ask,[Memory]=Ask,[Auto]=Off,[Write]=Off
    };
    internal string Get(string name)=>Rules.GetValueOrDefault(name,Defaults[name]);
    internal MigrationPolicy Copy()=>new(){Mode=Mode,Rules=new(Rules)};
}

internal sealed class HistoryBatch
{
    internal readonly ArchiveIndex Index=new(){LastSync=DateTime.Now};
    internal readonly Dictionary<string,List<ArchiveLine>> Lines=[];
    internal readonly Dictionary<string,string> Files=[];
    internal bool Excluded;
    internal void Add(ArchiveEntry chat,List<ArchiveLine> lines){
        if(!Lines.TryAdd(chat.Id,lines))return;
        Index.Chats[chat.Id]=chat with{Count=lines.Count};
    }
    internal long Estimate(Func<string,bool> include)=>Index.Chats.Values.Where(c=>include(c.Group))
        .Sum(c=>(long)JsonSerializer.SerializeToUtf8Bytes(Lines[c.Id]).Length+JsonSerializer.SerializeToUtf8Bytes(c).Length+512);
}

internal sealed partial class ArchiveStore
{
    HistoryBatch live=new();
    internal bool IsLive(string id)=>live.Lines.ContainsKey(id);
    internal ArchiveIndex Index(){
        var index=SavedIndex();
        foreach(var pair in live.Index.Projects)index.Projects[pair.Key]=pair.Value;
        foreach(var pair in live.Index.Chats)index.Chats[pair.Key]=pair.Value;
        if(live.Lines.Count>0)index.LastSync=live.Index.LastSync;
        return index;
    }
    internal HistoryBatch Scan(string? input,Func<string,bool>? permit=null,Func<string,bool>? unchanged=null){
        var batch=new HistoryBatch();
        bool Allow(string group){
            if(permit==null || permit(group))return true;
            batch.Excluded=true;
            return false;
        }
        switch(source){
            case "Codex":ReadCodex(input??CodexHome(),batch.Index,batch.Add,Allow,unchanged??(_=>false));break;
            case "Claude Code":ReadClaudeCode(input??ClaudeHome(),batch.Index,batch.Add,batch.Files,Allow,unchanged);break;
            case "Claude":ReadClaudeExport(input??throw new InvalidDataException(),batch.Index,batch.Add,Allow);break;
            case "ChatGPT":ReadExport(input??throw new InvalidDataException(),batch.Index,batch.Add,Allow);break;
            default:throw new InvalidDataException("Unknown history source.");
        }
        return batch;
    }
}

public partial class Shell
{
    const string PolicyPage="Migration permissions";
    string policyScope="";
    static string HistoryScope(string source,string group)=>source+"/"+group;
    MigrationPolicy Policy(string scope)=>library.MigrationOverrides.GetValueOrDefault(scope,library.MigrationDefaults);
    bool AllowArchiveRead(string source,string group){
        string rule=Policy(HistoryScope(source,group)).Get(MigrationPolicy.Chats);
        if(rule==MigrationPolicy.On)return true;
        if(rule==MigrationPolicy.Ask)return desktop.Confirm(this,"Read saved conversations in "+archiveIndex.Projects[group].Name+"?","Allow conversation history?");
        desktop.Notice(this,"Conversation history is off for this project. Change it in Imports & migration.","History disabled");
        return false;
    }
    string? ProjectScope(Chat chat){
        if(chat.MigrationScope!=null)return chat.MigrationScope;
        if(chat.General || chat.Temporary)return null;
        var linked=library.MigrationRoots.FirstOrDefault(p=>string.Equals(p.Value,Primary(chat.Folder),StringComparison.OrdinalIgnoreCase)).Key;
        if(linked!=null)return linked;
        if(library.MigrationDefaults.Get(MigrationPolicy.Auto)==MigrationPolicy.On || library.MigrationOverrides.ContainsKey("Local/"+Primary(chat.Folder)) || sessionEvidence.ContainsKey("Local/"+Primary(chat.Folder)) ||
           File.Exists(EvidenceFile("Local/"+Primary(chat.Folder))))return "Local/"+Primary(chat.Folder);
        return null;
    }
    Dictionary<string,string> MigrationProjects(){
        var choices=new Dictionary<string,string>{{"","Global defaults"}};
        foreach(var source in ImportSources){
            try{
                foreach(var (group,info) in ArchiveFor(source).Index().Projects)
                    choices[HistoryScope(source,group)]=source+" · "+info.Name;
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException){}
        }
        foreach(var key in library.MigrationOverrides.Keys.Concat(library.MigrationRoots.Keys))choices.TryAdd(key,key);
        foreach(var key in OrderedProjects){
            string root=Primary(key);
            if(!library.MigrationRoots.ContainsValue(root))choices["Local/"+root]="LocDex · "+NameOf(key);
        }
        return choices;
    }

    void EditPolicy(Action update){
        var before=library.MigrationDefaults.Copy();
        var old=library.MigrationOverrides.ToDictionary(p=>p.Key,p=>p.Value.Copy());
        var roots=new Dictionary<string,string>(library.MigrationRoots);
        policyVersion++;syncCancel?.Cancel();
        update();
        if(!Save()){
            library.MigrationDefaults=before;
            library.MigrationOverrides=old;
            library.MigrationRoots=roots;
        }
        checkedChat=null;ShowSourceUpdate(false);
        double previous=SettingsScroll.VerticalOffset;
        Page(PolicyPage);
        SettingsScroll.ScrollToVerticalOffset(previous);
    }

    void MigrationPermissions()
    {
        var choices=MigrationProjects();
        if(!choices.ContainsKey(policyScope))policyScope="";
        string key=policyScope;
        bool global=key=="",custom=library.MigrationOverrides.ContainsKey(key);
        var policy=Policy(key);
        Link(MigrationPage,"Return to history folders and imports.");
        Option("Apply to","Global defaults apply unless a project has individual settings.",choices[key],
            picker:b=>Popup(b,choices.Select<KeyValuePair<string,string>,(string,Action?)>(pair=>(pair.Value,(Action?)(()=>{policyScope=pair.Key;Page(PolicyPage);}))),"Choose a project"));
        if(!global)Option("Use global defaults","Turn off to customise this project.",!custom?"On":"Off",()=>EditPolicy(()=>{
            if(custom)library.MigrationOverrides.Remove(key);else library.MigrationOverrides[key]=policy.Copy();
        }));
        void Set(Action<MigrationPolicy> update)=>EditPolicy(()=>{
            var next=policy.Copy();
            update(next);
            if(global)library.MigrationDefaults=next;
            else library.MigrationOverrides[key]=next;
        });
        Option("Migration mode",policy.Mode switch {
            MigrationPolicy.Live=>"Refresh reads history into this session only. Continuing a chat explicitly saves the selected messages.",
            MigrationPolicy.Full=>"Review the size before duplicating history. Original files are kept unless you separately confirm removal.",
            _=>"Recommended. Keep history locally and read approved project information from its working folder."
        },policy.Mode,picker:b=>Popup(b,new[]{MigrationPolicy.Hybrid,MigrationPolicy.Live,MigrationPolicy.Full}
            .Select<string,(string,Action?)>(m=>(m,(Action?)(()=>Set(p=>p.Mode=m)))),"Applies on next import. Existing copies stay on this PC."));
        void Rule(string name){
            string detail=name switch{
                MigrationPolicy.Chats=>"Import visible conversation text. Existing local copies are kept.",
                MigrationPolicy.Decisions or MigrationPolicy.Issues=>"Identify relevant passages from imported conversations. Original chat text stays intact.",
                MigrationPolicy.Auto=>"Refresh before a new project question. Only previously enabled data sources are used.",
                MigrationPolicy.Write=>"Additional limit on migrated Code chats. Normal tool and sandbox checks still apply.",
                MigrationPolicy.Commands or MigrationPolicy.Agents=>"Only recorded output is available. Nothing is executed.",
                _=>""
            };
            var values=name==MigrationPolicy.Auto?new[]{"On","Off"}:new[]{"On","Ask","Off"};
            Option(name,detail,policy.Get(name),picker:b=>Popup(b,values.Select<string,(string,Action?)>(v=>(v,(Action?)(()=>Set(p=>p.Rules[name]=v)))),name));
        }
        SettingsHeading("Conversations and decisions");
        Rule(MigrationPolicy.Chats);
        Rule(MigrationPolicy.Decisions);
        Rule(MigrationPolicy.Issues);
        SettingsHeading("Source files and Git");
        Rule(MigrationPolicy.Code);
        Rule(MigrationPolicy.Layout);
        Rule(MigrationPolicy.Diff);
        Rule(MigrationPolicy.Git);
        Rule(MigrationPolicy.Status);
        SettingsHeading("Recorded activity");
        Rule(MigrationPolicy.Commands);
        Rule(MigrationPolicy.Agents);
        SettingsHeading("Project memory");
        Rule(MigrationPolicy.Memory);
        Rule(MigrationPolicy.Auto);
        SettingsHeading("Write access");
        Rule(MigrationPolicy.Write);
        SettingsHeading("Connected project");
        if(!global)ProjectDataOptions(key,choices[key],policy);
        else Option("Project data","Select a project above to connect its folder, search its memory or clear saved information.");
    }
}
