using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static LocDex.MigrationPolicy;

namespace LocDex;

internal record Evidence(string Kind,string Origin,string Text,long Stamp=0);

internal sealed class ProjectEvidence(HashSet<string> granted,CancellationToken ct)
{
    readonly List<Evidence> items=[];
    int remaining=12*1024*1024;
    internal bool Truncated {get;private set;}
    static readonly Regex sensitive=new(@"(?i)(?:password|passphrase|secret|api[_ -]?key|authorization|private.key|credential|cookie|bearer\s|access[_ -]?token|sk-[a-z0-9_-]{16}|gh[pousr]_|AKIA[A-Z0-9]{16}|[a-z0-9+/=_-]{64,})",RegexOptions.NonBacktracking);
    static readonly Regex decision=new(@"(?i)\b(decided|decision|because|instead|chose|chosen|agreed|rationale|tradeoff|reason|prefer|use .{0,35} over)\b");
    static readonly Regex issue=new(@"(?i)\b(todo|to do|next steps?|remaining|outstanding|unresolved|blocked|failed|issue|bug|pending|still need|fixme)\b");
    static readonly HashSet<string> skip=new(StringComparer.OrdinalIgnoreCase){
        ".git",".codex",".claude",".ssh",".aws",".azure","node_modules","vendor","dist","build","bin","obj","target",
        ".venv","venv",".vs",".idea","__pycache__",".cache","coverage","packages","out","AppData"
    };
    static readonly HashSet<string> textFiles=new(StringComparer.OrdinalIgnoreCase){
        ".cs",".xaml",".csproj",".fs",".sln",".go",".py",".ts",".tsx",".js",".jsx",".mjs",".rs",".c",".cpp",".h",".hpp",
        ".java",".kt",".rb",".php",".swift",".html",".css",".scss",".sql",".md",".txt",".vue",".ps1",".sh",".dart",".lua"
    };
    void Add(string kind,string origin,string text,long stamp=0)
    {
        ct.ThrowIfCancellationRequested();
        if(!granted.Contains(kind) || string.IsNullOrWhiteSpace(text))return;
        if(remaining<=0 || items.Count>=20000){Truncated=true;return;}
        if(text.Length>131072){text=text[..131072];Truncated=true;}
        if(sensitive.IsMatch(text))text=string.Join("\n",text.Split('\n').Where(line=>!sensitive.IsMatch(line)));
        if(string.IsNullOrWhiteSpace(text))return;
        if(text.Length>remaining){text=text[..remaining];Truncated=true;}
        remaining-=text.Length+origin.Length;
        items.Add(new(kind,origin,text,stamp));
    }

    internal void Conversations(ArchiveIndex index,string group,Func<string,List<ArchiveLine>> read)
    {
        if(!granted.Contains(Chats))return;
        foreach(var entry in index.Chats.Values.Where(c=>c.Group==group).OrderByDescending(c=>c.Updated)){
            int n=0;
            foreach(var line in read(entry.Id)){
                ct.ThrowIfCancellationRequested();
                string origin=$"{entry.Title} #{++n} · {line.Role}";
                string kind=issue.IsMatch(line.Text)?Issues:decision.IsMatch(line.Text)?Decisions:Chats;
                Add(kind,origin,line.Text);
                if(remaining<=0)return;
            }
        }
    }

    internal void CodexEvents(string home,IEnumerable<string> ids)
    {
        if(!granted.Overlaps([Commands,Diff,Agents]) || !ArchiveStore.ValidCodeHome("Codex",home))return;
        using var db=new HistoryDb(Path.Combine(home,"thread_history_1.sqlite"));
        foreach(string id in ids.Where(key=>Guid.TryParseExact(key,"D",out _))){
            ct.ThrowIfCancellationRequested();
            foreach(var row in db.Query($"SELECT item_type,item_json FROM thread_items WHERE thread_id='{id}' AND item_type IN ('commandExecution','fileChange','collabToolCall','collabAgentToolCall') ORDER BY rollout_ordinal")){
                var kind=row[0] switch{"commandExecution"=>Commands,"fileChange"=>Diff,_=>Agents};
                if(!granted.Contains(kind))continue;
                using var record=JsonDocument.Parse(row[1]);
                var obj=record.RootElement;
                foreach(var key in kind==Commands?new[]{"command","aggregatedOutput","output"}:kind==Diff?new[]{"changes","diff"}:new[]{"agentsStates","agentStates","result"}){
                    if(obj.TryGetProperty(key,out var value))Add(kind,"Codex "+id+" · "+key,value.ToString());
                }
            }
        }
    }

    static string Field(JsonElement item,string key)=>item.ValueKind==JsonValueKind.Object && item.TryGetProperty(key,out var val)
        && val.ValueKind==JsonValueKind.String?val.GetString()??"":"";
    internal void ClaudeEvents(string home,string group,HashSet<string> ids)
    {
        if(!granted.Overlaps([Commands,Diff,Agents]) || !ArchiveStore.ValidCodeHome("Claude Code",home))return;
        var options=new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint};
        foreach(var dir in Directory.EnumerateDirectories(Path.Combine(home,"projects"),"*",options)){
            if(ArchiveStore.ClaudeGroup(dir)!=group)continue;
            foreach(var file in Directory.EnumerateFiles(dir,"*.jsonl",options)){
                string name=Path.GetFileNameWithoutExtension(file);
                if(!ids.Contains(name))continue;
                var calls=new Dictionary<string,string>();
                foreach(var line in File.ReadLines(file)){
                    ct.ThrowIfCancellationRequested();
                    if(string.IsNullOrWhiteSpace(line))continue;
                    using var doc=JsonDocument.Parse(line);
                    var e=doc.RootElement;
                    if(!e.TryGetProperty("message",out var msg) || !msg.TryGetProperty("content",out var content) || content.ValueKind!=JsonValueKind.Array)continue;
                    foreach(var block in content.EnumerateArray()){
                        if(Field(block,"type")=="tool_use"){
                            string kind=Field(block,"name") switch{"Bash" or "PowerShell"=>Commands,"Edit" or "Write" or "MultiEdit"=>Diff,"Agent" or "Task"=>Agents,_=>""};
                            if(!granted.Contains(kind))continue;
                            calls[Field(block,"id")]=kind;
                            if(kind!=Agents && block.TryGetProperty("input",out var input))Add(kind,name+" · "+Field(block,"name"),input.ToString());
                        }else if(Field(block,"type")=="tool_result" && calls.TryGetValue(Field(block,"tool_use_id"),out var kind) &&
                                block.TryGetProperty("content",out var result)){
                            if(result.ValueKind==JsonValueKind.String)Add(kind,name+" · result",result.GetString()!);
                            if(result.ValueKind==JsonValueKind.Array)foreach(var part in result.EnumerateArray())
                                if(Field(part,"type")=="text")Add(kind,name+" · result",Field(part,"text"));
                        }
                    }
                }
            }
        }
    }

    internal static bool ValidRoot(string root){
        if(!Path.IsPathFullyQualified(root) || root.StartsWith('\\') || root.StartsWith('/') ||
            !Directory.Exists(root) || Path.GetPathRoot(root)==root || root.Equals(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),StringComparison.OrdinalIgnoreCase))return false;
        for(var d=new DirectoryInfo(root);d!=null;d=d.Parent)
            if(d.Attributes.HasFlag(FileAttributes.ReparsePoint) || d.Name is ".git" or ".codex" or ".claude")return false;
        return true;
    }
    internal async Task WorkingTree(string root,List<Evidence> previous)
    {
        if(!ValidRoot(root))throw new IOException("Working folder unavailable");
        if(granted.Overlaps([Code,Layout])){
            var reuse=previous.Where(e=>e.Kind==Code).ToDictionary(e=>e.Origin);
            var options=new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System};
            var dirs=new Queue<string>();dirs.Enqueue(root);
            int count=0;
            while(dirs.TryDequeue(out var dir)){
                ct.ThrowIfCancellationRequested();
                foreach(var sub in Directory.EnumerateDirectories(dir,"*",options)){
                    string name=Path.GetFileName(sub);
                    if(skip.Contains(name) || name.StartsWith('.') || sensitive.IsMatch(name))continue;
                    if(dirs.Count>=5000){Truncated=true;break;}
                    dirs.Enqueue(sub);
                }
                foreach(var file in Directory.EnumerateFiles(dir,"*",options)){
                    ct.ThrowIfCancellationRequested();
                    if(++count>40000 || remaining<=0){Truncated=true;dirs.Clear();break;}
                    string name=Path.GetFileName(file);
                    if(name.StartsWith('.') || sensitive.IsMatch(name) || !textFiles.Contains(Path.GetExtension(name)))continue;
                    string relative=Path.GetRelativePath(root,file);
                    Add(Layout,"Project structure",relative);
                    if(!granted.Contains(Code))continue;
                    var info=new FileInfo(file);
                    if(info.Length>512*1024){Truncated=true;continue;}
                    var stamp=info.LastWriteTimeUtc.Ticks;
                    if(reuse.TryGetValue(relative,out var cached) && cached.Stamp==stamp)Add(Code,relative,cached.Text,stamp);
                    else{
                        string body=File.ReadAllText(file);
                        if(!body.Contains('\0'))Add(Code,relative,body,stamp);
                    }
                }
            }
        }
        if(!granted.Overlaps([Git,Status,Diff]) || !Directory.Exists(Path.Combine(root,".git")))return;
        string config=Path.Combine(root,".git","config");
        if(File.GetAttributes(Path.Combine(root,".git")).HasFlag(FileAttributes.ReparsePoint) ||
            File.GetAttributes(config).HasFlag(FileAttributes.ReparsePoint) ||
            Regex.IsMatch(File.ReadAllText(config),@"(?im)^\s*(\[\s*(filter|include|diff\s|credential|core\s)|fsmonitor\s*=|worktree\s*=)"))
            throw new IOException("External Git configuration cannot be indexed.");
        if(granted.Contains(Git)){
            await ReadGit(root,Git,"Branches",["branch","--list","--no-color"]);
            await ReadGit(root,Git,"Commits",["log","--all","-200","--format=%h %ad %s","--date=short","--no-show-signature"]);
        }
        if(granted.Contains(Status))await ReadGit(root,Status,"Working state",["status","--porcelain","--untracked-files=normal","--ignore-submodules=all"]);
        if(granted.Contains(Diff) && granted.Contains(Status))
            await ReadGit(root,Diff,"Working changes",["diff","--no-ext-diff","--no-textconv","--ignore-submodules=all","HEAD","--","*.cs","*.js","*.ts","*.py","*.rs","*.go","*.cpp","*.md","*.xaml"]);
    }
    async Task ReadGit(string root,string kind,string title,string[] args)
    {
        string? git=(Environment.GetEnvironmentVariable("PATH")??"").Split(';')
            .Where(p=>Path.IsPathFullyQualified(p) && !p.StartsWith('\\')).Select(p=>Path.Combine(p,"git.exe")).FirstOrDefault(File.Exists);
        if(git==null)throw new IOException("Git is unavailable.");
        var info=new ProcessStartInfo(git){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var key in info.Environment.Keys.Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())info.Environment.Remove(key);
        info.Environment["GIT_CONFIG_GLOBAL"]="NUL";
        info.Environment["GIT_CONFIG_NOSYSTEM"]="1";
        info.Environment["GIT_TERMINAL_PROMPT"]="0";
        info.Environment["GIT_NO_LAZY_FETCH"]="1";
        foreach(var arg in new[]{"--no-pager","--no-optional-locks","-c","core.fsmonitor=false","-c","core.hooksPath=NUL"}.Concat(args))info.ArgumentList.Add(arg);
        using var proc=Process.Start(info)??throw new IOException();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var stop=timeout.Token.Register(()=>{try{if(!proc.HasExited)proc.Kill();}catch(InvalidOperationException){}});
        var errors=proc.StandardError.ReadToEndAsync(timeout.Token);
        var buf=new char[131072];
        int read=await proc.StandardOutput.ReadBlockAsync(buf.AsMemory(),timeout.Token);
        if(read==buf.Length){Truncated=true;if(!proc.HasExited)proc.Kill();}
        await proc.WaitForExitAsync(timeout.Token);
        await errors;
        if(proc.ExitCode==0 || read==buf.Length)Add(kind,title,new string(buf,0,read));
    }
    internal List<Evidence> Finish(){
        if(Truncated)items.Add(new Evidence(Memory,"Coverage","Size limits reached. Some evidence is not included."));
        return items;
    }
    internal static string Search(IEnumerable<Evidence> data,string query,string[]? related=null)
    {
        var exact=SharedHistory.Terms(query);
        var terms=exact.Concat(related??[]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var matches=data.Select(e=>(e,score:terms.Sum(t=>e.Origin.Contains(t,StringComparison.OrdinalIgnoreCase)||e.Text.Contains(t,StringComparison.OrdinalIgnoreCase)?exact.Contains(t,StringComparer.OrdinalIgnoreCase)?3:1:0)))
            .Where(p=>p.score>0).OrderByDescending(p=>p.score).Take(6);
        return string.Join("\n\n",matches.Select(p=>{
            int pos=terms.Select(t=>p.e.Text.IndexOf(t,StringComparison.OrdinalIgnoreCase)).Where(i=>i>=0).DefaultIfEmpty(0).Min();
            int start=Math.Max(0,pos-180);
            return $"[{p.e.Kind} · {p.e.Origin}]\n"+p.e.Text.Substring(start,Math.Min(650,p.e.Text.Length-start));
        }));
    }
}
