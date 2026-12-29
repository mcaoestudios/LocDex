using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace LocDex;
public partial class Shell
{
    readonly Dictionary<string,string?> detectedEngines=[];
    readonly Dictionary<string,int> runningEngines=[];
    string EngineStatus(string name){
        if(runningEngines.TryGetValue(name,out var port))return $"{name} running on {port}";
        return name+(ProgramFor(name)!=null?" installed":" not detected");
    }
    async Task DetectEngines(bool first){
        if(installing || connecting || stoppingEngine)return;
        installing=true;RefreshEngineControls();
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
                }else if(ProgramFor("Basalt")==null && ProgramFor("Strata")!=null)library.Engines.Selected="Strata";
                ConfigureEngine();
            }
        }finally{installing=false;RefreshEngineControls();}
        if(inSettings && PageTitle.Text=="Models")Page("Models");
    }
    void SetupOptions(){
        string name=Basalt.Engine;
        var saved=Profile.Program;
        string? path=ProgramFor(name);
        string status=saved!="" && !File.Exists(saved)?"Saved launcher missing. Choose its new location. ":
            selected!=null?"Connected. ":"";
        if(Profile.Config!="" && !IsServerProfile(Profile.Config))status=ProfileRequired+" ";
        Option("Find installed engines",string.Join(" · ",new[]{"Basalt","Strata"}.Select(EngineStatus)),
            installing?"Scanning…":"Scan again",async ()=>{await DetectEngines(false);await Connect();});
        Option(name+" installation",status+(path??(Profile.InstallFolder!=""?Profile.InstallFolder+" · Unavailable":"Choose the installation folder if your copy is portable.")),"Choose folder…",()=>SaveLocation(name,-1));
        if(CurrentUpdate is {} update)Option("Basalt profile update",update.Config+" · "+update.Count+" models","Review…",()=>_=ReviewProfileUpdate());
        if(path!=null)Option("Use this installation",path,"Configure…",()=>_=ChooseEngineFile(false,path));
        Option("Existing launcher","For a local executable that starts the service without arguments.","Browse…",()=>_=ChooseEngineFile(true));
        if(name=="Basalt" && Baseline(Profile)!=null){
            if(basaltRelease is {} release && release.Version>Baseline(Profile))
                Option("Basalt update",basaltReleaseStatus,$"Install {release.Version}",()=>_=InstallBasaltRelease());
            else Option("Basalt update",basaltReleaseStatus,"Check now",()=>_=CheckBasaltRelease());
        }
        Option(name+" releases","Install or update from the developer’s GitHub releases. Keep the same installation path to reuse your settings.","Open GitHub",()=>{
            try{Process.Start(new ProcessStartInfo(EngineSetup.ReleasesUrl(name)){UseShellExecute=true});}
            catch(Exception ex){desktop.Notice(this,ex.Message,"GitHub releases");}
        });
        if(saved!="")Option("Forget launcher","Keep the installed engine and models on disk.","Forget",()=>{
            if(Owned || connecting || stoppingEngine)return;
            Change(()=>{Profile.Program=Profile.Config=Profile.Fingerprint=Profile.ServerPython=Profile.CudaBin="";Profile.Restart=Profile.Auto=false;});
        });
    }
    string? PickServerProfile(string name,string[] paths){
        var dialog=new Window{Owner=this,Title="Choose a "+name+" profile",Width=Math.Min(620,SystemParameters.WorkArea.Width-32),
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel();
        var list=new StackPanel();
        panel.Children.Add(new TextBlock{Text="Select the server configuration to review before starting AI.",TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,10)});
        panel.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=Math.Min(350,SystemParameters.WorkArea.Height/2)});
        string? result=null;
        foreach(string path in paths.Append("")){
            var button=new Button{Content=new TextBlock{Text=path==""?"Browse for another profile…":path,TextWrapping=TextWrapping.Wrap},
                HorizontalContentAlignment=HorizontalAlignment.Left,Height=double.NaN,Padding=new(12,9,12,9),Margin=new(0,3,0,3)};
            button.Click+=(_,_)=>{result=path;dialog.Close();};
            list.Children.Add(button);
        }
        StyleDialog(dialog,panel);
        dialog.ShowDialog();
        return result;
    }
    async Task ChooseEngineFile(bool launcher,string? program=null,string? folder=null,bool discover=false,ProfileUpdate? update=null,bool startNow=false){
        if(installing || connecting || Owned || stoppingEngine || espSaving || jobs.Count!=0){
            desktop.Notice(this,"Finish any active tasks and stop AI started by LocDex before changing the startup configuration.",LocationsPage);
            return;
        }
        var p=Profile;
        string name=Basalt.Engine;
        bool directLaunch=program!=null && !NeedsProfile(name,program);
        string? match=update?.Config;
        if(discover && program!=null && !directLaunch){
            installing=true;RefreshEngineControls();
            try{
                var results=await Task.Run(()=>EngineSetup.Profiles(name,program,p.InstallFolder));
                if(closing || !ReferenceEquals(p,Profile))return;
                if(results.Length==1)match=results[0];
                else if(results.Length>1){
                    match=PickServerProfile(name,results);
                    if(match==null)return;
                    if(match=="")match=null;
                }
                else desktop.Notice(this,$"Found {name}, but no compatible JSON profile in its installation, run, config or profiles folders. Choose the server JSON created by {name}. If you don’t have one, configure a model in {name} first.","Server profile needed");
            }finally{installing=false;RefreshEngineControls();}
            if(closing || !ReferenceEquals(p,Profile))return;
        }
        var path=directLaunch?program:match??desktop.PickFiles(this,new OpenFileDialog{Title="Choose "+name+" "+(launcher?"launcher":"JSON server profile"),
            InitialDirectory=launcher?"":folder??EngineSetup.Root(program!),
            Filter=launcher?"Windows application|*.exe":name+" server profile|*.json"}).FirstOrDefault();
        if(path==null)return;
        try{
            if(!PcSetup.Local(path) || !File.Exists(path))throw new IOException("Choose a local file on a fixed drive.");
            var next=p.Copy();
            if(launcher && !Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Choose a Windows executable.");
            if(launcher)next.InstallFolder="";
            next.Program=launcher?path:program!;
            next.Config=launcher || directLaunch?"":path;
            if(discover && next.InstallFolder=="" && NeedsProfile(name,next.Program))next.InstallFolder=EngineSetup.Root(next.Program);
            EngineSetup.Runtime(name,next);
            if(update!=null){
                var folderPath=Path.TrimEndingDirectorySeparator(p.InstallFolder);
                if(SameLocation(folderPath,EngineSetup.Root(p.Program)))next.InstallFolder=EngineSetup.Root(next.Program);
                else if(SameLocation(folderPath,Path.GetDirectoryName(p.Program)!))next.InstallFolder=Path.GetDirectoryName(next.Program)!;
            }else{
                if(next.Program!=p.Program || next.Config!=p.Config)next.Restart=false;
                next.Auto=true;
            }
            if(!File.Exists(next.Program))throw new IOException("Choose an installed "+name+" launcher.");
            byte[]? profileBytes=null;
            if(next.Config!=""){
                if(!IsServerProfile(path))throw new InvalidDataException(ProfileRequired);
                if(new FileInfo(path).Length>8*1024*1024)throw new InvalidDataException("Choose a server JSON smaller than 8 MiB.");
                profileBytes=await File.ReadAllBytesAsync(path);
                using var cfg=JsonDocument.Parse(profileBytes);
                next.Port=EngineSetup.ProfilePort(name,cfg.RootElement,next.Port);
            }
            if(next.Port is <1024 or >65535)throw new IOException("Choose a local port between 1024 and 65535.");
            var runtime=next.ServerPython==""?"":"\n"+next.ServerPython+"\n"+Path.Combine(EngineSetup.Root(next.Program),"serve","server.py")+(next.CudaBin==""?"":"\nCUDA · "+next.CudaBin);
            next.Fingerprint=Signature(next,profileBytes);
            if(update==null && next.Fingerprint!=p.Fingerprint)next.EspModels=[];
            if(update!=null && (next.Port!=p.Port || !ReferenceEquals(p,update.Source)))throw new InvalidDataException("The profile changed. Refresh models and review it again.");
            bool launch=next.Auto || startNow;
            var prompt=update!=null?$"Approve the updated Basalt profile and {(launch?"start AI":"connect")} now? Startup preferences will stay unchanged.":$"Start {name} now and whenever LocDex opens?";
            if(!desktop.Confirm(this,$"{prompt}\n\n{next.Program}{runtime}\n{next.Config}\nLocal port · {next.Port}\n\nAn existing server keeps its current model until restarted.\n\nFuture versions at this same location will run automatically. Only choose files you trust. Launchers and profiles can run code as your Windows user.","Start AI with LocDex"))return;
            if(connecting || Owned || jobs.Count!=0 || name!=Basalt.Engine || !ReferenceEquals(p,Profile))return;
            if(name=="Basalt")library.Engines.Basalt=next;else library.Engines.Strata=next;
            library.Engines.Configured=true;
            if(!Save()){if(name=="Basalt")library.Engines.Basalt=p;else library.Engines.Strata=p;return;}
            ConfigureEngine();
            if(launch)await LaunchSelected();else await Connect();
        }catch(Exception ex){
            desktop.Notice(this,ex is JsonException or FormatException or InvalidOperationException?"Invalid server JSON. Use Configure in Models to choose the profile generated by "+name+".":ex.Message,"Engine setup");
        }
    }
}
