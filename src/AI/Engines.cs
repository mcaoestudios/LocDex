using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LocDex;

public sealed class EngineProfile
{
    public string InstallFolder {get;set;}="";
    public List<string> ModelFolders {get;set;}=[];
    internal EngineProfile Copy(){
        var copy=(EngineProfile)MemberwiseClone();
        copy.ModelFolders=[..ModelFolders];
        return copy;
    }
    public int Port {get;set;}=8080;
    public string Program {get;set;}="";
    public string Config {get;set;}="";
    public string ServerPython {get;set;}="";
    public string CudaBin {get;set;}="";
    public string Fingerprint {get;set;}="";
    public bool Auto {get;set;}
    public bool Restart {get;set;}
}
public sealed class EngineChoices
{
    public bool Configured {get;set;}
    public string Selected {get;set;}="Basalt";
    public EngineProfile Basalt {get;set;}=new();
    public EngineProfile Strata {get;set;}=new(){Port=8095};
}

internal static partial class Basalt
{
    internal static async Task<bool> IdleUnload(CancellationToken ct){
        var h=await Health(ct);
        if(h.Loading)return false;
        if(!h.Loaded)return true;
        var state=await Get("status",ct);
        if(state.GetProperty("busy").GetBoolean() || state.GetProperty("queued").GetInt32()!=0)return false;
        using var response=await http.PostAsJsonAsync("v1/unload",new{model=h.Name},ct);
        if(!response.IsSuccessStatusCode)return false;
        var reply=await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if(reply.TryGetProperty("status",out var result) && result.GetString()=="unsupported"){
            var check=await Get("status",ct);
            return !check.GetProperty("busy").GetBoolean() && check.GetProperty("queued").GetInt32()==0;
        }
        return !(await Health(ct)).Loaded;
    }
}

public partial class Shell
{
    EngineProfile Profile=>EngineFor(library.Engines.Selected);
    Process? ownedEngine;
    bool Owned=>ownedEngine is {HasExited:false};
    CancellationTokenSource? engineStart;
    bool stoppingEngine,installing;
    void ConfigureEngine(){
        connectionRevision++;
        if(library.Engines.Selected!="Strata")library.Engines.Selected="Basalt";
        if(Profile.Port is <1024 or >65535)Profile.Port=library.Engines.Selected=="Strata"?8095:8080;
        Basalt.Configure(library.Engines.Selected,Profile.Port);
        selected=null;models=[];queuedModel=null;
        connection=Basalt.Engine+" offline";
        espRevision++;SetEsp(null);
        DisplayModel();
    }
    async Task InitialEngine(){
        await DetectEngines(true);
        if(closing)return;
        await Connect(start:Profile.Auto && Profile.Program!="");
        if(selected==null && Profile.Program=="" && !library.Engines.Configured && !inSettings && !closing)Page("Models");
    }
    static string Signature(EngineProfile p,byte[]? profileBytes=null){
        var runtime=p.ServerPython==""?"":"\n"+p.ServerPython+"\n"+p.CudaBin;
        string hash=Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(p.Program)+"\n"+p.Config+runtime)));
        if(p.Config.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
            if(profileBytes!=null)return hash+Convert.ToHexString(SHA256.HashData(profileBytes));
            using var cfg=File.OpenRead(p.Config);
            hash+=Convert.ToHexString(SHA256.HashData(cfg));
        }
        return hash;
    }
    static bool IsServerProfile(string path)=>Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase);
    const string ProfileRequired="Direct model files are disabled. Choose a JSON server profile in Settings → Models or connect to a running backend.";
    internal static ProcessStartInfo EngineCommand(string name,EngineProfile p){
        var dir=Path.GetDirectoryName(p.Program)!;
        var info=new ProcessStartInfo(p.Program){UseShellExecute=false,WorkingDirectory=dir,CreateNoWindow=true};
        if(p.Config=="")return info;
#if FLOW_TEST
        if(Path.GetFileName(p.Config)=="engine.mock"){
            info.WorkingDirectory=name=="Strata"?Directory.GetParent(dir)!.FullName:Directory.GetParent(dir)!.Parent!.FullName;
            foreach(var arg in new[]{"-m","serve.server"})info.ArgumentList.Add(arg);
            if(name=="Strata"){info.ArgumentList.Add("--engine");info.ArgumentList.Add("mock");}
            else info.ArgumentList.Add("--mock-engine");
            foreach(var arg in new[]{"--host","127.0.0.1","--port",p.Port.ToString()})info.ArgumentList.Add(arg);
            return info;
        }
#endif
        if(!IsServerProfile(p.Config))throw new InvalidDataException(ProfileRequired);
        if(name=="Basalt"){
            info.WorkingDirectory=Path.GetFileName(dir).Equals("bin",StringComparison.OrdinalIgnoreCase)?Directory.GetParent(dir)!.FullName:dir;
            if(p.ServerPython!=""){
                var script=Path.Combine(info.WorkingDirectory,"serve","server.py");
                if(!File.Exists(script) || !File.Exists(p.ServerPython) || (p.CudaBin!="" && !Directory.Exists(p.CudaBin)))
                    throw new InvalidDataException("Basalt runtime files are missing. Repair the backend or use Models → Configure to select its updated installation.");
                info.FileName=p.ServerPython;
                info.Environment["PYTHONUTF8"]="1";
                if(p.CudaBin!=""){
                    var bin=Path.GetFileName(p.CudaBin).Equals("x64",StringComparison.OrdinalIgnoreCase)?Path.GetDirectoryName(p.CudaBin):p.CudaBin;
                    info.Environment["PATH"]=p.CudaBin+";"+bin+";"+info.Environment["PATH"];
                }
                foreach(var arg in new[]{"-B",script,"--config",p.Config,"--engine-bin",p.Program})info.ArgumentList.Add(arg);
                return info;
            }
            foreach(var arg in new[]{"serve","--config",p.Config})info.ArgumentList.Add(arg);
        }else{
            info.WorkingDirectory=Directory.GetParent(dir)?.FullName??dir;
            if(Path.GetFileName(dir).Equals("Scripts",StringComparison.OrdinalIgnoreCase))info.WorkingDirectory=Directory.GetParent(info.WorkingDirectory)!.FullName;
            foreach(var arg in new[]{"-m","serve.server","--engine","strata","--config",p.Config,"--host","127.0.0.1","--port",p.Port.ToString()})info.ArgumentList.Add(arg);
        }
        return info;
    }
    Task<string>? startupFailure;
    internal static async Task<string> ReadStartupFailure(StreamReader reader){
        var buffer=new char[2048];
        string tail="",reason="";
        try{
            int n;
            while((n=await reader.ReadAsync(buffer).ConfigureAwait(false))>0){
                var text=tail+new string(buffer,0,n).ToLowerInvariant();
                if(text.Contains("out of memory") || text.Contains("outofmemory"))reason="Insufficient memory. Close other GPU workloads or choose a smaller configured model.";
                else if(text.Contains("modulenotfounderror") || text.Contains("dll load failed"))reason="A runtime dependency is missing. Repair the backend’s Python environment and GPU libraries.";
                else if(text.Contains("filenotfounderror") || text.Contains("no such file"))reason="A required file was missing. Check the model and file paths in the selected profile.";
                else if(text.Contains("address already in use") || text.Contains("winerror 10048"))reason="The server port is occupied. Check the port in your backend profile and Models.";
                tail=text.Length>64?text[^64..]:text;
            }
        }catch(Exception ex) when(ex is IOException or ObjectDisposedException){}
        return reason;
    }
    async Task StartEngine(CancellationToken ct){
        using var linked=engineStart=CancellationTokenSource.CreateLinkedTokenSource(ct);
        ct=linked.Token;
        try{
            using var probe=new TcpClient();
            try{
                await probe.ConnectAsync(System.Net.IPAddress.Loopback,Profile.Port,ct);
                // Release the probe before HTTP so a single-client server can accept the health request.
                probe.Close();
                // An existing listener is never adopted, stopped or replaced.
                using var check=CancellationTokenSource.CreateLinkedTokenSource(ct);
                check.CancelAfter(TimeSpan.FromSeconds(5));
                try{await Basalt.Health(check.Token);}
                catch(Exception) when(!ct.IsCancellationRequested){
                    throw new InvalidDataException($"Port {Profile.Port} is in use but did not return a ready {Basalt.Engine} service. Check which server is running and match its port in Models. No process was replaced.");
                }
                return;
            }catch(SocketException ex) when(ex.SocketErrorCode==SocketError.ConnectionRefused){}
            if(!Owned){
                var profile=Profile;
                if(profile.Config!="" && !File.Exists(profile.Config))throw new InvalidDataException("The server profile is missing. Use Models → Configure to select an existing server JSON.");
                if(!File.Exists(profile.Program) || !await Task.Run(()=>Signature(profile)==profile.Fingerprint,ct))
                    throw new InvalidDataException("Launcher missing or configuration changed. Review and approve it again with Models → Configure.");
                ct.ThrowIfCancellationRequested();
                var command=EngineCommand(Basalt.Engine,profile);
                command.RedirectStandardError=true;
                var proc=Process.Start(command)??throw new IOException();
                var stderr=proc.StandardError;
                startupFailure=Task.Run(()=>ReadStartupFailure(stderr));
                ownedEngine=proc;
                proc.Exited+=(_,_)=>Dispatcher.InvokeAsync(()=>{
                    if(ownedEngine==proc){
                        ownedEngine=null;
                        if(!stoppingEngine && !connecting)_=RecoverConnection(true);
                    }
                    if(!stoppingEngine)proc.Dispose();
                });
                proc.EnableRaisingEvents=true;
                RefreshEngineControls();
            }
            while(true){
                ct.ThrowIfCancellationRequested();
                if(!Owned){
                    string reason=startupFailure!=null && await Task.WhenAny(startupFailure,Task.Delay(500,ct))==startupFailure?await startupFailure:"";
                    throw new InvalidDataException(Basalt.Engine+" exited before it was ready. "+(reason!=""?reason:"Open the backend directly to check its startup log, then verify its runtime and JSON profile in Models → Configure."));
                }
                try{var state=await Basalt.Health(ct);if(!state.Loading)return;}
                catch(HttpRequestException){}
                await Task.Delay(800,ct);
            }
        }finally{engineStart=null;}
    }

    async Task StartSelected(){
        if(stoppingEngine || connecting || installing || jobs.Count!=0 || running!=null){
            desktop.Notice(this,jobs.Count!=0 || running!=null?"A task is running. Wait for it to finish before starting AI.":"Engine setup or connection is in progress. Please wait for it to finish.","Start AI");
            return;
        }
        if(!Owned && (Profile.Program=="" || !File.Exists(Profile.Program) || (Profile.Config!="" && !File.Exists(Profile.Config)) ||
            (Profile.InstallFolder!="" && ProgramFor(Basalt.Engine) is {} updated && !SameLocation(updated,Profile.Program)))){
            await DetectEngines(false);
            if(closing)return;
            if(runningEngines.TryGetValue(Basalt.Engine,out int port) && port==Profile.Port){
                await Connect();
                if(selected==null)desktop.Notice(this,connection,"Start AI");
                return;
            }
            var name=Basalt.Engine;
            if(ProgramFor(name)==null){
                Page("Models");
                if(!desktop.Confirm(this,$"No running {name} server or supported installation was found. Locate its installation folder now? If it isn’t installed, use Open GitHub under {name} releases in Models.","Locate "+name))return;
                SaveLocation(name,-1);
            }
            if(ProgramFor(name) is {} program)await ChooseEngineFile(false,program,discover:true);
            return;
        }
        await LaunchSelected();
    }
    async Task LaunchSelected(){
        await Connect(start:true);
        if(selected==null && !closing)desktop.Notice(this,connection,"Start AI");
    }

    async Task<bool> StopSelected(bool force){
        if(stoppingEngine || installing || !Owned){
            if(!Owned)desktop.Notice(this,"LocDex only stops engines it launched. Manage an existing server in its own app.","Stop AI");
            return false;
        }
        if(!force && (connecting || jobs.Count>0 || espSaving)){
            desktop.Notice(this,"Wait for active tasks or use Force stop in Models.","Stop AI");return false;
        }
        var proc=ownedEngine!;
        if(!desktop.Confirm(this,force?"Immediately terminate the engine LocDex started and its child processes? Active work and unsaved replies may be lost.":"Stop the local engine? Other applications using it will disconnect.",force?"Force stop AI":"Stop AI") || proc!=ownedEngine)return false;
        connectionRevision++;
        stoppingEngine=true;
        try{
            if(force){
                engineStart?.Cancel();
                foreach(var job in jobs.Values.ToArray())job.Stop();
            }else{
                using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15));
                if(proc.MainWindowHandle!=IntPtr.Zero){
                    if(!proc.CloseMainWindow())throw new IOException();
                    await proc.WaitForExitAsync(limit.Token);
                }else if(!await Basalt.IdleUnload(limit.Token)){
                    desktop.Notice(this,"The server is busy or could not unload safely. Try again when idle.","Stop AI");return false;
                }
            }
            if(proc==ownedEngine && !proc.HasExited){
                proc.Kill(entireProcessTree:true);
                await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            runningEngines.Remove(Basalt.Engine);
            proc.Dispose();ownedEngine=null;selected=null;models=[];queuedModel=null;connection=Basalt.Engine+" stopped";
            return true;
        }catch(Exception){desktop.Notice(this,"Could not confirm shutdown. Check server status before retrying.","Stop AI");return false;}
        finally{stoppingEngine=false;DisplayModel();}
    }
    async Task SelectEngine(string name){
        if(name==Basalt.Engine || connecting || stoppingEngine || jobs.Count!=0 || installing || espSaving)return;
        if(Owned && !await StopSelected(false))return;
        library.Engines.Selected=name;
        if(Profile.Program=="" && runningEngines.TryGetValue(name,out int port))Profile.Port=port;
        library.Engines.Configured=true;
        if(!Save()){library.Engines.Selected=Basalt.Engine;return;}
        ConfigureEngine();
        await Connect(start:Profile.Auto && Profile.Program!="");
    }
    async void EngineClick(object sender,RoutedEventArgs e){
        if(Owned)await StopSelected(false);
        else if(selected!=null)Page("Models");
        else await StartSelected();
    }
    void RefreshEngineControls(){
        if(EnginePower==null)return;
        EnginePower.Content=Owned?"Stop AI":connecting?"Connecting…":selected==null?"Start AI":Basalt.Engine;
        EnginePower.ToolTip=Owned?"Stop AI":selected==null?"Start AI":"Connected externally · AI settings";
        EnginePower.IsEnabled=!connecting && !stoppingEngine && !installing;
    }
    WrapPanel EngineControls(){
        var panel=new WrapPanel();
        void Add(string label,Func<Task> run){
            var b=new Button{Content=label,Margin=new(0,4,4,4),Padding=new(8,0,8,0)};
            if(label=="Force stop")b.Foreground=Paint("#FF8484");
            b.Click+=async (_,_)=>await run();
            panel.Children.Add(b);
        }
        Add("Start AI",StartSelected);Add("Stop AI",()=>StopSelected(false));Add("Force stop",()=>StopSelected(true));
        return panel;
    }

    void EngineOptions(){
        var p=Profile;
        if(!library.Engines.Configured && p.Program=="" && selected==null)
            Option("Set up local AI","1. Choose your backend below.\n2. Connect to its running server or configure a trusted launcher and profile.\n3. Check the connection, choose a model and review Permissions before using tools.","Permissions",()=>Page("Permissions"));
        Option("AI backend","Connect to a local server or let LocDex start it on this PC.",Basalt.Engine,
            picker:b=>Popup(b,[("Basalt",()=>_=SelectEngine("Basalt")),("Strata",()=>_=SelectEngine("Strata"))],"Local backend"));
        Option("AI controls",Owned?"Started by LocDex. Stop waits for an idle engine.":selected!=null?"External server · controlled by its owner.":connection,extra:EngineControls());
        Option(LocationsPage,"Manage both installations and up to four model folders per backend.","Manage",()=>Page(LocationsPage));
        Option("Connection check","Read server status, available model count and active model capabilities without switching models.","Check",()=>_=DiagnoseEngine());
        SetupOptions();
        var port=new TextBox{Text=p.Port.ToString(),Width=78,MaxLength=5,VerticalContentAlignment=VerticalAlignment.Center};
        Option("Local port","Loopback only. Match the port in your engine configuration.","Apply",async ()=>{
            if(Owned || connecting || jobs.Count!=0 || installing || espSaving || stoppingEngine)return;
            if(!int.TryParse(port.Text,out int number) || number is <1024 or >65535){desktop.Notice(this,"Enter 1024 to 65535.","Port");return;}
            p.Port=number;Save();ConfigureEngine();await Connect();
        },extra:port);
        if(p.Program!="" && p.Auto)ToggleOption("Restart after a crash","Retry this approved launcher once, with a five-minute cooldown. Interrupted prompts and tools are never replayed.",p.Restart,()=>p.Restart=!p.Restart);
        ToggleOption("Start AI with LocDex",p.Program==""?"Choose a trusted launcher first. Running local servers reconnect automatically.":p.Program,p.Auto,()=>p.Auto=p.Program!="" && !p.Auto);
    }
}
