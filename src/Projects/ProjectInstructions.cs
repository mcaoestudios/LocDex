using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LocDex;

internal sealed class ProjectInstructions
{
    readonly Dictionary<string,string> delivered=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> scopes=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,(long Length,long Stamp)> observed=new(StringComparer.OrdinalIgnoreCase);
    internal void Reset(){delivered.Clear();scopes.Clear();observed.Clear();}
    internal async Task<string> Read(string root,string target,
        Func<string,Task<bool>> permitted,CancellationToken ct)
    {
        root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string directory=Path.GetDirectoryName(Path.GetFullPath(target))??root;
        string relativeDirectory=Path.GetRelativePath(root,directory);
        if(Path.IsPathRooted(relativeDirectory) || relativeDirectory==".." || relativeDirectory.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))
            throw new InvalidDataException("Instruction target is outside the project.");
        var folders=new Stack<string>();
        for(string? current=directory;current!=null;current=Path.GetDirectoryName(current)){
            folders.Push(current);
        }
        string SelectInstructions(string folder){
            string preferred=Path.Combine(folder,"AGENTS.override.md");
            AppPaths.CheckParents(preferred);
            return File.Exists(preferred)?preferred:Path.Combine(folder,"AGENTS.md");
        }
        string global=SelectInstructions(AppPaths.Home);
        string config=AppPaths.Child(AppPaths.Home,"instructions.json");
        if(File.Exists(config)){
            AppPaths.CheckParents(config);
            if(new FileInfo(config).Length>4096)throw new InvalidDataException("Instruction configuration is too large.");
            using var json=JsonDocument.Parse(await File.ReadAllTextAsync(config,ct));
            if(json.RootElement.TryGetProperty("GlobalInstructions",out var setting)){
                global=setting.GetString()??throw new InvalidDataException("GlobalInstructions must be a local absolute file path.");
                if(!Path.IsPathFullyQualified(global) || global.StartsWith('\\'))
                    throw new InvalidDataException("GlobalInstructions must be a local absolute file path.");
                if(!File.Exists(global))throw new InvalidDataException("The configured global instruction file is missing.");
            }
        }
        var sources=new List<(string File,string Scope)>{(global,"global")};
        sources.AddRange(folders.Select(folder=>(SelectInstructions(folder),folder)));
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var text=new StringBuilder();
        var pending=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var nextObserved=new Dictionary<string,(long Length,long Stamp)>(StringComparer.OrdinalIgnoreCase);
        var nextScopes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        int bytes=0;
        foreach(var source in sources){
            string file=Path.GetFullPath(source.File);
            if(!seen.Add(file))continue;
            AppPaths.CheckParents(file);
            string? previous=scopes.GetValueOrDefault(source.Scope);
            if(!File.Exists(file)){
                if(previous!=null){
                    text.Append("Instructions previously loaded from ").Append(previous).AppendLine(" no longer apply.");
                    nextScopes[source.Scope]="";
                }
                continue;
            }
            var info=new FileInfo(file);
            var stamp=(info.Length,info.LastWriteTimeUtc.Ticks);
            if(info.Length>32768-bytes)throw new InvalidDataException("Applicable project instructions exceed 32 KiB. They were not truncated.");
            bytes+=(int)info.Length;
            if(string.Equals(previous,file,StringComparison.OrdinalIgnoreCase) && observed.GetValueOrDefault(file)==stamp && delivered.ContainsKey(file)){
                nextScopes[source.Scope]=file;
                continue;
            }
            if(!await permitted(file))throw new InvalidDataException("Permission to read applicable project instructions was denied.");
            byte[] raw=await File.ReadAllBytesAsync(file,ct);
            bytes+=raw.Length-(int)stamp.Length;
            if(bytes>32768)throw new InvalidDataException("Applicable project instructions exceed 32 KiB. They were not truncated.");
            string body=new UTF8Encoding(false,true).GetString(raw).TrimStart('\uFEFF');
            if(body.Contains('\0'))throw new InvalidDataException("Project instructions contain invalid text.");
            string fingerprint=Convert.ToHexString(SHA256.HashData(raw));
            bool changedScope=previous!=null && !string.Equals(previous,file,StringComparison.OrdinalIgnoreCase);
            if(changedScope && previous!.Length>0)text.Append("Instructions previously loaded from ").Append(previous).AppendLine(" are superseded.");
            if(changedScope || delivered.GetValueOrDefault(file)!=fingerprint){
                if(!changedScope && delivered.ContainsKey(file))text.Append("Updated instructions supersede the earlier version of ").Append(file).AppendLine(".");
                text.Append("Project instructions from ").Append(file).Append(" (scope ").Append(source.Scope).AppendLine("):").AppendLine(body);
                pending[file]=fingerprint;
            }
            nextScopes[source.Scope]=file;
            nextObserved[file]=stamp;
        }
        foreach(var item in pending)delivered[item.Key]=item.Value;
        foreach(var item in nextObserved)observed[item.Key]=item.Value;
        foreach(var item in nextScopes)if(item.Value.Length==0)scopes.Remove(item.Key);else scopes[item.Key]=item.Value;
        return text.ToString();
    }
}
