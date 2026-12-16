#if FLOW_TEST
using System.IO;
using System.Text.Json;

namespace LocDex;
internal sealed partial class MonitorReader
{
    internal static void CheckDevices(){
        using var reader=new MonitorReader();
        foreach(string[] cards in new[]{Array.Empty<string>(),new[]{"Intel graphics"},new[]{"AMD graphics","Intel graphics"}}){
            reader.pc=new("Test processor",cards,null);
            var sample=new MonitorSample();
            reader.Hardware(sample,default,null);
            var expected=cards.Length==0?"GPU unavailable":string.Join(" / ",cards);
            if(!sample.Values["cpuName"].StartsWith("Test processor") || sample.Values["gpuName"]!=expected ||
                sample.Values["gpuTemp"]!="—" || sample.Values["cpuTemp"]!="—")throw new InvalidDataException("Unexpected hardware fallback");
        }
        using var backend=JsonDocument.Parse("""{"gpus":[{"name":"Backend device","util":35,"temp":46}]}""");
        var live=new MonitorSample();
        reader.Hardware(live,backend.RootElement,null);
        if(live.Values["gpuName"]!="Backend device" || live.Values["gpu"]!="35%")throw new InvalidDataException("Backend hardware");
        Console.WriteLine("PASS no GPU, integrated graphics, multiple adapters, absent sensors and backend metrics");
    }
}

public partial class Shell
{
    static int CheckPortability(){
        var dir=Directory.CreateTempSubdirectory("LocDex-new-pc-");
        try{
            MonitorReader.CheckDevices();
            if(RuntimeChecks.Speech(_=>false)!=(false,false) || RuntimeChecks.Speech(_=>true)!=(true,true) ||
                RuntimeChecks.Speech(f=>f!="vcomp140.dll")!=(false,true) ||
                RuntimeChecks.Speech(f=>f!="msvcp140_1.dll")!=(true,false))throw new InvalidDataException("Runtime detection");
            if(new RuntimeChecks(true,true,true).Missing(true)!="" || new RuntimeChecks(false,true,true).Missing(false)!="" ||
                !new RuntimeChecks(false,false,false).Missing(true).Contains("WebView2") ||
                !new RuntimeChecks(false,false,true).Missing(true).Contains("Visual C++"))throw new InvalidDataException("Missing runtime advice");
            Console.WriteLine("PASS runtime checks, independent speech dependencies and missing browser");
            var user=Directory.CreateDirectory(Path.Combine(dir.FullName,"New user ü")).FullName;
            var data=Path.Combine(user,"workspace.json");
            var memory=Directory.CreateDirectory(Path.Combine(user,"Custom memory")).FullName;
            var window=new Shell(data,memory){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
            window.Show();
            window.ConfigureEngine();
            foreach(var name in new[]{"Basalt","Strata"}){
                var p=window.EngineFor(name);
                if(p.Auto || p.Program!="" || p.InstallFolder!="" || p.Config!="" || p.ModelFolders.Count!=0 ||
                    window.ProgramFor(name)!=null || EngineSetup.Resolve(name,user)!=null)throw new InvalidDataException("Unexpected preset");
            }
            if(window.memoryRoot!=memory || window.selected!=null || window.Owned || window.library.Engines.Configured ||
                window.models.Length!=0 || window.runningEngines.Count!=0)throw new InvalidDataException("Initial state");
            foreach(string page in new[]{"Models","Voice","System status","Git","Imports & migration"}){
                window.Page(page);
                if(window.PageTitle.Text!=page)throw new InvalidDataException(page);
            }
            if(!window.Save() || !File.Exists(data))throw new IOException("New workspace not saved");
            var desktop=new TestDesktop{yes=false};
            window.desktop=desktop;
            var folders=Path.Combine(user,"LocDex.backends.txt");
            var basalt=Path.Combine(user,"Portable Basalt");
            var strata=Path.Combine(user,"Portable Strata");
            var bin=Directory.CreateDirectory(Path.Combine(basalt,"0.7.2","bin"));
            var exe=Path.Combine(bin.FullName,"basalt.exe");
            File.WriteAllText(exe,"fixture");
            var strataRoot=Directory.CreateDirectory(Path.Combine(strata,"Strata-0.2.12")).FullName;
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(strataRoot,"serve")).FullName,"server.py"),"fixture");
            var python=Path.Combine(Directory.CreateDirectory(Path.Combine(strataRoot,"python")).FullName,"python.exe");
            File.WriteAllText(python,"fixture");
            File.WriteAllLines(folders,[basalt,strata]);
            window.ApplySetupFolders(user);
            if(File.Exists(folders) || window.ProgramFor("Basalt")!=exe || window.ProgramFor("Strata")!=python ||
               window.library.Engines.Basalt.Auto || window.library.Engines.Strata.Program!="" || window.Owned)
                throw new InvalidDataException("Installer folder handoff");
            var saved=JsonSerializer.Deserialize<Library>(File.ReadAllText(data))!;
            if(saved.Engines.Basalt.InstallFolder!=basalt || saved.Engines.Strata.InstallFolder!=strata)
                throw new InvalidDataException("Setup choices not saved");
            var replacement=Directory.CreateDirectory(Path.Combine(user,"New installation")).FullName;
            File.WriteAllText(Path.Combine(replacement,"basalt.exe"),"fixture");
            foreach(var invalid in new[]{Path.Combine(basalt,"..","New installation"),replacement+" --config test",replacement+":stream",exe}){
                File.WriteAllLines(folders,[invalid,""]);
                window.ApplySetupFolders(user);
                if(File.Exists(folders) || window.ProgramFor("Basalt")!=exe || window.Owned)
                    throw new InvalidDataException("Invalid installer path accepted");
            }
            using(var handle=File.OpenHandle(exe)){
                try{AppPaths.OpenedPath(handle,python);throw new InvalidDataException("Mismatched launcher accepted");}
                catch(IOException){}
            }
            Console.WriteLine("PASS mismatched file handle, traversal, arguments, streams and file instead of folder rejected");
            var approved=window.library.Engines.Basalt;
            approved.Program=exe;approved.Auto=true;approved.Fingerprint="approved";
            File.WriteAllLines(folders,[replacement,""]);
            window.ApplySetupFolders(user);
            if(window.ProgramFor("Basalt")!=exe || !approved.Auto || !desktop.lastConfirmation.Contains(replacement))
                throw new InvalidDataException("Declined launcher replacement");
            desktop.yes=true;
            File.WriteAllLines(folders,[replacement,user]);
            window.ApplySetupFolders(user);
            var updated=window.library.Engines.Basalt;
            if(updated.InstallFolder!=replacement || updated.Program!="" || updated.Auto || updated.Fingerprint!="" ||
                window.ProgramFor("Strata")!=python || window.Owned)throw new InvalidDataException("Stale launcher trust or invalid path");
            Console.WriteLine("PASS custom installer folders, one-time handoff, invalid path, existing approval and replacement");
            window.Close();
            Console.WriteLine("PASS empty workspace, custom memory, no saved engines or models and setup pages");
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
        finally{dir.Delete(true);}
    }
}
#endif
