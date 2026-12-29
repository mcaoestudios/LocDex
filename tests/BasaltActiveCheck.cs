#if FLOW_TEST
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
namespace LocDex;
public partial class Shell
{
    static int CheckActiveBasalt(System.Windows.Application app){
        var temp=Directory.CreateTempSubdirectory("LocDex-active-test-");
        var w=new Shell(Path.Combine(temp.FullName,"workspace.json")){
            desktop=new TestDesktop{yes=false},ShowInTaskbar=false,Opacity=0,ShowActivated=false};
        w.Loaded+=async (_,_)=>{
            int result=1;
            try{
                Environment.SetEnvironmentVariable("LOCDEX_ESP_FIXTURE","1");
                using var free=new TcpListener(IPAddress.Loopback,0);
                free.Start();int port=((IPEndPoint)free.LocalEndpoint).Port;free.Stop();
                string root=Path.Combine(temp.FullName,"Basalt","1.0.0");
                var bin=Directory.CreateDirectory(Path.Combine(root,"bin")).FullName;
                foreach(var file in Directory.EnumerateFiles(AppContext.BaseDirectory)){
                    if(Path.GetExtension(file) is ".dll" or ".json" || Path.GetFileName(file)=="LocDex.exe")
                        File.Copy(file,Path.Combine(bin,Path.GetFileName(file)=="LocDex.exe"?"basalt.exe":Path.GetFileName(file)));
                }
                var config=Path.Combine(root,"profile.json");
                File.WriteAllText(config,JsonSerializer.Serialize(new{
                    models=new[]{new{alias="model",model="model.pack"}},server=new{host="127.0.0.1",port}}));
                File.WriteAllText(Path.Combine(root,"model.pack"),"pack");
                var p=w.library.Engines.Basalt=new EngineProfile{
                    Program=Path.Combine(bin,"basalt.exe"),Config=config,Port=port,
                    InstallFolder=root,Auto=false,Restart=true,ModelFolders=["custom"]};
                p.Fingerprint=Signature(p);
                w.ConfigureEngine();
                w.useBasalt=true;
                using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
                await w.StartEngine(timeout.Token);
                int oldPid=w.ownedEngine!.Id;
                int restarts=0;
                w.testBasaltRestart=()=>restarts++;
                testBasaltStage=(release,saved,relative,ct)=>{
                    string target=Path.Combine(Path.GetDirectoryName(root)!,release.Version.ToString());
                    Directory.CreateDirectory(Path.Combine(target,"bin"));
                    foreach(var file in Directory.EnumerateFiles(bin))
                        File.Copy(file,Path.Combine(target,"bin",Path.GetFileName(file)));
                    File.Copy(config,Path.Combine(target,relative));
                    return Task.CompletedTask;
                };
                bool fail=false;
                testBasaltSetup=(folder,args)=>{
                    if(fail && args[0]=="config")throw new IOException("Injected validation failure");
                    return Task.CompletedTask;
                };
                BasaltRelease Offer(int major)=>new(new Version(major,0,0),new Uri("https://github.com/jesdga95/basalt"),"",0);
                void Require(bool ok,string label){
                    if(!ok)throw new Exception(label);
                    Console.WriteLine("PASS "+label);
                }
                await w.UpdateActiveBasalt(Offer(2),p,"profile.json");
                Require(w.Owned && w.ownedEngine!.Id!=oldPid && restarts==1 &&
                    w.Profile.Program==p.Program && w.Profile.Config==p.Config &&
                    w.Profile.InstalledVersion=="2.0.0","one action stops old process, updates same path, starts new process and requests app restart");
                Require(!w.Profile.Auto && w.Profile.Restart && w.Profile.ModelFolders.Single()=="custom" &&
                    File.ReadAllText(Path.Combine(root,"model.pack"))=="pack","active update preserves settings and model file");
                p=w.Profile;
                await w.UpdateActiveBasalt(Offer(3),p,"profile.json");
                var backup=Path.Combine(Path.GetDirectoryName(root)!,".locdex-rollback");
                Require(w.Profile.InstalledVersion=="3.0.0" && restarts==2 &&
                    Directory.EnumerateDirectories(Path.GetDirectoryName(root)!).Count()==2 &&
                    File.Exists(Path.Combine(backup,"bin","basalt.exe")),"second active update retains only current installation and one rollback");
                fail=true;p=w.Profile;
                try{
                    await w.UpdateActiveBasalt(Offer(4),p,"profile.json");
                    throw new Exception("Injected failure accepted");
                }catch(IOException ex) when(ex.Message.Contains("Injected")){
                    Require(w.Owned && w.Profile.InstalledVersion=="3.0.0" &&
                        w.Profile.Fingerprint==Signature(w.Profile) &&
                        !File.Exists(w.BasaltJournal) &&
                        !Directory.Exists(Path.Combine(Path.GetDirectoryName(root)!,"4.0.0")),
                        "failed update restores and restarts previous engine with valid approval");
                }
                result=0;
            }catch(Exception ex){Console.WriteLine(ex);}
            finally{
                testBasaltStage=null;testBasaltSetup=null;
                if(w.Owned){w.stoppingEngine=true;w.ownedEngine!.Kill(true);await w.ownedEngine.WaitForExitAsync();}
                app.Shutdown(result);
            }
        };
        try{return app.Run(w);}
        finally{temp.Delete(true);}
    }
}
#endif
