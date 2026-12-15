#if FLOW_TEST
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
namespace LocDex;
public partial class Shell
{
    static int CheckEngines(System.Windows.Application app){
        var temp=Directory.CreateTempSubdirectory("LocDex-buttons-");
        var env=new TestDesktop{yes=true};
        var w=new Shell(Path.Combine(temp.FullName,"workspace.json")){desktop=env,ShowInTaskbar=false,Opacity=0,ShowActivated=false,useBasalt=true};
        w.Loaded+=async (_,_)=>{
            try{app.Shutdown(await w.EngineTestRun());}
            catch(Exception ex){Console.WriteLine(ex);app.Shutdown(1);}
            finally{if(w.Owned)w.ownedEngine!.Kill(true);}
        };
        try{return app.Run(w);}
        finally{temp.Delete(true);}
    }
    async Task<int> EngineTestRun(){
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var ct=timeout.Token;
        var home=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(storage)!,"Engines")).FullName;
        Console.WriteLine(home);
        foreach(string name in new[]{"Strata","Basalt"}){
            var root=Environment.GetEnvironmentVariable("LOCDEX_TEST_"+name.ToUpperInvariant()+"_ROOT")??throw new IOException("Set a test engine root.");
            var resolved=EngineSetup.Resolve(name,root)??throw new IOException("Installation not found");
            string python=name=="Basalt"?Path.Combine(root,@".venv\Scripts\python.exe"):resolved;
            Console.WriteLine("PASS detected installed "+name);
            var fixture=Path.Combine(home,name+".exe");
            File.WriteAllText(fixture,"version one");
            var trusted=new EngineProfile{Program=fixture};
            string signature=Signature(trusted);
            File.WriteAllText(fixture,"version two");
            if(Signature(trusted)!=signature)throw new IOException("Same-path update failed");
            trusted.Program=fixture+".other";
            if(Signature(trusted)==signature)throw new IOException("Untrusted path accepted");
            Console.WriteLine("PASS same-path engine upgrade and path change detection");
            using var socket=new TcpListener(IPAddress.Loopback,0);
            socket.Start();
            int port=((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            var profile=new EngineProfile{Program=python,Config="engine.mock",Port=port};
            library.Engines.Selected=name;
            profile.Config=Path.Combine(home,"engine.mock");
            File.WriteAllText(profile.Config,"fixture");
            profile.Fingerprint=Signature(profile);
            profile.Auto=true;
            if(name=="Strata")library.Engines.Strata=profile;else library.Engines.Basalt=profile;
            ConfigureEngine();
            await InitialEngine();
            if(!Owned || selected==null || !await StopSelected(false) || Owned)throw new IOException(name+" ordinary stop failed "+connection);
            Console.WriteLine("PASS "+name+" auto-start and normal stop");
            await StartSelected();
            profile.Restart=true;
            nextRestart=DateTime.MinValue;
            var originalProcess=ownedEngine??throw new IOException("No fixture server");
            originalProcess.Kill(true);
            for(int turn=0;turn<100 && (ownedEngine==originalProcess || !Owned || connecting || selected==null);turn++)await Task.Delay(200,ct);
            if(ownedEngine==originalProcess || !Owned || selected==null || connecting || nextRestart<=DateTime.UtcNow)
                throw new IOException(name+" crash recovery failed "+connection);
            Console.WriteLine("PASS "+name+" owned fixture crash recovery with cooldown");
            if(!Owned || !await StopSelected(true) || Owned)throw new IOException(name+" force stop failed");
            Console.WriteLine("PASS "+name+" manual start and force stop");
            var cmd=EngineCommand(name,profile);
            cmd.RedirectStandardError=true;
            cmd.RedirectStandardOutput=true;
            using var process=Process.Start(cmd)!;
            var errors=process.StandardError.ReadToEndAsync();
            _=process.StandardOutput.ReadToEndAsync();
            try{
                Basalt.Configure(name,port);
                for(int i=0;i<60;i++){
                    if(process.HasExited)throw new IOException((await errors).Trim()[..Math.Min(650,(await errors).Trim().Length)]);
                    try{await Basalt.Health(ct);break;}catch(System.Net.Http.HttpRequestException){await Task.Delay(250,ct);}
                }
                var health=await Basalt.Health(ct);
                var models=await Basalt.Models(ct);
                if(!health.Loaded || !models.Contains(health.Name))throw new InvalidDataException("Missing model");
                await StartSelected();
                if(Owned || await StopSelected(true) || process.HasExited)throw new IOException("External engine ownership");
                Console.WriteLine("PASS "+name+" model discovery and external server protection");
                var result=new System.Text.StringBuilder();
                await Basalt.Chat(health.Name,[new Turn("Say hello",[])],home,false,s=>result.Append(s),ct);
                if(result.Length==0)throw new InvalidDataException("Empty answer");
                Console.WriteLine("PASS "+name+" streamed reply");
                if(!await Basalt.IdleUnload(ct))throw new IOException("Idle shutdown failed");
                Console.WriteLine("PASS "+name+" idle shutdown readiness");
            }finally{
                if(!process.HasExited)process.Kill(true);
                await process.WaitForExitAsync();
            }
        }
        return 0;
    }
}
#endif
