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

    // Probe installation folders only. Do not enumerate user documents, profiles or model weights.
    internal static string? Resolve(string name,string folder)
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
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach(string parent in new[]{local,Path.Combine(local,"Programs"),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)}){
            candidates.Add(Path.Combine(parent,name));
            candidates.Add(Path.Combine(parent,name,"current"));
        }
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
                    if(app?.GetValue("InstallLocation") is string dir)candidates.Add(dir);
                }
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
        }
        foreach(var folder in candidates.Distinct(StringComparer.OrdinalIgnoreCase)){
            if(Resolve(name,folder) is {} direct)return direct;
            if(!Path.GetFileName(folder).Equals(name,StringComparison.OrdinalIgnoreCase))continue;
            try{
                if(!PcSetup.Local(folder) || !Directory.Exists(folder))continue;
                foreach(var dir in Directory.EnumerateDirectories(folder).Take(80).OrderByDescending(p=>Directory.GetLastWriteTimeUtc(p)))
                    if(Resolve(name,dir) is {} versioned)return versioned;
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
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
