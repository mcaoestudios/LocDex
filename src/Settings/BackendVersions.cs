using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace LocDex;
public partial class Shell
{
    internal static string? EngineFileVersion(string engine,string? program){
        if(program==null || !PcSetup.Local(program) || !File.Exists(program))return null;
        var root=EngineSetup.Root(program);
        // Python's executable version describes Python. Look for the actual native engine instead.
        foreach(var candidate in new[]{program,Path.Combine(root,"bin",engine.ToLowerInvariant()+".exe"),
            Path.Combine(root,engine.ToLowerInvariant()+".exe")}){
            if(!Path.GetFileName(candidate).Equals(engine+".exe",StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))continue;
            var version=FileVersionInfo.GetVersionInfo(candidate);
            foreach(var value in new[]{version.ProductVersion,version.FileVersion})
                if(VersionLabel(value) is {} label)return label;
        }
        var manifest=Path.Combine(root,"pyproject.toml");
        if(!File.Exists(manifest) || new FileInfo(manifest).Length>1024*1024)return null;
        var project=Regex.Match(File.ReadAllText(manifest),@"(?ms)^\[project\]\s*\r?\n(.*?)(?=^\[|\z)").Groups[1].Value;
        var package=Regex.Match(project,"(?m)^name\\s*=\\s*[\"']([^\"']+)[\"']").Groups[1].Value;
        if(!package.Equals(engine,StringComparison.OrdinalIgnoreCase))return null;
        return VersionLabel(Regex.Match(project,"(?m)^version\\s*=\\s*[\"']([^\"']+)[\"']").Groups[1].Value);
    }

    static string? VersionLabel(string? version){
        if(string.IsNullOrWhiteSpace(version))return null;
        var value=version.Trim();
        return value.Length<=80 && Regex.IsMatch(value,@"^v?\d+\.\d+(?:\.\d+){0,2}(?:[-+][0-9A-Za-z.-]+)?$")?value:null;
    }

    static string? RunningEngineVersion(string engine,int port){
        using var listener=ExternalServer.Open(engine,port);
        if(EngineFileVersion(engine,listener.MainModule?.FileName) is {} direct &&
            string.Equals(Path.GetFileName(listener.MainModule?.FileName),engine+".exe",StringComparison.OrdinalIgnoreCase))
            return direct;
        // A Python server can wrap a native child. Use the verified listener's process tree.
        var parents=new List<int>{listener.Id};
        for(int depth=0;depth<3 && parents.Count>0;depth++){
            var children=new List<int>();
            foreach(int parent in parents.Take(20)){
                if(!PcSetup.Query("cimv2",$"SELECT ProcessId FROM Win32_Process WHERE ParentProcessId={parent}",
                    row=>children.Add(Convert.ToInt32(row.Properties_.Item("ProcessId").Value))))continue;
            }
            foreach(int pid in children.Take(20)){
                using var child=Process.GetProcessById(pid);
                var image=child.MainModule?.FileName;
                if(image!=null && Path.GetFileName(image).Equals(engine+".exe",StringComparison.OrdinalIgnoreCase) &&
                   !child.HasExited && EngineFileVersion(engine,image) is {} version)return version;
            }
            parents=children;
        }
        return null;
    }

    void AboutBackendVersions(){
        var rows=new Dictionary<string,TextBlock>();
        foreach(var name in new[]{"Basalt","Strata"}){
            SettingsHeading(name+(library.Engines.Selected==name?" · selected backend":""));
            var detail=new TextBlock{Text="Checking installed and running versions…",TextWrapping=TextWrapping.Wrap,
                Foreground=Paint("#C4C4C4"),Margin=new(0,8,0,8)};
            rows[name]=detail;
            PageBody.Children.Add(detail);
        }
        Option("Backend versions","Read the selected installation and local server status.","Refresh",()=>_=RefreshAboutBackends(rows));
        _=RefreshAboutBackends(rows);
    }

    int aboutVersionRevision;
    async Task RefreshAboutBackends(Dictionary<string,TextBlock> rows){
        int revision=++aboutVersionRevision;
        var snapshots=new[]{"Basalt","Strata"}.Select(name=>(name,profile:EngineFor(name).Copy(),program:ProgramFor(name))).ToArray();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var http=new HttpClient(new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false})
            {MaxResponseContentBufferSize=1024*1024};
        foreach(var (name,p,program) in snapshots){
            string installed="Unknown";
            try{installed=await Task.Run(()=>EngineFileVersion(name,program))??(program==null?"Not detected":"Version unavailable");}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception){}
            string runtime="Offline";
            try{
                using var response=await http.GetAsync($"http://127.0.0.1:{p.Port}/health",timeout.Token);
                response.EnsureSuccessStatusCode();
                using var json=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
                var health=json.RootElement;
                bool online=health.TryGetProperty("service",out var service) && service.GetString()==name.ToLowerInvariant() &&
                    health.TryGetProperty("status",out var status) && status.GetString()=="ok";
                if(online){
                    string? live=health.TryGetProperty("version",out var version) && version.ValueKind==JsonValueKind.String
                        ?VersionLabel(version.GetString()):null;
                    try{live??=await Task.Run(()=>RunningEngineVersion(name,p.Port));}
                    catch(Exception ex) when(ex is InvalidOperationException or ArgumentException or IOException or
                        UnauthorizedAccessException or System.ComponentModel.Win32Exception){}
                    runtime=(library.Engines.Selected==name?"Connected":"Running")+
                        (live==null?" · version not reported":" · "+live);
                }else runtime="No matching backend response";
            }catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException){
                runtime=ex is OperationCanceledException?"No response":"Offline";
            }
            if(revision!=aboutVersionRevision || closing || !inSettings || PageTitle.Text!="About LocDex" || !PageBody.Children.Contains(rows[name]))return;
            rows[name].Text=$"Installed · {installed}\n{program??"No installation selected"}\nIn use · {runtime}\nhttp://127.0.0.1:{p.Port}";
        }
    }
}
