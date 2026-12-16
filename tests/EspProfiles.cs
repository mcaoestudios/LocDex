#if FLOW_TEST
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace LocDex;
public partial class Shell
{
    // This test-only child is started with the same command and profile as a managed backend.
    static int EspBackendFixture(string[] args)
    {
        var config=args[Array.IndexOf(args,"--config")+1];
        var profile=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(config));
        bool basalt=profile.TryGetProperty("models",out var models);
        var port=(basalt?profile.GetProperty("server"):profile).GetProperty("port").GetInt32();
        var model=basalt?models[0].GetProperty("alias").GetString():profile.GetProperty("model_name").GetString();
        bool active=basalt?models[0].TryGetProperty("cvec-mode",out _):profile.GetProperty("args").ToString().Contains("--cvec-mode");
        bool loaded=true;
        using var socket=new TcpListener(IPAddress.Loopback,port);
        socket.Start();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        while(!timeout.IsCancellationRequested){
            using var client=socket.AcceptTcpClientAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
            using var stream=client.GetStream();
            using var reader=new StreamReader(stream);
            var line=reader.ReadLine();
            if(line==null)continue;
            int size=0;
            while(reader.ReadLine() is {Length:>0} header)
                if(header.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))size=int.Parse(header[15..]);
            if(size>0)reader.ReadBlock(new char[size],0,size);
            var path=line.Split(' ')[1];
            if(path=="/v1/unload")loaded=false;
            if(path=="/v1/load")loaded=true;
            object reply=path switch{
                "/health"=>new{service=basalt?"basalt":"strata",model,loaded,status="ok",max_context=8192},
                "/metrics"=>new{engine=new{model,cvec=active?"project:8-33":"0"}},
                "/status"=>new{busy=File.Exists(config+".busy"),queued=File.Exists(config+".queued")?1:0},
                "/v1/models"=>new{data=new[]{new{id=model}}},
                _=>new{status="ok"}
            };
            var json=JsonSerializer.SerializeToUtf8Bytes(reply);
            stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {json.Length}\r\nConnection: close\r\n\r\n"));
            stream.Write(json);
        }
        return 0;
    }

    static int EspRestartCheck(System.Windows.Application app)
    {
        var dir=Directory.CreateTempSubdirectory("LocDex-ESP-");
        var env=new TestDesktop{yes=true};
        var w=new Shell(Path.Combine(dir.FullName,"workspace.json")){desktop=env,Opacity=0,ShowActivated=false,ShowInTaskbar=false};
        w.Loaded+=async (_,_)=>{
            int result=1;
            try{
                Environment.SetEnvironmentVariable("LOCDEX_ESP_FIXTURE","1");
                var file=EspProfile.VectorPath(dir.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.Copy(Environment.GetEnvironmentVariable("LOCDEX_TEST_VECTOR")!,file);
                foreach(string name in new[]{"Basalt","Strata"}){
                    const string model="Qwen4-35B-A3B-NVFP4";
                    using var free=new TcpListener(IPAddress.Loopback,0);
                    free.Start();int port=((IPEndPoint)free.LocalEndpoint).Port;free.Stop();
                    w.library.Engines.Selected=name;
                    var p=w.Profile;
                    p.Program=Path.Combine(AppContext.BaseDirectory,"LocDex.exe");p.Port=port;
                    p.Config=Path.Combine(dir.FullName,name+".json");
                    object input=name=="Basalt"?new{models=new[]{new{alias=model,model=model+".basalt"}},server=new{port}}:
                        new{model_name=model,exe="strata",args=new[]{"--model",model+".gguf"},port};
                    var bytes=JsonSerializer.SerializeToUtf8Bytes(input);
                    File.WriteAllBytes(p.Config,bytes);
                    p.Fingerprint=Signature(p);
                    w.ConfigureEngine();
                    var controls=w.EngineControls(monitor:true);
                    var buttons=controls.Children.OfType<System.Windows.Controls.Button>().ToArray();
                    bool Visible(int i)=>buttons[i].Visibility==System.Windows.Visibility.Visible && buttons[i].IsEnabled;
                    w.monitorEsp=w.EspButton();
                    if(!Visible(0) || buttons[1].IsEnabled || buttons[2].IsEnabled)
                        throw new Exception("Stop controls must be disabled without a managed process");
                    using(var fixture=System.Diagnostics.Process.Start(EngineCommand(name,p))!){
                        using var reader=new MonitorReader();
                        try{
                            w.useBasalt=true;
                            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(32));
                            while(await EngineSetup.Probe(port)!=name)await Task.Delay(100,limit.Token);
                            async Task Observe(){
                                int revision=w.connectionRevision;
                                bool? available=null;
                                await Basalt.Esp(limit.Token,availability:value=>available=value);
                                var sample=await Task.Run(()=>reader.Read(limit.Token));
                                // A process exit can reset an in-flight request. Only a refused connection means offline.
                                if(available==null && fixture.HasExited){
                                    w.ObserveEngine(null,revision);
                                    if(!w.EngineRunning)throw new Exception("Inconclusive poll offered Start AI");
                                    await Basalt.Esp(limit.Token,availability:value=>available=value);
                                }
                                if(available==null || sample.EngineOnline!=available)
                                    throw new Exception($"Health mismatch · Models {available} · monitor {sample.EngineOnline}");
                                w.ObserveEngine(available,revision);
                                while(w.connecting)await Task.Delay(50,limit.Token);
                            }
                            await Observe();
                            if(w.Owned || w.selected!=model || buttons.Take(3).Any(b=>b.Visibility!=System.Windows.Visibility.Collapsed) ||
                               !Visible(3) || !Visible(4) || !Equals(buttons[3].Content,"Stop AI") ||
                               buttons[3].Foreground.ToString()!="#FFFF8484" || w.ExternalStop.Visibility!=System.Windows.Visibility.Visible ||
                               !Equals(w.EnginePower.Content,name+" running"))throw new Exception("External controls incorrect");
                            using(var verified=ExternalServer.Open(name,port))
                                if(verified.Id!=fixture.Id)throw new Exception("External identity mismatch");
                            env.yes=false;
                            if(await w.StopExternal() || !env.lastConfirmation.Contains("PID "+fixture.Id) ||
                               !env.lastConfirmation.Contains("disconnect") || fixture.HasExited || !(await Basalt.Health(limit.Token)).Loaded)
                                throw new Exception("Cancel did not preserve external model: "+env.lastNoticeMessage);
                            env.yes=true;
                            foreach(var marker in new[]{".busy",".queued"}){
                                File.WriteAllText(p.Config+marker,"1");
                                env.lastConfirmation="";
                                if(await w.StopExternal() || fixture.HasExited || env.lastConfirmation!="" ||
                                   !env.lastNoticeMessage.Contains("busy") || !(await Basalt.Health(limit.Token)).Loaded)
                                    throw new Exception("Expected protected external job");
                                File.Delete(p.Config+marker);
                            }
                            Console.WriteLine("PASS "+name+" external red Stop AI, confirmation cancellation, busy and queued protection");
                            if(!await Basalt.IdleUnload(limit.Token))throw new Exception("Fixture did not unload");
                            await w.Connect();
                            await Observe();
                            if(w.selected!=null || buttons[0].IsEnabled || !Visible(3) || !w.EngineRunning)
                                throw new Exception("Unloaded model mistaken for stopped server");
                            w.ObserveEngine(false,w.connectionRevision-1);
                            if(!w.EngineRunning)throw new Exception("Stale poll replaced live connection");
                            await Basalt.Load(model,limit.Token);
                            await w.Connect();
                            var action=name=="Basalt"?buttons[3]:w.ExternalStop;
                            action.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                            while(w.stoppingEngine)await Task.Delay(50,limit.Token);
                            if(!fixture.HasExited || !Visible(0) || w.EngineRunning || ExternalServer.Listener(port)!=0 ||
                               w.ExternalStop.Visibility!=System.Windows.Visibility.Collapsed)
                                throw new Exception("External stop did not release port: "+env.lastNoticeMessage);
                            await Observe();
                            if(!Visible(0) || !Equals(w.EnginePower.Content,"Start AI") || Visible(3))
                                throw new Exception("Start AI did not return after external shutdown");
                            Console.WriteLine("PASS "+name+" hides Start AI while external or unloaded, restores it on shutdown");
                        }finally{w.useBasalt=false;if(!fixture.HasExited)fixture.Kill();}
                    }
                    await w.StartSelected();
                    w.SetEsp(await Basalt.Esp(default));
                    if(!w.ProfileSwitch(w.espState) || w.espState?.Vector!="0")throw new Exception(name+" startup "+w.connection);
                    if(w.monitorEsp.ToolTip is not System.Windows.Controls.TextBlock tip || !tip.Text.Contains("Stop AI, then Start AI") ||
                       !tip.Text.Contains("Force stop") || !tip.Text.Contains("unsaved replies") ||
                       buttons[0].Visibility!=System.Windows.Visibility.Collapsed || !Visible(1) || !Visible(2) ||
                       !Equals(w.EnginePower.Content,"Stop AI"))throw new Exception("Managed ESP restart instructions missing");
                    Console.WriteLine("PASS "+name+" ESP manual restart tooltip and force stop warning");
                    env.yes=false;
                    await w.ToggleEsp();
                    if(!env.lastConfirmation.Contains("restart "+name) || !env.lastConfirmation.Contains("same Chat or Code") ||
                       !env.lastConfirmation.Contains("safety refusals"))throw new Exception("Missing restart guidance");
                    Console.WriteLine("PASS "+name+" ESP explains backend restart and thread continuity before consent");
                    if(p.EspModels.Length!=0 || !w.Owned)throw new Exception("Decline changed the backend");
                    env.yes=true;
                    foreach(bool enabled in new[]{true,false}){
                        await w.ToggleEsp();
                        if(!w.Owned || w.espState?.Vector!=(enabled?"project:8-33":"0") || p.EspModels.Contains(model)!=enabled ||
                           !File.ReadAllBytes(p.Config).SequenceEqual(bytes) || Directory.EnumerateFiles(dir.FullName,".locdex-esp-*").Any())
                            throw new Exception(name+" ESP failed "+w.connection+" "+env.lastNoticeMessage);
                        Console.WriteLine($"PASS {name} restart · ESP {enabled}, model restored and original profile preserved");
                    }
                    foreach(bool force in new[]{false,true}){
                        if(!await w.StopSelected(force) || !Visible(0) || buttons[1].IsEnabled || buttons[2].IsEnabled)
                            throw new Exception("Stop did not disable both controls");
                        await w.StartSelected();
                        w.SetEsp(await Basalt.Esp(default));
                        if(buttons[0].IsEnabled || !Visible(1) || !Visible(2) || !w.monitorEsp.IsEnabled || w.selected!=model)
                            throw new Exception("Manual restart failed to restore ESP");
                        Console.WriteLine("PASS "+name+(force?" Force stop":" Stop AI")+" then Start AI restores ESP");
                    }
                    if(!await w.StopSelected(false))throw new Exception("Could not stop fixture");
                }
                result=0;
            }catch(Exception ex){Console.WriteLine(ex);}
            finally{if(w.Owned)w.ownedEngine!.Kill(true);app.Shutdown(result);}
        };
        try{return app.Run(w);}finally{dir.Delete(true);}
    }
    static void CheckEspProfiles(string home,Action<bool,string> assert)
    {
        assert(ExternalServer.ServerCommand("Basalt","python.exe",["python","-B",@"C:\Engine\serve\server.py","--config","config.json","--engine-bin","basalt.exe"]) &&
            ExternalServer.ServerCommand("Strata","python.exe",["python","-m","serve.server","--engine","strata","--config","config.json"]) &&
            !ExternalServer.ServerCommand("Basalt","python.exe",["python","other.py","--config","config.json"]) &&
            !ExternalServer.ServerCommand("Basalt","python.exe",["python","-m","serve.server","--engine","strata"]) &&
            !ExternalServer.ServerCommand("Strata","other.exe",["other","serve"]),"External shutdown recognises backend commands and rejects unrelated processes");
        const string q8="Qwen4-35B-A3B-Q8_0",fp="Qwen4-35B-A3B-NVFP4";
        var config=Path.Combine(home,"Model set ü.json");
        var vector=EspProfile.VectorPath(home);
        var source=JsonSerializer.SerializeToUtf8Bytes(new {models=new[]{
            new {alias=q8,model="weights/"+q8+".basalt"},new {alias=fp,model="weights/"+fp+".basalt"},
            new {alias="Small",model="Other.basalt"}},server=new{host="127.0.0.1",port=33445}});
        File.WriteAllBytes(config,source);
        var p=new EngineProfile{Config=config,Program=Path.Combine(home,"basalt.exe")};
        assert(p.EspModels.Length==0 && !EspProfile.Verified(new byte[214304]),"ESP defaults off and rejects invalid vector data");
        var derived=EspProfile.Build("Basalt",source,[fp],vector);
        var generated=JsonSerializer.Deserialize<JsonElement>(derived);
        var models=generated.GetProperty("models");
        assert(!models[0].TryGetProperty("cvec-mode",out _) && models[1].GetProperty("cvec-mode").GetString()=="project" &&
            !models[2].TryGetProperty("cvec-mode",out _) && generated.GetProperty("server").GetProperty("port").GetInt32()==33445,
            "ESP targets one Basalt model and preserves the user's port");
        var both=JsonSerializer.Deserialize<JsonElement>(EspProfile.Build("Basalt",source,[fp,q8],vector)).GetProperty("models");
        assert(both[0].GetProperty("control-vector-layer-range")[0].GetInt32()==8 &&
            both[1].GetProperty("control-vector-layer-range")[1].GetInt32()==33,"Each Qwen4 variant can enable ESP independently");
        var strata=JsonSerializer.SerializeToUtf8Bytes(new{exe="strata",args=new[]{"--model","other disk/"+q8+".gguf"},model_name=q8});
        var args=JsonSerializer.Deserialize<JsonElement>(EspProfile.Build("Strata",strata,[q8],vector)).GetProperty("args");
        assert(args[1].GetString()=="other disk/"+q8+".gguf" && args[3].GetString()==vector+":1.0" && args[8].GetString()=="project",
            "Strata keeps its own model and receives the verified projection path");
        bool Reject(byte[] json,string name){
            try{EspProfile.Build("Basalt",json,[name],vector);return false;}
            catch(InvalidDataException){return true;}
        }
        assert(Reject(derived,fp) && Reject(source,"Small") && Reject(source,"Qwen4-35B-A3B-Missing"),
            "ESP protects existing vectors and unconfigured or incompatible models");
        var artifact=Environment.GetEnvironmentVariable("LOCDEX_TEST_VECTOR");
        if(!string.IsNullOrEmpty(artifact)){
            Directory.CreateDirectory(Path.GetDirectoryName(vector)!);
            File.Copy(artifact,vector);
            string path;
            using(var temp=new EspProfile(p,derived,vector)){
                path=temp.Launch.Config;
                using var input=File.OpenRead(path);
                using var parsed=JsonDocument.Parse(input);
                assert(parsed.RootElement.GetProperty("models")[1].GetProperty("control-vector-scaled").GetString()==vector+":1.0" &&
                    EngineSetup.Profiles("Basalt",p.Program,home).All(f=>f!=path),"ESP temporary profile works and stays out of profile discovery");
            }
            assert(!File.Exists(path) && File.ReadAllBytes(config).SequenceEqual(source),"ESP preserves the original and removes temporary launch files");
        }
    }
}
#endif
