#if FLOW_TEST
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace LocDex;
public partial class Shell
{
    static int CheckUpgrade(System.Windows.Application app){
        var temp=Directory.CreateTempSubdirectory("LocDex-upgrade-");
        var storage=Path.Combine(temp.FullName,"workspace.json");
        var env=new TestDesktop{yes=false};
        var w=new Shell(storage){desktop=env,Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        w.Loaded+=async (_,_)=>{
            int result=1;
            try{
                using var first=new TcpListener(IPAddress.Loopback,0);
                var listener=first;
                listener.Start();
                int port=((IPEndPoint)listener.LocalEndpoint).Port;
                string[] ids=["first","second","third","fourth","Muse Glimmer 1.5","Mistral 5 Nano Preview"];
                string Create(string version,int count,string host="127.0.0.1"){
                    var dir=Directory.CreateDirectory(Path.Combine(temp.FullName,"Basalt",version));
                    File.WriteAllText(Path.Combine(dir.FullName,"basalt.exe"),"fixture");
                    var config=Path.Combine(dir.FullName,"selected.json");
                    File.WriteAllText(config,JsonSerializer.Serialize(new{server=new{host,port},
                        models=ids.Take(count).Select(alias=>new{alias,model=alias+".pack"})}));
                    return config;
                }
                static void Check(bool ok,string description){
                    if(!ok)throw new Exception(description);
                    Console.WriteLine("PASS "+description);
                }
                var old=Create("1.8.0",4);
                var root=Path.GetDirectoryName(old)!;
                var p=w.library.Engines.Basalt=new EngineProfile{Port=port,Config=old,Program=Path.Combine(root,"basalt.exe"),
                    InstallFolder=root,ModelFolders=["custom"],Auto=false,Restart=true,EspModels=["first"]};
                p.Fingerprint=Signature(p);
                w.ConfigureEngine();
                w.useBasalt=true;
                Create("1.11.0",6,"0.0.0.0");
                Check(FindUpdate(p)==null,"reject non-loopback");
                Create("1.9.0",5);
                string next=Create("1.10.0",6);
                var newRoot=Path.GetDirectoryName(next)!;
                string FixtureFile(string folder,string name)=>Path.Combine(Directory.CreateDirectory(Path.Combine(newRoot,folder)).FullName,name);
                File.Move(Path.Combine(newRoot,"basalt.exe"),FixtureFile("bin","basalt.exe"));
                File.WriteAllText(FixtureFile("serve","server.py"),"fixture");
                Check(FindUpdate(p)?.Count==5,"skip incomplete Python runtime");
                string python=FixtureFile(@".venv\Scripts","python.exe");
                File.WriteAllText(python,"fixture");
                Check(FindUpdate(p)?.Config==next,"numeric order, same profile");
                var custom=p.Copy();
                custom.Config=Path.Combine(temp.FullName,"selected.json");
                File.Copy(old,custom.Config);
                custom.Fingerprint=Signature(custom);
                Check(FindUpdate(custom)==null,"external custom profile retained");
                async Task Serve(int count){
                    using var timeout=new CancellationTokenSource(5000);
                    for(int i=0;i<2;i++){
                        using var client=await listener.AcceptTcpClientAsync(timeout.Token);
                        using var stream=client.GetStream();
                        using var reader=new StreamReader(stream);
                        var request=await reader.ReadLineAsync(timeout.Token);
                        if(request!=(i==0?"GET /health HTTP/1.1":"GET /v1/models HTTP/1.1"))throw new Exception(request);
                        while(await reader.ReadLineAsync(timeout.Token) is {Length:>0}){}
                        var body=i==0?JsonSerializer.Serialize(new{service="basalt",status="ok",model=ids[count-1],loaded=true}):
                            JsonSerializer.Serialize(new{data=ids.Take(count).Select(id=>new{id})});
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"+body));
                    }
                }
                await Task.WhenAll(Serve(4),w.Connect());
                Check(w.CatalogStatus=="4 live · 6 for review" && w.models.Length==4,"live menu separate from pending catalog");
                await w.ReviewProfileUpdate();
                Check(w.Profile==p && Signature(p)==p.Fingerprint && env.lastConfirmation.Contains(next),"decline preserves approval");
                first.Stop();
                using var second=new TcpListener(IPAddress.Loopback,port);
                listener=second;
                second.Start();
                w.BuildMonitor();
                var response=Serve(6);
                w.Model(w.ModelButton,new());
                await response;
                using(var wait=new CancellationTokenSource(3000))
                    while(w.flyout==null)await Task.Delay(10,wait.Token);
                w.flyout.Child.UpdateLayout();
                var labels=Nodes<System.Windows.Controls.TextBlock>(w.flyout.Child).Select(t=>t.Text).ToArray();
                Check(ids.All(labels.Contains),"all six IDs rendered in model menu");
                w.Dismiss();
                Check(w.monitorModels?.Text==string.Join(Environment.NewLine,ids),"monitor lists all six live IDs");
                Check(w.monitorLabels["catalog"].Text=="6 live · 6 for review","monitor shows live and pending counts");
                Check(w.models.SequenceEqual(ids) && w.selected==ids.Last() && w.CatalogStatus.StartsWith("6 live"),"refresh after same-port restart");
                env.yes=true;
                await Task.WhenAll(Serve(6),w.ReviewProfileUpdate());
                Check(w.monitorLabels["catalog"].Text=="6 live","monitor clears review after approval");
                var saved=new Shell(storage).Profile;
                Check(saved.Config==next && saved.InstallFolder==newRoot && saved.ServerPython==python && saved.Fingerprint==Signature(saved) && FindUpdate(saved)==null &&
                    saved.Restart && !saved.Auto && saved.EspModels.Single()=="first" && saved.ModelFolders.Single()=="custom","approved upgrade survives workspace reload with preferences");
                Create("1.10.0",5);
                Check(FindUpdate(saved)?.Count==5 && saved.Fingerprint!=Signature(saved),"in-place change requires fresh approval");
                listener.Stop();
                w.library.Engines.Basalt=saved;
                w.ConfigureEngine();
                await w.Connect(start:true);
                Check(!w.Owned && w.connection.Contains("Review it in Models"),"offline auto-start cannot launch a changed profile");
                w.ShowBasaltRelease(new(new Version(99,0,0),new Uri("https://github.com/jesdga95/basalt"),new string('0',64),1));
                Check(w.basaltUpdateCard!=null && w.Root.Children.Contains(w.basaltUpdateCard) &&
                    w.basaltUpdateCard.VerticalAlignment==System.Windows.VerticalAlignment.Bottom &&
                    Nodes<System.Windows.Controls.Button>(w.basaltUpdateCard).Any(b=>Equals(b.Content,"Install Basalt update")),
                    "startup Basalt card renders at bottom with install action");
                result=0;
            }catch(Exception ex){Console.WriteLine(ex);}
            finally{app.Shutdown(result);}
        };
        try{return app.Run(w);}
        finally{temp.Delete(true);}
    }
}
#endif
