#if FLOW_TEST
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
namespace LocDex;
public partial class Shell
{
    static int CheckBackendVersions(System.Windows.Application app){
        var temp=Directory.CreateTempSubdirectory("LocDex-about-");
        var w=new Shell(Path.Combine(temp.FullName,"workspace.json")){
            desktop=new TestDesktop{yes=false},ShowInTaskbar=false,Opacity=0,ShowActivated=false};
        w.Loaded+=async (_,_)=>{
            int result=1;
            try{
                var root=Directory.CreateDirectory(Path.Combine(temp.FullName,"Basalt","1.0.0")).FullName;
                var bin=Directory.CreateDirectory(Path.Combine(root,"bin")).FullName;
                var exe=Path.Combine(bin,"basalt.exe");
                File.Copy(Path.Combine(AppContext.BaseDirectory,"LocDex.exe"),exe);
                var expected=System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion;
                if(EngineFileVersion("Basalt",exe)!=expected)throw new Exception("Executable version differs from About.");
                Console.WriteLine("PASS installed version comes from binary rather than version folder");
                var python=Path.Combine(Directory.CreateDirectory(Path.Combine(root,".venv","Scripts")).FullName,"python.exe");
                File.Copy(Path.Combine(AppContext.BaseDirectory,"LocDex.exe"),python);
                if(EngineFileVersion("Strata",python)!=null)throw new Exception("Python version labelled as Strata.");
                File.WriteAllText(Path.Combine(root,"pyproject.toml"),"[project]\nname='Strata'\nversion='9.2.1'".Replace("\n","\n"));
                if(EngineFileVersion("Strata",python)!="9.2.1")throw new Exception("Strata project version was not found.");
                Console.WriteLine("PASS Strata package metadata used without reporting Python version");
                using var socket=new TcpListener(IPAddress.Loopback,0);
                socket.Start();
                int port=((IPEndPoint)socket.LocalEndpoint).Port;
                w.library.Engines.Basalt=new EngineProfile{Program=exe,Port=port};
                w.library.Engines.Strata=new EngineProfile{Program=python,Port=port};
                // Build the actual About page, but leave its first in-flight refresh stale.
                w.Page("About LocDex");
                socket.Stop();
                using var listener=new TcpListener(IPAddress.Loopback,0);
                listener.Start();
                port=((IPEndPoint)listener.LocalEndpoint).Port;
                w.library.Engines.Basalt.Port=w.library.Engines.Strata.Port=port;
                var rows=w.PageBody.Children.OfType<TextBlock>().Where(t=>t.Text.Contains("Checking installed")).ToArray();
                if(rows.Length!=2)throw new Exception("About lacks both backend rows.");
                async Task Serve(){
                    using var limit=new CancellationTokenSource(5000);
                    foreach(var name in new[]{"basalt","strata"}){
                        using var client=await listener.AcceptTcpClientAsync(limit.Token);
                        using var stream=client.GetStream();
                        using var reader=new StreamReader(stream);
                        await reader.ReadLineAsync(limit.Token);
                        while(await reader.ReadLineAsync(limit.Token) is {Length:>0}){}
                        byte[] body=JsonSerializer.SerializeToUtf8Bytes(new{service=name,status="ok",version=name=="basalt"?"0.12.0":"8.3.0"});
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n".Replace("\r","\r").Replace("\n","\n")));
                        await stream.WriteAsync(body);
                    }
                }
                await Task.WhenAll(Serve(),w.RefreshAboutBackends(new(){["Basalt"]=rows[0],["Strata"]=rows[1]}));
                if(!rows[0].Text.Contains("In use · Connected · 0.12.0") ||
                   !rows[1].Text.Contains("Installed · 9.2.1") || !rows[1].Text.Contains("In use · Running · 8.3.0"))
                    throw new Exception(string.Join("\n",rows.Select(r=>r.Text)));
                Console.WriteLine("PASS About renders installed and live versions separately for Basalt and Strata");
                listener.Stop();
                await w.RefreshAboutBackends(new(){["Basalt"]=rows[0],["Strata"]=rows[1]});
                if(!rows.All(r=>r.Text.Contains("In use · Offline")))throw new Exception("Offline status kept stale version.");
                Console.WriteLine("PASS offline backend clears running version");
                if(Environment.GetEnvironmentVariable("LOCDEX_TEST_LIVE_BACKEND_VERSION")=="1"){
                    var actual=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LocDex","workspace.json")));
                    var selected=actual.GetProperty("Engines").GetProperty("Basalt");
                    string? native=RunningEngineVersion("Basalt",selected.GetProperty("Port").GetInt32());
                    if(native==null)throw new Exception("Could not identify running Basalt version.");
                    Console.WriteLine("PASS actual running Basalt native executable version "+native);
                }
                result=0;
            }catch(Exception ex){Console.WriteLine(ex);}
            finally{app.Shutdown(result);}
        };
        try{return app.Run(w);}
        finally{temp.Delete(true);}
    }
}
#endif
