using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocDex;

internal sealed partial class ArchiveStore
{
    internal static bool ValidCodeHome(string source,string home)
    {
        if(!Path.IsPathFullyQualified(home) || home.StartsWith('\\') || home.StartsWith('/'))return false;
        return source switch{
            "Codex"=>File.Exists(Path.Combine(home,"state_5.sqlite")) && File.Exists(Path.Combine(home,"thread_history_1.sqlite")),
            "Claude Code"=>Directory.Exists(Path.Combine(home,"projects")),
            _=>false
        };
    }

    internal static string ClaudeHome()
    {
        var config=Path.Combine(AppContext.BaseDirectory,"LocDex.claude.txt");
        var path=File.Exists(config)?File.ReadLines(config).FirstOrDefault()?.Trim():null;
        if(string.IsNullOrWhiteSpace(path))path=Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        return string.IsNullOrWhiteSpace(path)?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude"):path;
    }

    static string FirstText(params string[] fields)=>fields.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x))??"";
    static long Timestamp(string value)=>DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal,out var date)?date.ToUnixTimeSeconds():0;
    static bool Flag(JsonElement value,string key)=>value.ValueKind==JsonValueKind.Object &&
        value.TryGetProperty(key,out var field) && field.ValueKind==JsonValueKind.True;

    // Only visible text and attachment markers cross into an archive. Never resolve paths in transcripts.
    static string ClaudeText(JsonElement message)
    {
        var pieces=new List<string>();
        if(message.TryGetProperty("content",out var content)){
            if(content.ValueKind==JsonValueKind.String)return content.GetString()??"";
            if(content.ValueKind==JsonValueKind.Array)
                foreach(var block in content.EnumerateArray()){
                    switch(Str(block,"type")){
                        case "text":pieces.Add(Str(block,"text"));break;
                        case "image":pieces.Add("[Image attachment]");break;
                        case "document":pieces.Add("[Document attachment]");break;
                    }
                }
        }
        if(!pieces.Any(p=>!string.IsNullOrWhiteSpace(p)))pieces.Add(Str(message,"text"));
        if(message.TryGetProperty("attachments",out var files) && files.ValueKind==JsonValueKind.Array)
            foreach(var item in files.EnumerateArray()){
                string name=Title(FirstText(Str(item,"file_name"),Str(item,"name"),"File"));
                pieces.Add($"[Attachment: {name}]");
            }
        return string.Join("\n",pieces.Where(p=>!string.IsNullOrWhiteSpace(p)));
    }

    internal static string ClaudeGroup(string project)=>"folder-"+Key(Path.GetFileName(project));
    static void ReadClaudeCode(string home,ArchiveIndex index,Action<ArchiveEntry,List<ArchiveLine>> save,Dictionary<string,string> files,Func<string,bool> allow,Func<string,bool>? unchanged=null)
    {
        if(!ValidCodeHome("Claude Code",home))throw new DirectoryNotFoundException("Choose the Claude Code folder containing projects.");
        var options=new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
        int imported=0;
        foreach(var project in Directory.EnumerateDirectories(Path.Combine(home,"projects"),"*",options))
        foreach(var file in Directory.EnumerateFiles(project,"*.jsonl",options)){
            if(!allow(ClaudeGroup(project))){imported++;continue;}
            if(Path.GetFileName(file).StartsWith("agent-",StringComparison.OrdinalIgnoreCase))continue;
            var info=new FileInfo(file);
            string revision=Key($"{file}\n{info.Length}:{info.LastWriteTimeUtc.Ticks}");
            if(unchanged?.Invoke(revision)==true){imported++;continue;}
            string cwd="",title="",session="";
            long updated=0;
            var seen=new HashSet<string>();
            var lines=new List<ArchiveLine>();
            using var input=new StreamReader(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete));
            while(input.ReadLine() is {} raw){
                if(string.IsNullOrWhiteSpace(raw))continue;
                JsonDocument json;
                try{json=JsonDocument.Parse(raw);}
                catch(JsonException) when(input.EndOfStream){break;} // A live writer may still be appending the final event.
                using(json){
                    var e=json.RootElement;
                    string type=Str(e,"type");
                    if(type=="custom-title"){title=Str(e,"customTitle");continue;}
                    if(type is not ("user" or "assistant") || Flag(e,"isSidechain") || Flag(e,"isMeta") ||
                        !e.TryGetProperty("message",out var message) || message.ValueKind!=JsonValueKind.Object)continue;
                    string uuid=Str(e,"uuid");
                    if(uuid!="" && !seen.Add(uuid))continue;
                    var text=ClaudeText(message);
                    if(string.IsNullOrWhiteSpace(text))continue;
                    session=FirstText(session,Str(e,"sessionId"));
                    cwd=FirstText(cwd,Str(e,"cwd"));
                    updated=Math.Max(updated,Timestamp(Str(e,"timestamp")));
                    lines.Add(new(type=="user"?"You":"Claude",text));
                }
            }
            if(lines.Count==0)continue;
            string group=ClaudeGroup(project);
            string name=FirstText(cwd.TrimEnd('\\','/').Split('\\','/').Last(),Path.GetFileName(project));
            index.Projects[group]=new(Title(name),cwd==""?[]:[Clean(cwd)],false);
            var id=FirstText(session,Path.GetFileNameWithoutExtension(file));
            files.TryAdd(id,file);
            title=FirstText(title,lines.FirstOrDefault(x=>x.Role=="You")?.Text??"",lines[0].Text);
            save(new(id,Title(title),group,updated,false,false,lines.Count,revision),lines);
            imported++;
        }
        if(imported==0)throw new InvalidDataException("No Claude Code conversations found.");
    }

    static void ReadClaudeExport(string file,ArchiveIndex index,Action<ArchiveEntry,List<ArchiveLine>> save,Func<string,bool> allow)
    {
        int imported=0;
        var names=new Dictionary<string,string>();
        var assigned=new Dictionary<string,string>();
        void Project(JsonElement project)
        {
            string key=FirstText(Str(project,"uuid"),Str(project,"id"));
            if(key=="")return;
            names[key]=Str(project,"name");
            foreach(string field in new[]{"conversation_uuids","conversations"})
                if(project.TryGetProperty(field,out var chats) && chats.ValueKind==JsonValueKind.Array)
                    foreach(var chat in chats.EnumerateArray()){
                        string id=chat.ValueKind==JsonValueKind.String?chat.GetString()??"":Str(chat,"uuid");
                        if(id!="")assigned[id]=key;
                    }
        }
        void Conversation(JsonElement chat)
        {
            string id=FirstText(Str(chat,"uuid"),Str(chat,"id"));
            if(id=="" || !chat.TryGetProperty("chat_messages",out var messages) || messages.ValueKind!=JsonValueKind.Array)return;
            chat.TryGetProperty("project",out var project);
            string group=FirstText(Str(chat,"project_uuid"),Str(chat,"project_id"),Str(project,"uuid"),assigned.GetValueOrDefault(id,""));
            string name=FirstText(Str(chat,"project_name"),Str(project,"name"),names.GetValueOrDefault(group,""));
            if(group=="")group=name==""?"unassigned":"named-"+Key(name);
            if(!allow(group)){imported++;return;}
            var lines=new List<ArchiveLine>();
            var seen=new HashSet<string>();
            long updated=Timestamp(FirstText(Str(chat,"updated_at"),Str(chat,"created_at")));
            foreach(var message in messages.EnumerateArray()){
                string sender=Str(message,"sender");
                if(sender is not ("human" or "assistant" or "user"))continue;
                string uuid=Str(message,"uuid");
                if(uuid!="" && !seen.Add(uuid))continue;
                string text=ClaudeText(message);
                if(string.IsNullOrWhiteSpace(text))continue;
                updated=Math.Max(updated,Timestamp(Str(message,"created_at")));
                lines.Add(new(sender=="assistant"?"Claude":"You",text));
            }
            if(lines.Count==0)return;
            index.Projects[group]=new(Title(FirstText(name,index.Projects.GetValueOrDefault(group)?.Name??"",
                group=="unassigned"?"Chats":"Project "+group[..Math.Min(8,group.Length)])),[],false);
            save(new(id,Title(FirstText(Str(chat,"name"),Str(chat,"title"),lines[0].Text)),group,updated,
                Flag(chat,"is_archived"),Flag(chat,"is_starred"),lines.Count),lines);
            imported++;
        }
        // Process one conversation at a time, without extracting ZIP paths or loading the whole account into memory.
        static async Task Parse(Stream stream,Action<JsonElement> handle)
        {
            await foreach(var item in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(stream).ConfigureAwait(false))
                if(item.ValueKind==JsonValueKind.Object)handle(item);
        }
        if(Path.GetExtension(file).Equals(".zip",StringComparison.OrdinalIgnoreCase)){
            using var zip=ZipFile.OpenRead(file);
            foreach(string part in new[]{"projects","conversations"})
                foreach(var entry in zip.Entries.Where(e=>Regex.IsMatch(e.Name,"^"+part+@"([_-]\d+)?\.json$",RegexOptions.IgnoreCase))){
                    using var stream=entry.Open();
                    Parse(stream,part=="projects"?Project:Conversation).GetAwaiter().GetResult();
                }
        }else{
            using var stream=File.OpenRead(file);
            Parse(stream,Conversation).GetAwaiter().GetResult();
        }
        if(imported==0)throw new InvalidDataException("No Claude conversations found.");
    }
}
