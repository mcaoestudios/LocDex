using System.IO;
using System.Text.Json;

namespace LocDex;

internal static class ProjectCapabilities
{
    internal static string Inspect(string root,string? searchPath=null){
        root=Path.GetFullPath(root);
        AppPaths.CheckParents(root);
        if(!Directory.Exists(root))throw new DirectoryNotFoundException("The selected project folder is missing.");
        string[] tools=["git","dotnet","python","py","node","npm","cargo","pwsh","powershell"];
        bool LocalFolder(string path){try{return PcSetup.Local(path);}catch(Exception ex) when(ex is IOException or ArgumentException){return false;}}
        var folders=(searchPath??Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)
            .Select(part=>part.Trim().Trim('"')).Where(LocalFolder).Distinct(StringComparer.OrdinalIgnoreCase).Take(128).ToArray();
        bool Available(string tool){
            foreach(string folder in folders){
                try{
                    string file=Path.Combine(folder,tool+(tool=="npm"?".cmd":".exe"));
                    AppPaths.CheckParents(file);
                    if(File.Exists(file))return true;
                }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){}
            }
            return false;
        }
        bool Exists(string name)=>File.Exists(Path.Combine(root,name));
        var manifests=new List<string>();
        foreach(string name in new[]{"package.json","pyproject.toml","requirements.txt","Cargo.toml","go.mod","CMakeLists.txt","EXECUTION-PROFILE.json"})
            if(Exists(name))manifests.Add(name);
        if(Directory.EnumerateFiles(root,"*.csproj",SearchOption.TopDirectoryOnly).Take(1).Any())manifests.Add(".NET project");
        if(Directory.EnumerateFiles(root,"*.sln*",SearchOption.TopDirectoryOnly).Take(1).Any())manifests.Add(".NET solution");
        return JsonSerializer.Serialize(new{gitRepository=Directory.Exists(Path.Combine(root,".git")) || Exists(".git"),
            tools=tools.ToDictionary(tool=>tool,Available),manifests,
            note="Tool presence is discovery only. Inspect project instructions and validate the execution profile before running checks. No commands were executed."});
    }
}
