using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocDex;

// Optional local fallback. Existing configured live indexes remain preferred.
internal static class LocalSourceIndex
{
    sealed record Entry(string Path,DateTime Stamp,long Length,string[] Terms);
    sealed class Project : IDisposable{
        internal readonly Dictionary<string,Entry> Files=new(StringComparer.OrdinalIgnoreCase);
        internal readonly HashSet<string> Dirty=new(StringComparer.OrdinalIgnoreCase);
        internal readonly object Gate=new();
        internal FileSystemWatcher? Watcher;
        internal bool Rescan=true,Limited;
        public void Dispose()=>Watcher?.Dispose();
    }
    static readonly Dictionary<string,Project> projects=new(StringComparer.OrdinalIgnoreCase);
    internal static void Release(string root){
        root=Path.GetFullPath(root);
        lock(projects)if(projects.Remove(root,out var project))project.Dispose();
    }
    static readonly HashSet<string> extensions=new(StringComparer.OrdinalIgnoreCase){".cs",".cpp",".c",".h",".hpp",".js",".mjs",".ts",".tsx",".jsx",".py",".rs",".go",".java",".kt",".swift",".md",".txt",".json",".yaml",".yml",".toml",".xml",".xaml",".css",".html",".ps1",".sh",".cmake",".sql"};
    static readonly HashSet<string> excluded=new(StringComparer.OrdinalIgnoreCase){".git",".codex",".state",".obsidian",".vs","node_modules","bin","obj","dist","build",".venv","venv","__pycache__","secrets","credentials"};
    static readonly Regex words=new(@"[A-Za-z_][A-Za-z0-9_]{2,63}",RegexOptions.NonBacktracking);
    internal static bool Eligible(string root,string file){
        string relative=Path.GetRelativePath(root,file);
        if(Path.IsPathRooted(relative) || relative==".." || relative.StartsWith(".."+Path.DirectorySeparatorChar))return false;
        var parts=relative.Split(Path.DirectorySeparatorChar);
        if(parts.Any(part=>excluded.Contains(part) || part.StartsWith('.')))return false;
        string name=Path.GetFileName(file);
        if(name.Equals("auth.json",StringComparison.OrdinalIgnoreCase) || name.Equals("workspace.json",StringComparison.OrdinalIgnoreCase) ||
            name.Equals("allowed-paths.json",StringComparison.OrdinalIgnoreCase))return false;
        return extensions.Contains(Path.GetExtension(file)) && !name.Contains("secret",StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("credential",StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".lock",StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("package-lock.json",StringComparison.OrdinalIgnoreCase);
    }
    static Entry? Read(string root,string file){
        if(!Eligible(root,file) || !File.Exists(file))return null;
        AppPaths.CheckParents(file);
        var info=new FileInfo(file);
        if(info.Length>262144)return null;
        string text=File.ReadAllText(file,new System.Text.UTF8Encoding(false,true));
        if(text.Contains('\0'))return null;
        string[] terms=words.Matches(Path.GetRelativePath(root,file)+" "+text).Select(match=>match.Value.ToLowerInvariant()).Distinct().Take(64).ToArray();
        return new(file,info.LastWriteTimeUtc,info.Length,terms);
    }
    internal static Task<string> Search(string root,string query,int offset,CancellationToken ct)=>Task.Run(()=>{
        root=Path.GetFullPath(root);AppPaths.CheckParents(root);
        Project project;
        lock(projects){
            if(!projects.TryGetValue(root,out project!)){
                if(projects.Count>=2){var first=projects.First();first.Value.Dispose();projects.Remove(first.Key);}
                project=new Project();projects[root]=project;
                var watcher=new FileSystemWatcher(root){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Size};
                void Dirty(object sender,FileSystemEventArgs args){
                    string relative=Path.GetRelativePath(root,args.FullPath);
                    if(relative.Split(Path.DirectorySeparatorChar).Any(part=>excluded.Contains(part) || part.StartsWith('.')))return;
                    lock(project.Gate){
                    if(Directory.Exists(args.FullPath) || project.Files.Keys.Any(file=>file.StartsWith(args.FullPath+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) || project.Dirty.Count>=2048)project.Rescan=true;
                    else project.Dirty.Add(args.FullPath);
                }}
                watcher.Changed+=Dirty;watcher.Created+=Dirty;watcher.Deleted+=Dirty;
                watcher.Renamed+=(_,args)=>{Dirty(watcher,args);lock(project.Gate){project.Dirty.Add(args.OldFullPath);project.Rescan=true;}};
                watcher.Error+=(_,_)=>{lock(project.Gate)project.Rescan=true;};
                project.Watcher=watcher;watcher.EnableRaisingEvents=true;
            }
        }
        lock(project.Gate){
            if(project.Rescan){
                var pending=new Stack<string>();pending.Push(root);project.Files.Clear();project.Limited=false;
                int seen=0;long bytes=0;
                while(pending.Count>0){
                    ct.ThrowIfCancellationRequested();string folder=pending.Pop();
                    try{foreach(string path in Directory.EnumerateFileSystemEntries(folder)){
                        ct.ThrowIfCancellationRequested();FileAttributes attributes;
                        try{attributes=File.GetAttributes(path);}
                        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){project.Limited=true;continue;}
                        if((attributes&FileAttributes.ReparsePoint)!=0)continue;
                        if((attributes&FileAttributes.Directory)!=0){if(!excluded.Contains(Path.GetFileName(path)) && !Path.GetFileName(path).StartsWith('.'))pending.Push(path);continue;}
                        if(!Eligible(root,path))continue;
                        if(++seen>8000 || (bytes+=new FileInfo(path).Length)>64L*1024*1024){project.Limited=true;pending.Clear();break;}
                        try{var entry=Read(root,path);if(entry!=null)project.Files[path]=entry;}
                        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException){project.Limited=true;}
                    }}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){project.Limited=true;}
                }
                project.Rescan=false;project.Dirty.Clear();
            }else foreach(string file in project.Dirty.ToArray()){
                ct.ThrowIfCancellationRequested();
                if(Directory.Exists(file)){project.Rescan=true;continue;}
                try{var entry=Read(root,file);if(entry==null)project.Files.Remove(file);else project.Files[file]=entry;}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException){project.Files.Remove(file);project.Limited=true;}
                project.Dirty.Remove(file);
            }
            var terms=words.Matches(query).Select(match=>match.Value.ToLowerInvariant()).Distinct().ToArray();
            var ranked=project.Files.Values.Select(file=>new{file,score=terms.Sum(term=>(file.Path.Contains(term,StringComparison.OrdinalIgnoreCase)?4:0)+(file.Terms.Contains(term)?1:0))})
                .Where(item=>item.score>0).OrderByDescending(item=>item.score).ThenBy(item=>item.file.Path,StringComparer.OrdinalIgnoreCase).ToArray();
            return JsonSerializer.Serialize(new{status="ok",mode="built-in source index",project=root,coverage=project.Limited?"partial: file/byte/permission limits reached":"eligible source files",refreshPending=project.Rescan,
                total=ranked.Length,offset,nextOffset=offset+8<ranked.Length?(int?)(offset+8):null,
                results=ranked.Skip(offset).Take(8).Select(item=>new{path=Path.GetRelativePath(root,item.file.Path),score=item.score,modifiedUtc=item.file.Stamp}),
                note="Lexical candidates only. Read current source to verify. Excluded/generated/private files are not indexed."});
        }
    },ct);
}
