using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace LocDex;
public partial class Shell
{
    readonly Dictionary<string,string?> detectedEngines=[];
    readonly Dictionary<string,int> runningEngines=[];
    string EngineStatus(string name){
        if(runningEngines.TryGetValue(name,out var port))return $"{name} running on {port}";
        var item=name=="Basalt"?library.Engines.Basalt:library.Engines.Strata;
        return name+(File.Exists(item.Program) || detectedEngines.GetValueOrDefault(name)!=null?" installed":" not detected");
    }
    async Task DetectEngines(bool first){
        if(installing || connecting || stoppingEngine)return;
        installing=true;
        try{
            var primary=EngineSetup.Probe(library.Engines.Basalt.Port);
            var secondary=EngineSetup.Probe(library.Engines.Strata.Port);
            foreach(var name in new[]{"Basalt","Strata"})detectedEngines[name]=await Task.Run(()=>EngineSetup.Detect(name));
            string? a=await primary,b=await secondary;
            runningEngines.Clear();
            if(a!=null)runningEngines[a]=library.Engines.Basalt.Port;
            if(b!=null)runningEngines[b]=library.Engines.Strata.Port;
            if(!first && Profile.Program=="" && jobs.Count==0 && runningEngines.TryGetValue(Basalt.Engine,out int found) && Profile.Port!=found){
                Profile.Port=found;ConfigureEngine();
            }
            if(first && !library.Engines.Configured && Profile.Program=="" && jobs.Count==0){
                if(a!=null || b!=null){
                    library.Engines.Selected=a??b!;
                    Profile.Port=a!=null?library.Engines.Basalt.Port:library.Engines.Strata.Port;
                }else if(detectedEngines["Basalt"]==null && detectedEngines["Strata"]!=null)library.Engines.Selected="Strata";
                ConfigureEngine();
            }
        }finally{installing=false;RefreshEngineControls();}
        if(inSettings && PageTitle.Text=="Models")Page("Models");
    }
    void SetupOptions(){
        string name=Basalt.Engine;
        var saved=Profile.Program;
        string? path=File.Exists(saved)?saved:detectedEngines.GetValueOrDefault(name);
        string status=saved!="" && !File.Exists(saved)?"Saved launcher missing. Choose its new location. ":
            selected!=null?"Connected. ":"";
        Option("Find installed engines",string.Join(" · ",new[]{"Basalt","Strata"}.Select(EngineStatus)),
            installing?"Scanning…":"Scan again",async ()=>{await DetectEngines(false);await Connect();});
        Option(name+" installation",status+(path??"Choose the installation folder if your copy is portable."),"Choose folder…",async ()=>{
            if(installing || connecting || Owned || stoppingEngine || jobs.Count!=0)return;
            var dir=desktop.PickFolders(this,new OpenFolderDialog{Title="Locate "+name}).FirstOrDefault();
            if(dir==null)return;
            var found=EngineSetup.Resolve(name,dir);
            if(found==null){desktop.Notice(this,"Choose the engine’s installation folder or use Browse for a standalone launcher.",name);return;}
            detectedEngines[name]=found;
            await ChooseEngineFile(false,found);
        });
        if(path!=null)Option("Use this installation",path,"Configure…",()=>_=ChooseEngineFile(false,path));
        Option("Existing launcher","For a local executable that starts the service without arguments.","Browse…",()=>_=ChooseEngineFile(true));
        Option(name+" releases","Install or update from the developer’s GitHub releases. Keep the same installation path to reuse your settings.","Open GitHub",()=>{
            try{Process.Start(new ProcessStartInfo(EngineSetup.ReleasesUrl(name)){UseShellExecute=true});}
            catch(Exception ex){desktop.Notice(this,ex.Message,"GitHub releases");}
        });
        if(saved!="")Option("Forget launcher","Keep the installed engine and models on disk.","Forget",()=>{
            if(Owned || connecting || stoppingEngine)return;
            Change(()=>{Profile.Program="";Profile.Config="";Profile.Fingerprint="";Profile.Auto=false;});
        });
    }
    async Task ChooseEngineFile(bool launcher,string? program=null){
        if(installing || connecting || Owned || stoppingEngine || jobs.Count!=0)return;
        var p=Profile;
        string name=Basalt.Engine;
        bool desktopApp=name=="Strata" && program!=null && !Path.GetFileName(program).Equals("python.exe",StringComparison.OrdinalIgnoreCase);
        var path=desktopApp?program:desktop.PickFiles(this,new OpenFileDialog{Title="Choose "+name+" "+(launcher?"launcher":"model or configuration"),
            Filter=launcher?"Windows application|*.exe":name=="Basalt"?"Basalt model or server profile|*.basalt;*.json":"Strata server profile|*.json"}).FirstOrDefault();
        if(path==null)return;
        try{
            if(!PcSetup.Local(path) || !File.Exists(path))throw new IOException("Choose a local file on a fixed drive.");
            var next=new EngineProfile{Program=launcher?path:program!,Config=launcher || desktopApp?"":path,Port=p.Port,Auto=true};
            if(!File.Exists(next.Program))throw new IOException("Choose an installed "+name+" launcher.");
            if(!launcher && Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase)){
                using var cfg=JsonDocument.Parse(await File.ReadAllBytesAsync(path));
                if(name=="Basalt" && cfg.RootElement.TryGetProperty("server",out var server)){
                    if(server.TryGetProperty("host",out var host) && host.GetString() is not ("127.0.0.1" or "localhost"))throw new IOException("Choose a loopback-only server configuration.");
                    if(server.TryGetProperty("port",out var port))next.Port=port.GetInt32();
                }
            }
            if(next.Port is <1024 or >65535)throw new IOException("Choose a local port between 1024 and 65535.");
            if(!desktop.Confirm(this,$"Start {name} now and whenever LocDex opens?\n\n{next.Program}\n{next.Config}\n\nFuture versions at this same location will run automatically. Only choose files you trust. Launchers and profiles can run code as your Windows user.","Start AI with LocDex"))return;
            next.Fingerprint=await Task.Run(()=>Signature(next));
            if(connecting || Owned || jobs.Count!=0 || name!=Basalt.Engine)return;
            if(name=="Basalt")library.Engines.Basalt=next;else library.Engines.Strata=next;
            library.Engines.Configured=true;
            if(!Save()){if(name=="Basalt")library.Engines.Basalt=p;else library.Engines.Strata=p;return;}
            ConfigureEngine();await StartSelected();
        }catch(Exception ex){desktop.Notice(this,ex.Message,"Engine setup");}
    }
}
