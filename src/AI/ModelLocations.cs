using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{
    const string LocationsPage="Installation & model folders";
    const int ModelFolderCount=4;
    EngineProfile EngineFor(string name)=>name=="Strata"?library.Engines.Strata:library.Engines.Basalt;
    string? ProgramFor(string name){
        var p=EngineFor(name);
        if(p.InstallFolder!="")return EngineSetup.Resolve(name,p.InstallFolder);
        return File.Exists(p.Program)?p.Program:detectedEngines.GetValueOrDefault(name);
    }
    static bool NeedsProfile(string name,string program)=>Path.GetFileName(program).Equals(name=="Basalt"?"basalt.exe":"python.exe",StringComparison.OrdinalIgnoreCase);
    static bool SameLocation(string x,string y)=>string.Equals(x,y,StringComparison.OrdinalIgnoreCase);

    // Setup supplies folder choices only. It cannot approve or start an executable.
    void ApplySetupFolders(string directory){
        try{
            var file=AppPaths.Child(directory,"LocDex.backends.txt");
            if(!File.Exists(file))return;
            AppPaths.CheckParents(file);
            if(new FileInfo(file).Length>65536)throw new IOException();
            var choices=File.ReadAllLines(file);
            if(choices.Length!=2)throw new IOException();
            File.Delete(file);
            for(int i=0;i<choices.Length;i++){
                string folder=choices[i].Trim();
                if(folder.Length!=0)SaveLocation(i==0?"Basalt":"Strata",-1,setupFolder:folder);
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){
            desktop.Notice(this,"Check your backend installation folders in Settings → Models. Setup could not apply the saved choices.",LocationsPage);
        }
    }

    void SaveLocation(string name,int slot,bool remove=false,string? setupFolder=null){
        var p=EngineFor(name);
        bool installation=slot<0;
        if(name==Basalt.Engine && (espSaving || installation && (connecting || stoppingEngine || installing))){
            desktop.Notice(this,"Wait for the current engine operation to finish and try again.",LocationsPage);
            return;
        }
        var previous=installation?p.InstallFolder:p.ModelFolders.ElementAtOrDefault(slot)??"";
        if(remove && previous=="")return;
        string folder="";
        if(!remove){
            try{
                string? chosen;
                if(setupFolder!=null)chosen=EngineSetup.SetupFolder(name,setupFolder);
                else{
                    var pick=new OpenFolderDialog{Title=installation?"Locate "+name:"Choose "+name+" model folder "+(slot+1)};
                    if(Directory.Exists(previous))pick.InitialDirectory=previous;
                    chosen=desktop.PickFolders(this,pick).FirstOrDefault();
                    if(chosen==null)return;
                }
                if(!PcSetup.Local(chosen) || !Directory.Exists(chosen))throw new IOException("Choose an existing folder on a local drive.");
                folder=Path.TrimEndingDirectorySeparator(Path.GetFullPath(chosen));
                if(SameLocation(folder,previous))return;
                if(installation && EngineSetup.Resolve(name,folder)==null)
                    throw new IOException("Choose the installation folder containing "+name+" or its supported launcher.");
                if(!installation && p.ModelFolders.Any(path=>SameLocation(path,folder)))
                    throw new IOException("This model folder is already listed for "+name+".");
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){
                desktop.Notice(this,ex.Message,LocationsPage);return;
            }
        }
        if(!ReferenceEquals(p,EngineFor(name)))return;
        var next=p.Copy();
        if(installation){
            if(p.Program!="" && !SameLocation(p.Program,EngineSetup.Resolve(name,folder)??"")){
                string change=setupFolder==null?"":$"Use the {name} installation selected during setup?\n\n{folder}\n\n";
                if(!desktop.Confirm(this,change+"This clears the old launcher approval. Configure the new installation before starting it. Any running server will keep running.","Change "+name+" installation"))return;
                next.Program=next.Config=next.Fingerprint=next.ServerPython=next.CudaBin="";
                next.EspModels=[];
                next.Restart=next.Auto=false;
            }
            next.InstallFolder=folder;
        }else{
            if(slot>=ModelFolderCount || slot>next.ModelFolders.Count)return;
            if(remove)next.ModelFolders.RemoveAt(slot);
            else if(slot==next.ModelFolders.Count)next.ModelFolders.Add(folder);
            else next.ModelFolders[slot]=folder;
        }
        void Assign(EngineProfile value){if(name=="Basalt")library.Engines.Basalt=value;else library.Engines.Strata=value;}
        if(!ReferenceEquals(p,EngineFor(name)))return;
        Assign(next);
        if(!Save()){Assign(p);return;}
        if(setupFolder!=null)return;
        var offset=SettingsScroll.VerticalOffset;
        Page(PageTitle.Text);
        SettingsScroll.ScrollToVerticalOffset(offset);
    }

    void LocationOptions(){
        Option("Models","Return to backend and startup controls.","Back",()=>Page("Models"));
        foreach(var name in new[]{"Basalt","Strata"}){
            SettingsHeading(name);
            var p=EngineFor(name);
            string? program=ProgramFor(name);
            void Row(string title,string text,int slot,bool assigned){
                var bar=new WrapPanel();
                void Add(string label,Action action){
                    var button=new Button{Content=label,ToolTip=label+" · "+title,Padding=new(10,0,10,0),Margin=new(0,7,6,0)};
                    button.Click+=(_,_)=>action();
                    bar.Children.Add(button);
                }
                Add(assigned?"Change…":"Choose…",()=>SaveLocation(name,slot));
                if(slot>=0 && assigned){
                    Add("Open",()=>OpenLocation(p.ModelFolders[slot]));
                    if(name==Basalt.Engine && !Owned && program!=null && NeedsProfile(name,program))
                        Add("Choose profile…",()=>_=BrowseLocation(name,p.ModelFolders[slot]));
                }
                if(slot<0 && name==Basalt.Engine && program!=null)
                    Add("Configure…",()=>_=ChooseEngineFile(false,program));
                if(assigned)Add(slot<0?"Use automatic detection":"Remove",()=>SaveLocation(name,slot,true));
                Option(title,text,extra:bar);
            }
            Row(name+" installation",p.InstallFolder!=""?p.InstallFolder+(program==null?" · Unavailable":""):
                program??"Automatic detection", -1,p.InstallFolder!="");
            Option(name+" model folders",$"{p.ModelFolders.Count} of {ModelFolderCount} locations. Only the backend supplies the model list. Removing a shortcut leaves files and startup settings intact."+
                (name=="Strata"?" Strata Terminal uses server profiles. Strata Desktop manages its own model library.":" Choose a JSON server profile."));
            for(int slot=0;slot<Math.Min(p.ModelFolders.Count+1,ModelFolderCount);slot++){
                var folder=p.ModelFolders.ElementAtOrDefault(slot);
                Row(name+" model folder "+(slot+1),folder==null?"Add a location":folder+(Directory.Exists(folder)?"":" · Unavailable"),slot,folder!=null);
            }
        }
    }
    void OpenLocation(string path){
        try{
            if(!Directory.Exists(path))throw new IOException("This folder is unavailable. Reconnect the drive or change the location.");
            desktop.OpenExplorer(this,path);
        }catch(Exception ex){desktop.Notice(this,ex.Message,LocationsPage);}
    }
    async Task BrowseLocation(string name,string folder){
        if(!Directory.Exists(folder)){OpenLocation(folder);return;}
        var program=ProgramFor(name);
        if(program==null || !NeedsProfile(name,program) || Owned){OpenLocation(folder);return;}
        await ChooseEngineFile(false,program,folder);
    }
    void AddLocationMenu(List<(string,Action?)> rows){
        string name=Basalt.Engine;
        var folders=EngineFor(name).ModelFolders.Take(ModelFolderCount).ToArray();
        if(folders.Length>0)rows.Add(("-",null));
        foreach(var folder in folders)rows.Add(("Browse · "+folder,()=>_=BrowseLocation(name,folder)));
        rows.Add(("Manage model folders…",()=>Page(LocationsPage)));
    }
}
