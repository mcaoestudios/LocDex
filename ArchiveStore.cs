using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LocDex;

// Only open the two history databases for reading. Let SQLite handle the active WAL.
internal sealed class HistoryDb:IDisposable
{
    const string Dll="winsqlite3.dll";
    [DllImport(Dll)] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)]string name,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Dll)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    [DllImport(Dll)] static extern int sqlite3_prepare_v2(IntPtr db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,int length,out IntPtr statement,IntPtr tail);
    [DllImport(Dll)] static extern int sqlite3_step(IntPtr statement);
    [DllImport(Dll)] static extern int sqlite3_column_count(IntPtr statement);
    [DllImport(Dll)] static extern IntPtr sqlite3_column_text(IntPtr statement,int col);
    [DllImport(Dll)] static extern int sqlite3_finalize(IntPtr statement);
    [DllImport(Dll)] static extern int sqlite3_close(IntPtr db);
    IntPtr db;
    public HistoryDb(string path)
    {
        if(sqlite3_open_v2(path,out db,1,IntPtr.Zero)!=0){Dispose();throw new IOException("Codex history database unavailable.");}
        sqlite3_busy_timeout(db,3000);
    }
    public IEnumerable<string[]> Query(string sql)
    {
        if(sqlite3_prepare_v2(db,sql,-1,out var stmt,IntPtr.Zero)!=0)throw new InvalidDataException("Unsupported history schema.");
        try
        {
            int code;
            while((code=sqlite3_step(stmt))==100)
            {
                var row=new string[sqlite3_column_count(stmt)];
                for(int i=0;i<row.Length;i++)row[i]=Marshal.PtrToStringUTF8(sqlite3_column_text(stmt,i))??"";
                yield return row;
            }
            if(code!=101)throw new IOException("History database busy or unreadable.");
        }
        finally{sqlite3_finalize(stmt);}
    }
    public void Dispose(){if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}}
}

internal record ArchiveEntry(string Id,string Title,string Group,long Updated,bool Archived,bool Pinned,int Count,string? Revision=null);
internal record ArchiveLine(string Role,string Text);
internal record ArchiveGroup(string Name,string[] Folders,bool Pinned);
internal class ArchiveIndex
{
    public Dictionary<string,ArchiveEntry> Chats {get;init;}=[];
    public Dictionary<string,ArchiveGroup> Projects {get;init;}=[];
    public DateTime LastSync {get;set;}
}

internal sealed partial class ArchiveStore(string folder,string source)
{
    readonly string path=Path.Combine(folder,source+".zip");
    static string Key(string id)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))+".json";
    static T Read<T>(ZipArchive zip,string name)
    {
        using var file=(zip.GetEntry(name)??throw new InvalidDataException()).Open();
        return JsonSerializer.Deserialize<T>(file)??throw new InvalidDataException();
    }
    static void Put<T>(ZipArchive zip,string name,T value)
    {
        using var file=zip.CreateEntry(name,CompressionLevel.Fastest).Open();
        JsonSerializer.Serialize(file,value);
    }
    ArchiveIndex SavedIndex()
    {
        if(!File.Exists(path))return new();
        using var zip=ZipFile.OpenRead(path);
        return Read<ArchiveIndex>(zip,"index.json");
    }
    internal List<ArchiveLine> Lines(string id)
    {
        if(live.Lines.TryGetValue(id,out var transient))return transient;
        using var zip=ZipFile.OpenRead(path);
        return Read<List<ArchiveLine>>(zip,Key(id));
    }
    internal ArchiveIndex Sync(string? export=null)=>Commit(Scan(export),_=>MigrationPolicy.Hybrid);

    internal ArchiveIndex Commit(HistoryBatch batch,Func<string,string> mode)
    {
        if(!batch.Index.Chats.Values.Any(chat=>mode(chat.Group) is MigrationPolicy.Full or MigrationPolicy.Hybrid)){
            var transient=new HistoryBatch();
            foreach(var chat in batch.Index.Chats.Values.Where(c=>mode(c.Group)==MigrationPolicy.Live)){
                transient.Index.Projects[chat.Group]=batch.Index.Projects[chat.Group];
                transient.Add(chat,batch.Lines[chat.Id]);
            }
            live=transient;
            return Index();
        }
        Directory.CreateDirectory(folder);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            var index=SavedIndex();
            var session=new HistoryBatch();
            using(var previous=File.Exists(path)?ZipFile.OpenRead(path):null)
            using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))
            {
                var done=new HashSet<string>();
                void Save(ArchiveEntry chat,List<ArchiveLine> lines)
                {
                    if(done.Contains(chat.Id) || (index.Chats.TryGetValue(chat.Id,out var saved) && saved.Count>lines.Count))return;
                    done.Add(chat.Id);
                    Put(zip,Key(chat.Id),lines);
                    index.Chats[chat.Id]=chat with {Count=lines.Count};
                }
                foreach(var chat in batch.Index.Chats.Values){
                    var choice=mode(chat.Group);
                    if(choice==MigrationPolicy.Live){
                        session.Index.Projects[chat.Group]=batch.Index.Projects[chat.Group];
                        session.Add(chat,batch.Lines[chat.Id]);
                    }else if(choice is MigrationPolicy.Full or MigrationPolicy.Hybrid){
                        index.Projects[chat.Group]=batch.Index.Projects[chat.Group];
                        Save(chat,batch.Lines[chat.Id]);
                    }
                }
                if(source=="Claude Code"){
                    var used=index.Chats.Values.Select(chat=>chat.Group).ToHashSet();
                    foreach(var group in index.Projects.Keys.Where(key=>!used.Contains(key)).ToArray())
                        index.Projects.Remove(group);
                }
                foreach(string id in index.Chats.Keys.Where(id=>!done.Contains(id)))
                    Put(zip,Key(id),Read<List<ArchiveLine>>(previous!,Key(id)));
                index.LastSync=DateTime.Now;
                Put(zip,"index.json",index);
            }
            using(var verify=ZipFile.OpenRead(temp))
                foreach(var row in Read<ArchiveIndex>(verify,"index.json").Chats.Values)
                    if(Read<List<ArchiveLine>>(verify,Key(row.Id)).Count!=row.Count)throw new InvalidDataException();
            File.Move(temp,path,true);
            live=session;
            return Index();
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    static string Str(JsonElement obj,string key)=>obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
    static string Clean(string path)=>path.StartsWith(@"\\?\")?path[4..]:path;
    static string Title(string title)
    {
        string line=title.Split('\n',2)[0].Trim();
        return line.Length==0?"Untitled chat":line[..Math.Min(180,line.Length)];
    }
    internal static string CodexHome()
    {
        var config=Path.Combine(AppContext.BaseDirectory,"LocDex.codex.txt");
        if(File.Exists(config))
        {
            var path=File.ReadLines(config).FirstOrDefault()?.Trim();
            if(!string.IsNullOrWhiteSpace(path)){
                if(!ValidCodeHome("Codex",path))throw new DirectoryNotFoundException("The selected Codex history folder is unavailable.");
                return path;
            }
        }
        var home=Environment.GetEnvironmentVariable("CODEX_HOME");
        return string.IsNullOrWhiteSpace(home)?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"):home;
    }
    static void ReadCodex(string home,ArchiveIndex index,Action<ArchiveEntry,List<ArchiveLine>> save,Func<string,bool> allow,Func<string,bool>? unchanged=null)
    {
        if(!ValidCodeHome("Codex",home))throw new DirectoryNotFoundException("Choose the folder containing both Codex history databases.");
        using var state=new HistoryDb(Path.Combine(home,"state_5.sqlite"));
        using var items=new HistoryDb(Path.Combine(home,"thread_history_1.sqlite"));
        var settings=Path.Combine(home,".codex-global-state.json");
        using var metadata=JsonDocument.Parse(File.Exists(settings)?File.ReadAllText(settings):"{}");
        var ui=metadata.RootElement;
        HashSet<string> Ids(string key)=>ui.TryGetProperty(key,out var ids) && ids.ValueKind==JsonValueKind.Array
            ?ids.EnumerateArray().Select(i=>i.GetString()??"").ToHashSet():[];
        var pins=Ids("pinned-thread-ids");
        var projects=Ids("pinned-project-ids");
        var projectless=Ids("projectless-thread-ids");
        var assignments=new Dictionary<string,string>();
        var map=new Dictionary<string,string>();
        if(ui.TryGetProperty("app-server-project-id-by-legacy-project-id-by-host",out var hosts))
            foreach(var host in hosts.EnumerateObject())
                foreach(var entry in host.Value.EnumerateObject())
                {
                    string key=entry.Value.GetString()??"";
                    map[entry.Name]=key;
                    if(projects.Contains(entry.Name))projects.Add(key);
                }
        if(ui.TryGetProperty("thread-project-assignments",out var assigned))
            foreach(var pair in assigned.EnumerateObject())
            {
                var key=Str(pair.Value,"projectId");
                assignments[pair.Name]=map.GetValueOrDefault(key,key);
            }
        var roots=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in state.Query("SELECT id,name FROM projects ORDER BY position"))
        {
            if(!Guid.TryParse(row[0],out _))continue;
            var folders=state.Query($"SELECT path FROM project_roots WHERE project_id='{row[0]}' ORDER BY position").Select(a=>Clean(a[0])).ToArray();
            index.Projects[row[0]]=new(row[1],folders,projects.Contains(row[0]));
            foreach(var dir in folders)roots.TryAdd(dir,row[0]);
        }
        foreach(var row in state.Query("SELECT id,coalesce(nullif(name,''),title),cwd,updated_at,archived,is_pinned,project_id FROM threads WHERE source NOT LIKE '%subagent%' ORDER BY updated_at DESC"))
        {
            var id=row[0];
            if(!Guid.TryParseExact(id,"D",out _))continue;
            var cwd=Clean(row[2]);
            string group=row[6].Length>0?row[6]:assignments.GetValueOrDefault(id,roots.GetValueOrDefault(cwd,""));
            if(projectless.Contains(id))group="unassigned";
            if(!index.Projects.ContainsKey(group))
            {
                if(group=="unassigned" || cwd==""){group="unassigned";index.Projects[group]=new("Other chats",[],false);}
                else {group="folder-"+Key(cwd);index.Projects[group]=new(Path.GetFileName(cwd.TrimEnd('\\')),[cwd],false);}
            }
            if(!allow(group))continue;
            string revision="";
            if(unchanged!=null){
                // updated_at can repeat within one second, so include the source ordinal and row count.
                var edge=items.Query($"SELECT count(*),max(rollout_ordinal) FROM thread_items WHERE thread_id='{id}'").Single();
                revision=Key(JsonSerializer.Serialize(new[]{home,id,group,row[1],row[3],row[4],row[5],pins.Contains(id).ToString(),edge[0],edge[1]}));
                if(unchanged(revision))continue;
            }
            var lines=new List<ArchiveLine>();
            foreach(var message in items.Query($"SELECT item_type,item_json FROM thread_items WHERE thread_id='{id}' AND item_type IN ('userMessage','agentMessage') ORDER BY rollout_ordinal"))
            {
                using var json=JsonDocument.Parse(message[1]);
                var obj=json.RootElement;
                bool user=message[0]=="userMessage";
                string text=user?string.Join("\n",obj.GetProperty("content").EnumerateArray().Select(v=>Str(v,"type") switch {
                    "text"=>Str(v,"text"),"image" or "localImage"=>"[Image attachment]",_=>Str(v,"name")
                })):Str(obj,"text");
                if(!string.IsNullOrWhiteSpace(text))lines.Add(new(user?"You":Str(obj,"phase")=="commentary"?"Progress":"Codex",text));
            }
            save(new(id,Title(row[1]),group,long.Parse(row[3]),row[4]=="1",row[5]=="1" || pins.Contains(id),lines.Count,revision),lines);
        }
    }

    internal static int Retain()
    {
        try
        {
            var store=new ArchiveStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LocDex","History"),"Codex");
            var index=store.Sync();
            Console.WriteLine($"Saved {index.Chats.Count} threads, {index.Chats.Values.Count(c=>c.Archived)} archived, {index.Chats.Values.Count(c=>c.Count==0)} empty, {index.Chats.Values.Sum(c=>c.Count)} messages, {index.Projects.Count} groups.");
            return 0;
        }
        catch(Exception e){Console.WriteLine(e.GetType().Name+" at "+e.StackTrace?.Split('\n').Last());return 1;}
    }
}
