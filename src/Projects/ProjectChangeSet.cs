using System.IO;
using System.Security.Cryptography;

namespace LocDex;

internal static class ProjectChangeSet
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,(long Length,long Stamp,string Hash)> fingerprints=new(StringComparer.OrdinalIgnoreCase);
    internal static bool Sensitive(string root,string file){
        var parts=Path.GetRelativePath(root,file).Split(Path.DirectorySeparatorChar);
        string name=parts[^1];
        return parts.Any(part=>part.Equals("secrets",StringComparison.OrdinalIgnoreCase) ||
            part.Equals("credentials",StringComparison.OrdinalIgnoreCase) || part.Equals(".ssh",StringComparison.OrdinalIgnoreCase)) ||
            name.Equals(".env",StringComparison.OrdinalIgnoreCase) || name.StartsWith(".env.",StringComparison.OrdinalIgnoreCase) ||
            new[]{"auth.json","credentials.json","secrets.json","id_rsa","id_ed25519"}.Contains(name,StringComparer.OrdinalIgnoreCase) ||
            new[]{".pem",".key",".pfx",".p12"}.Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase);
    }
    internal static bool RequiresSourceReview(string file)=>new[]{".cs",".cpp",".c",".h",".hpp",".js",".mjs",".ts",".tsx",".jsx",".py",".rs",".go",".java",".md",".txt",".json",".yaml",".yml",".toml",".xml",".xaml",".css",".html",".ps1",".sh",".sql"}.Contains(Path.GetExtension(file),StringComparer.OrdinalIgnoreCase);
    internal static Dictionary<string,string> Capture(string root,CancellationToken ct){
        root=Path.GetFullPath(root);
        AppPaths.CheckParents(root);
        var hashes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var pending=new Stack<string>();pending.Push(root);
        while(pending.Count>0){
            ct.ThrowIfCancellationRequested();
            string folder=pending.Pop();
            foreach(string entry in Directory.EnumerateFileSystemEntries(folder)){
                ct.ThrowIfCancellationRequested();
                var attributes=File.GetAttributes(entry);
                if((attributes&FileAttributes.ReparsePoint)!=0){
                    var link=new FileInfo(entry);
                    hashes[entry]="link:"+link.LinkTarget+"|"+link.LastWriteTimeUtc.Ticks;
                    continue;
                }
                if((attributes&FileAttributes.Directory)!=0){
                    if(Path.GetFileName(entry).Equals(".git",StringComparison.OrdinalIgnoreCase))continue;
                    pending.Push(entry);continue;
                }
                if(hashes.Count>=200000)throw new IOException("Project exceeds the bounded change-tracking file limit. Use a smaller project scope.");
                var info=new FileInfo(entry);
                long stamp=info.LastWriteTimeUtc.Ticks;
                // Never open credential material for change tracking.
                if(Sensitive(root,entry)){hashes[entry]="private-metadata:"+info.Length+"|"+stamp;continue;}
                if(info.Length>1048576){hashes[entry]="metadata:"+info.Length+"|"+stamp;continue;}
                if(fingerprints.TryGetValue(entry,out var cached) && cached.Length==info.Length && cached.Stamp==stamp){hashes[entry]=cached.Hash;continue;}
                using var file=File.OpenRead(entry);
                string hash=Convert.ToHexString(SHA256.HashData(file));
                hashes[entry]=hash;
                if(fingerprints.Count<200000)fingerprints[entry]=(info.Length,stamp,hash);
            }
        }
        return hashes;
    }
    internal static bool Same(Dictionary<string,string> first,Dictionary<string,string> second)=>
        first.Count==second.Count && first.All(file=>second.GetValueOrDefault(file.Key)==file.Value);
    internal static string Changes(Dictionary<string,string> before,Dictionary<string,string> after)=>
        string.Join("\n",before.Keys.Union(after.Keys,StringComparer.OrdinalIgnoreCase)
            .Where(file=>before.GetValueOrDefault(file)!=after.GetValueOrDefault(file))
            .Select(file=>(!before.ContainsKey(file)?"Added ":!after.ContainsKey(file)?"Deleted ":"Modified ")+file));
}
