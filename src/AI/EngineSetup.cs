using Microsoft.Win32;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace LocDex;

internal static class EngineSetup
{
    internal static string ReleasesUrl(string name)=>name=="Basalt"?
        "https://github.com/jesdga95/basalt/releases/latest":"https://github.com/Niko1221/Strata/releases/latest";

    internal static string Root(string program){
        var dir=Path.GetDirectoryName(program)!;
        if(Path.GetFileName(program).Equals("python.exe",StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(Path.Combine(dir,Path.GetFileName(dir).Equals("Scripts",StringComparison.OrdinalIgnoreCase)?@"..\..":".."));
        return Path.GetFileName(dir).Equals("bin",StringComparison.OrdinalIgnoreCase)?Path.GetFullPath(Path.Combine(dir,"..")):dir;
    }
    internal static Version? VersionOf(string folder,string prefix){
        var label=Path.GetFileName(folder);
        if(label.StartsWith(prefix+"-",StringComparison.OrdinalIgnoreCase))label=label[(prefix.Length+1)..];
        return Version.TryParse(label.TrimStart('v','V'),out var version)?version:null;
    }
    internal static IEnumerable<string> Versions(string parent,string prefix){
        try{return Directory.EnumerateDirectories(parent).Take(100)
            .Where(d=>VersionOf(d,prefix)!=null).OrderByDescending(d=>VersionOf(d,prefix)).ToArray();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return [];}
    }
    internal static string? Resolve(string name,string folder){
        if(!PcSetup.Local(folder) || !Directory.Exists(folder))return null;
        return Direct(name,folder)??Direct(name,Path.Combine(folder,"current"))??
            Versions(folder,name).Select(d=>Direct(name,d)).FirstOrDefault(p=>p!=null);
    }
    // A setup file can suggest an installation, never supply a command or approve a launcher.
    internal static string SetupFolder(string name,string choice){
        const string invalid="Choose the actual local installation folder in Settings → Models.";
        if(!PcSetup.Local(choice) || choice.AsSpan(2).Contains(':') ||
           !Path.GetFullPath(choice).Equals(choice,StringComparison.OrdinalIgnoreCase))throw new IOException(invalid);
        var folder=Path.TrimEndingDirectorySeparator(choice);
        AppPaths.CheckParents(folder);
        var program=Resolve(name,folder)??throw new IOException(invalid);
        AppPaths.CheckParents(program);
        using var handle=File.OpenHandle(program);
        var actual=AppPaths.OpenedPath(handle,program);
        var prefix=Path.EndsInDirectorySeparator(folder)?folder:folder+Path.DirectorySeparatorChar;
        if(!actual.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new IOException(invalid);
        return actual[..folder.Length];
    }
    internal static string? Python(string root)=>new[]{@".venv\Scripts\python.exe",@"python\python.exe"}
        .Select(part=>Path.Combine(root,part)).FirstOrDefault(File.Exists);
    internal static void Runtime(string name,EngineProfile p){
        p.ServerPython=p.CudaBin="";
        if(name!="Basalt" || p.Config=="")return;
        var root=Root(p.Program);
        if(!File.Exists(Path.Combine(root,"serve","server.py")))return;
        p.ServerPython=Python(root)??throw new InvalidDataException("Basalt’s Python runtime is missing. Finish the backend setup or choose an existing launcher.");
        var parent=Directory.GetParent(root);
        var dirs=new List<string>{Path.Combine(root,"cuda")};
        if(Environment.GetEnvironmentVariable("CUDA_PATH") is {} cuda && PcSetup.Local(cuda))dirs.Add(cuda);
        if(parent!=null && parent.Name.Equals(name,StringComparison.OrdinalIgnoreCase))
            dirs.AddRange(Versions(parent.FullName,"cuda").Where(d=>Path.GetFileName(d).StartsWith("cuda-",StringComparison.OrdinalIgnoreCase)));
        foreach(var d in dirs)
            foreach(var bin in new[]{Path.Combine(d,"bin","x64"),Path.Combine(d,"bin")}){
                try{if(Directory.Exists(bin) && Directory.EnumerateFiles(bin,"cudart64*.dll").Any()){p.CudaBin=bin;return;}}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
            }
    }
    internal static int ProfilePort(string name,JsonElement doc,int fallback){
        if(doc.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Choose a server profile.");
        if(name=="Basalt"){
            if(!doc.TryGetProperty("models",out var models) || models.ValueKind!=JsonValueKind.Array || models.GetArrayLength()==0)
                throw new InvalidDataException("Choose a Basalt server profile containing configured models.");
            if(!doc.TryGetProperty("server",out doc))return 8080;
        }else if(!doc.TryGetProperty("exe",out var exe) || exe.ValueKind!=JsonValueKind.String || !doc.TryGetProperty("args",out var args) || args.ValueKind!=JsonValueKind.Array)
            throw new InvalidDataException("Choose a Strata engine profile with exe and args.");
        if(doc.TryGetProperty("host",out var host) && host.GetString() is not ("127.0.0.1" or "localhost"))
            throw new InvalidDataException("Choose a loopback-only server configuration.");
        int port=doc.TryGetProperty("port",out var number)?number.GetInt32():fallback;
        return port is >=1024 and <=65535?port:throw new InvalidDataException("Choose a port between 1024 and 65535.");
    }
    internal static string[] Profiles(string name,string program,string installation){
        var root=Root(program);
        var files=new List<string>();
        var roots=new List<string>{root};
        if(PcSetup.Local(installation))roots.Add(installation);
        if(Directory.GetParent(root) is {} parent && parent.Name.Equals(name,StringComparison.OrdinalIgnoreCase))roots.Add(parent.FullName);
        foreach(var dir in roots.SelectMany(r=>new[]{r,Path.Combine(r,"run"),Path.Combine(r,"config"),Path.Combine(r,"profiles")}).Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                if(!Directory.Exists(dir) || File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))continue;
                foreach(var path in Directory.EnumerateFiles(dir,"*.json").Take(100)){
                    if(Path.GetFileName(path).Contains(".totals.",StringComparison.OrdinalIgnoreCase) ||
                        Path.GetFileName(path).StartsWith(".locdex-esp-",StringComparison.OrdinalIgnoreCase))continue;
                    try{
                        var f=new FileInfo(path);
                        if(f.Length>1024*1024 || f.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                        using var cfg=JsonDocument.Parse(File.ReadAllBytes(path));
                        ProfilePort(name,cfg.RootElement,8080);
                        files.Add(path);
                    }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or InvalidDataException){}
                }
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
        return files.ToArray();
    }
    internal static string? Direct(string name,string folder)
    {
        try{
            if(!PcSetup.Local(folder))return null;
            if(name=="Basalt")
                return new[]{"basalt.exe",@"bin\basalt.exe"}.Select(n=>Path.Combine(folder,n)).FirstOrDefault(File.Exists);
            foreach(var root in new[]{folder,Path.Combine(folder,"terminal","current")}){
                if(!File.Exists(Path.Combine(root,"serve","server.py")))continue;
                foreach(string exe in new[]{@"python\python.exe",@".venv\Scripts\python.exe"}){
                    var path=Path.Combine(root,exe);
                    if(File.Exists(path))return path;
                }
            }
            return new[]{"strata-desktop.exe","Strata.exe"}.Select(n=>Path.Combine(folder,n)).FirstOrDefault(File.Exists);
        }catch(Exception ex) when(ex is IOException or ArgumentException or UnauthorizedAccessException){return null;}
    }
    internal static string? Detect(string name)
    {
        var candidates=new List<string>();
        var installations=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var suffix in new[]{"_HOME","_DATA_DIR"})
            if(Environment.GetEnvironmentVariable(name.ToUpperInvariant()+suffix) is {} dir && PcSetup.Local(dir)){candidates.Add(dir);installations.Add(dir);}
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach(string parent in new[]{local,Path.Combine(local,"Programs"),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)}){
            candidates.Add(Path.Combine(parent,name));
            candidates.Add(Path.Combine(parent,name,"current"));
        }
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),name));
        foreach(var drive in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed))
            candidates.Add(Path.Combine(drive.Name,"AI",name));
        foreach(string path in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')){
            var main=path.Trim('"',' ');
            if(!Path.IsPathFullyQualified(main) || main.StartsWith('\\'))continue;
            candidates.Add(main);
            if(Path.GetFileName(main).Equals("bin",StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(main) is {} root)candidates.Add(root);
        }
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine}){
            try{
                using var apps=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if(apps==null)continue;
                foreach(var id in apps.GetSubKeyNames().Where(i=>i.Contains(name,StringComparison.OrdinalIgnoreCase))){
                    using var app=apps.OpenSubKey(id);
                    if(app?.GetValue("InstallLocation") is string dir){candidates.Add(dir);installations.Add(dir);}
                }
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
        }
        foreach(var folder in candidates.Distinct(StringComparer.OrdinalIgnoreCase)){
            if(!PcSetup.Local(folder))continue;
            if((installations.Contains(folder) || Path.GetFileName(folder).Equals(name,StringComparison.OrdinalIgnoreCase)?Resolve(name,folder):Direct(name,folder)) is {} found)return found;
        }
        return null;
    }
    internal static async Task<string?> Probe(int port){
        try{
            using var client=new HttpClient(new SocketsHttpHandler{UseCookies=false,UseProxy=false,AllowAutoRedirect=false})
                {Timeout=TimeSpan.FromSeconds(2),MaxResponseContentBufferSize=65536};
            var h=await client.GetFromJsonAsync<JsonElement>($"http://127.0.0.1:{port}/health");
            if(h.GetProperty("status").GetString()!="ok")return null;
            return h.GetProperty("service").GetString() switch{"basalt"=>"Basalt","strata"=>"Strata",_=>null};
        }catch(Exception ex) when(ex is not OutOfMemoryException){return null;}
    }
}
