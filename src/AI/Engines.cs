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
    public string InstalledVersion {get;set;}="";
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
    public string[] EspModels {get;set;}=[];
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
    internal static async Task<bool> ServerIdle(CancellationToken ct){
        var state=await Get("status",ct);
        return !state.GetProperty("busy").GetBoolean() && state.GetProperty("queued").GetInt32()==0;
    }

    internal static async Task<bool> IdleUnload(CancellationToken ct){
        var h=await Health(ct);
        if(h.Loading)return false;
        if(!h.Loaded)return true;
        if(!await ServerIdle(ct))return false;
        using var response=await http.PostAsJsonAsync("v1/unload",new{model=h.Name},ct);
        if(!response.IsSuccessStatusCode)return false;
        var reply=await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if(reply.TryGetProperty("status",out var result) && result.GetString()=="unsupported"){
            return await ServerIdle(ct);
        }
        return !(await Health(ct)).Loaded;
    }
}

public partial class Shell
{
    EngineProfile Profile=>EngineFor(library.Engines.Selected);
    Process? ownedEngine;
    bool Owned=>ownedEngine is {HasExited:false};
    bool EngineRunning=>Owned || selected!=null || runningEngines.TryGetValue(Basalt.Engine,out var port) && port==Profile.Port;
    bool EngineBusy=>connecting || stoppingEngine || installing || espSaving || updatingBasalt;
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
        bool recoverStart;
        try{recoverStart=await RecoverBasaltUpdate();}
        catch(Exception ex){desktop.Notice(this,"Basalt update recovery needs attention. "+ex.Message,"Basalt recovery");return;}
        await DetectEngines(true);
        if(closing)return;
        await Connect(start:(recoverStart || Profile.Auto) && Profile.Program!="");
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
        EspProfile? projected=null;
        ct=linked.Token;
        try{
            using var probe=new TcpClient();
            try{
                await probe.ConnectAsync(System.Net.IPAddress.Loopback,Profile.Port,ct);
                // Release the probe before HTTP so a single-client server can accept the health request.
                probe.Close();
                // Startup never adopts, stops or replaces an existing listener.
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
                if(CurrentUpdate!=null)throw new InvalidDataException("Basalt profile update available. Review it in Models before starting AI.");
                if(profile.Config!="" && !File.Exists(profile.Config))throw new InvalidDataException("The server profile is missing. Use Models → Configure to select an existing server JSON.");
                if(!File.Exists(profile.Program) || !await Task.Run(()=>Signature(profile)==profile.Fingerprint,ct))
                    throw new InvalidDataException("Launcher missing or configuration changed. Review and approve it again with Models → Configure.");
                ct.ThrowIfCancellationRequested();
                if(profile.EspModels.Length!=0)
                    projected=await PrepareEspProfile(profile,profile.EspModels,ct);
                var command=EngineCommand(Basalt.Engine,projected?.Launch??profile);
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
        }finally{engineStart=null;projected?.Dispose();}
    }

    async Task StartSelected(){
        if(stoppingEngine || connecting || installing || espSaving || jobs.Count!=0 || running!=null){
            desktop.Notice(this,jobs.Count!=0 || running!=null?"A task is running. Wait for it to finish before starting AI.":"Engine setup or connection is in progress. Please wait for it to finish.","Start AI");
            return;
        }
        if(!Owned && Basalt.Engine=="Basalt"){
            await DiscoverUpdate();
            if(closing || EngineBusy || jobs.Count!=0)return;
            if(CurrentUpdate is {} update){await ChooseEngineFile(false,update.Program,update:update,startNow:true);return;}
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

    async Task<bool> StopExternal()=>await StopExternal(false);
    async Task<bool> StopExternal(bool forUpdate){
        if((EngineBusy && !forUpdate) || Owned || !EngineRunning || closing)return false;
        string engine=Basalt.Engine;
        int port=Profile.Port;
        const string busy="The server is busy or loading a model. Wait for active and queued work to finish, then try Stop AI again.";
        const string changed="The server changed. Refresh the connection and try again.";
        bool LocalWork()=>jobs.Count!=0 || running!=null || copying || windowSends.Count!=0;
        bool Reject(string message){
            if(!closing)desktop.Notice(this,message,"Stop AI");
            return false;
        }
        if(LocalWork())return Reject(busy);
        stoppingEngine=true;
        int revision=++connectionRevision;
        RefreshEngineControls();
        UpdateSend();
        bool stopping=false;
        try{
            using var server=await Task.Run(()=>forUpdate?ExternalServer.OpenForUpdate(Profile):ExternalServer.Open(engine,port));
            bool CurrentServer()=>!closing && !Owned && revision==connectionRevision && engine==Basalt.Engine &&
                port==Profile.Port && !server.HasExited;
            async Task<bool> StillListening()=>await Task.Run(()=>ExternalServer.Listener(port))==server.Id && CurrentServer();
            using var check=new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var model=await Basalt.Health(check.Token);
            if(model.Loading || !await Basalt.ServerIdle(check.Token) || LocalWork())return Reject(busy);
            if(!CurrentServer())return Reject(changed);
            if(!forUpdate && !desktop.Confirm(this,$"Stop the external {engine} server on 127.0.0.1:{port}?\n\n{server.ProcessName}.exe · PID {server.Id}\n\nLocDex will unload the model and end this server process. Other apps using it will disconnect and its live cache will be cleared.\n\nChoose Start AI afterwards to run {engine} through LocDex.","Stop external "+engine+"?"))return false;
            if(!await StillListening())return Reject(changed);
            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var now=await Basalt.Health(limit.Token);
            if(now.Loaded!=model.Loaded || now.Name!=model.Name)return Reject(changed);
            if(now.Loading || LocalWork() || !await Basalt.ServerIdle(limit.Token))return Reject(busy);
            if(!await Basalt.IdleUnload(limit.Token))return Reject("The server could not unload safely. Wait until idle or stop it in the app that started it.");
            if(!await StillListening())return Reject(changed);
            var unloaded=await Basalt.Health(limit.Token);
            if(unloaded.Loaded || unloaded.Loading || !await Basalt.ServerIdle(limit.Token) || LocalWork())return Reject(busy);
            if(!CurrentServer())return Reject(changed);
            // End only the pinned, verified listener. Its launcher and other processes are out of scope.
            stopping=true;
            server.Kill(entireProcessTree:forUpdate);
            await server.WaitForExitAsync(limit.Token);
            if(await Task.Run(()=>ExternalServer.Listener(port))!=0)
                return Reject("The port is still in use. Another app may have restarted the server. Turn off its automatic restart, then refresh.");
            runningEngines.Remove(engine);
            selected=null;models=[];queuedModel=null;serverLoading=false;
            connection=engine+" stopped";
            espRevision++;SetEsp(null);
            return true;
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            return Reject(stopping?$"Could not confirm that {engine} stopped. Refresh the connection before trying again.":
                $"LocDex could not verify the local {engine} server and its idle state. Stop it in the app that started it, then click Refresh.");
        }finally{
            stoppingEngine=false;
            DisplayModel();
        }
    }

    async Task<bool> StopSelected(bool force,bool espRestart=false){
        if(espSaving && !espRestart)return false;
        if(stoppingEngine || installing || !Owned){
            if(!Owned)desktop.Notice(this,EngineRunning?ExternalRestartHint:"No LocDex-managed server is running. Choose Start AI to start one.","Stop AI");
            return false;
        }
        if(!force && (connecting || jobs.Count>0 || espSaving && !espRestart)){
            desktop.Notice(this,"Wait for active tasks or use Force stop in Models.","Stop AI");return false;
        }
        var proc=ownedEngine!;
        if(!espRestart && !desktop.Confirm(this,force?"Immediately terminate the engine LocDex started and its child processes? Active work and unsaved replies may be lost.":"Stop the local engine? Other applications using it will disconnect.",force?"Force stop AI":"Stop AI") || proc!=ownedEngine)return false;
        connectionRevision++;
        stoppingEngine=true;
        RefreshEngineControls();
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
        else if(EngineRunning)Page("Models");
        else await StartSelected();
    }
    // Reuse the visible monitor / Models health checks. No model loaded still means a live server.
    void ObserveEngine(bool? online,int revision){
        if(!useBasalt || closing || revision!=connectionRevision || EngineBusy || Owned ||
            running!=null || jobs.Count!=0 || online==null || online==EngineRunning)return;
        if(online.Value){
            _=Connect();
            return;
        }
        runningEngines.Remove(Basalt.Engine);
        selected=null;models=[];queuedModel=null;
        connection=Basalt.Engine+" offline";
        DisplayModel();
    }
    const string ManualRestartHint="Click Stop AI, then Start AI. If the server is stuck, use Force stop, then Start AI. Force stop can lose unsaved replies.";
    static string ExternalRestartHint=>$"Click Stop AI to stop the external {Basalt.Engine} server, then click Start AI in LocDex.";
    static string ExternalStopHint=>$"Stop the external {Basalt.Engine} server after confirmation. Other apps using it will disconnect.";
    async void StopExternalClick(object sender,RoutedEventArgs e)=>await StopExternal();
    Action? refreshMonitorControls,refreshSettingsControls;

    static void EngineHint(Button button,string text){
        // Keep an open tooltip stable across monitor refreshes.
        if(button.ToolTip is not TextBlock tip)
            button.ToolTip=tip=new TextBlock{TextWrapping=TextWrapping.Wrap,MaxWidth=340};
        if(tip.Text!=text)tip.Text=text;
        System.Windows.Automation.AutomationProperties.SetHelpText(button,text);
    }

    void RefreshEngineControls(){
        refreshMonitorControls?.Invoke();
        refreshSettingsControls?.Invoke();
        if(EnginePower==null)return;
        EnginePower.Content=stoppingEngine?"Stopping…":connecting?"Connecting…":installing?"Checking…":
            Owned?"Stop AI":EngineRunning?Basalt.Engine+" running":"Start AI";
        EnginePower.ToolTip=EngineBusy?EnginePower.Content:Owned?"Stop AI":EngineRunning?"Running externally · AI settings":"Start AI";
        EnginePower.IsEnabled=!EngineBusy;
        ExternalStop.Visibility=!Owned && EngineRunning?Visibility.Visible:Visibility.Collapsed;
        ExternalStop.IsEnabled=!EngineBusy;
        EngineHint(ExternalStop,ExternalStopHint);
    }
    WrapPanel EngineControls(bool monitor=false){
        var panel=new WrapPanel();
        Button Add(string label,Func<Task> run){
            var b=new Button{Content=label,Margin=new(0,4,4,4),Padding=new(8,0,8,0)};
            if(label=="Force stop")b.Foreground=Paint("#FF8484");
            ToolTipService.SetShowOnDisabled(b,true);
            b.Click+=async (_,_)=>await run();
            panel.Children.Add(b);
            return b;
        }
        var start=Add("Start AI",StartSelected);
        var stop=Add("Stop AI",()=>StopSelected(false));
        var force=Add("Force stop",()=>StopSelected(true));
        var external=new TextBlock{Text="Running externally",VerticalAlignment=VerticalAlignment.Center,
            Foreground=Paint("#AAAAAA"),Margin=new(0,4,6,4)};
        panel.Children.Add(external);
        var externalStop=Add("Stop AI",StopExternal);
        externalStop.Foreground=Paint("#FF8484");
        var refresh=Add("Refresh",()=>Connect());
        void Refresh(){
            bool owned=Owned;
            bool online=EngineRunning;
            start.Visibility=online || EngineBusy?Visibility.Collapsed:Visibility.Visible;
            start.IsEnabled=!online && !EngineBusy;
            stop.Visibility=force.Visibility=owned?Visibility.Visible:Visibility.Collapsed;
            stop.IsEnabled=owned && !EngineBusy;
            force.IsEnabled=owned && !stoppingEngine && !installing && !espSaving;
            external.Visibility=externalStop.Visibility=refresh.Visibility=!owned && online?Visibility.Visible:Visibility.Collapsed;
            externalStop.IsEnabled=refresh.IsEnabled=!owned && online && !EngineBusy;
            external.ToolTip=ExternalRestartHint;
            EngineHint(externalStop,ExternalStopHint);
            EngineHint(refresh,$"Refresh the connection to {Basalt.Engine} and its model list.");
            EngineHint(start,$"Start {Basalt.Engine} with LocDex.");
            EngineHint(stop,ManualRestartHint);
            EngineHint(force,"Force stop interrupts active work and can lose unsaved replies. Try Stop AI first. Once the server stops, click Start AI.");
        }
        if(monitor)refreshMonitorControls=Refresh;else refreshSettingsControls=Refresh;
        Refresh();
        return panel;
    }

    void EngineOptions(){
        var p=Profile;
        if(!library.Engines.Configured && p.Program=="" && !EngineRunning)
            Option("Set up local AI","Choose your backend, connect to its server or configure a launcher, then select a model.");
        SettingsHeading("Backend and model");
        Option("AI backend","Connect to a local server or let LocDex start it on this PC.",Basalt.Engine,
            picker:b=>Popup(b,[("Basalt",()=>_=SelectEngine("Basalt")),("Strata",()=>_=SelectEngine("Strata"))],"Local backend"));
        Option("AI controls",Owned?"Started by LocDex. Stop waits for an idle engine.":
            EngineRunning?ExternalStopHint:connection,extra:EngineControls());
        Option(Basalt.Engine+" · 127.0.0.1",connection,"Models…",picker:b=>Model(b,new()));
        settingsEsp=EspButton();
        settingsEsp.IsVisibleChanged+=(_,_)=>UpdateEspPolling();
        espDescription=new TextBlock{Text="Checking the loaded model…",TextWrapping=TextWrapping.Wrap,FontSize=13,
            Foreground=Paint("#A7A7A7"),Margin=new(0,4,0,0)};
        Option("ESP","",extra:espDescription,controlButton:settingsEsp);
        if(!Owned && Profile.EspModels.Length>0)
            Option("Saved ESP choices","Start the next LocDex-managed server without the Qwen4 projection. This leaves any external server alone.","Reset",()=>{
                if(connecting || installing || espSaving || Owned)return;
                var previous=Profile.EspModels;
                Profile.EspModels=[];
                if(!Save())Profile.EspModels=previous;
                Page("Models");
            });
        UpdateEspPolling();
        SettingsHeading("Connection");
        Option("Shared service",$"Connect to {Basalt.Engine} at {Basalt.Endpoint}. Switching models keeps chat settings and affects other clients.","Refresh",()=>_=Connect());
        Option("Connection check","Read server status, available model count and active model capabilities without switching models.","Check",()=>_=DiagnoseEngine());
        var port=new TextBox{Text=p.Port.ToString(),Width=78,MaxLength=5,VerticalContentAlignment=VerticalAlignment.Center};
        Option("Local port","Loopback only. Match the port in your engine configuration.","Apply",async ()=>{
            if(Owned || connecting || jobs.Count!=0 || installing || espSaving || stoppingEngine)return;
            if(!int.TryParse(port.Text,out int number) || number is <1024 or >65535){desktop.Notice(this,"Enter 1024 to 65535.","Port");return;}
            p.Port=number;Save();ConfigureEngine();await Connect();
        },extra:port);
        SettingsHeading("Installations and folders");
        Option(LocationsPage,"Manage both installations and up to four model folders per backend.","Manage",()=>Page(LocationsPage));
        SetupOptions();
        SettingsHeading("Startup and recovery");
        ToggleOption("Start AI with LocDex",p.Program==""?"Choose a trusted launcher first. Running local servers reconnect automatically.":p.Program,p.Auto,()=>p.Auto=p.Program!="" && !p.Auto);
        if(p.Program!="" && p.Auto)ToggleOption("Restart after a crash","Retry this approved launcher once, with a five-minute cooldown. Interrupted prompts and tools are never replayed.",p.Restart,()=>p.Restart=!p.Restart);
    }
}
