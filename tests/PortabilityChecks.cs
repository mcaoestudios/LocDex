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
            window.Close();
            Console.WriteLine("PASS empty workspace, custom memory, no saved engines or models and setup pages");
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
        finally{dir.Delete(true);}
    }
}
#endif
