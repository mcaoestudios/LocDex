using System.Diagnostics;
using System.Text.Json;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{
    static Version? LocalRelease(string folder){
        if(!Path.IsPathFullyQualified(folder) || folder.StartsWith('\\') || folder.StartsWith('/'))return null;
        var file=Path.Combine(folder,"LocDex-Setup-x64.exe");
        if(!File.Exists(file) || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))return null;
        var info=FileVersionInfo.GetVersionInfo(file);
        return info.ProductName?.Trim()=="LocDex" && Version.TryParse(info.ProductVersion?.Trim(),out var version)?version:null;
    }

    async Task CheckLocalRelease(bool automatic){
        string folder=library.ReleaseFolder;
        if(automatic && library.CheckGitHub)await CheckGitHub(true);
        if(folder=="" || automatic && !library.CheckUpdates)return;
        string message;
        try{
            var latest=await Task.Run(()=>LocalRelease(folder));
            if(folder!=library.ReleaseFolder || !IsLoaded)return;
            var current=typeof(Shell).Assembly.GetName().Version!;
            if(latest!=null && latest>current){
                if(desktop.Confirm(this,$"LocDex {latest} is available in\n{folder}\n\nOpen the folder? Check the installer’s publisher and source before running it. Save your work and exit LocDex before setup.","Local update available"))
                    desktop.OpenExplorer(this,folder);
                return;
            }
            message=latest==null?"No recognised LocDex-Setup-x64.exe in the selected folder.":$"No newer installer found. Running {current}.";
        }catch(Exception ex){message=ex.Message;}
        if(!automatic)desktop.Notice(this,message,"Check for updates");
    }

    bool checkingRelease;
    async Task CheckGitHub(bool automatic){
        if(checkingRelease)return;
        checkingRelease=true;
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var response=await Releases.Web.GetAsync("https://api.github.com/repos/mcaoestudios/LocDex/releases/latest",timeout.Token);
            if(response.StatusCode==System.Net.HttpStatusCode.NotFound){
                if(!automatic)desktop.Notice(this,"No public release is available yet.","Updates");
                return;
            }
            response.EnsureSuccessStatusCode();
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            string tag=doc.RootElement.GetProperty("tag_name").GetString()!;
            if(!Version.TryParse(tag.TrimStart('v'),out var v) || tag!="v"+v || v.Build<0)throw new InvalidDataException();
            var latest=new Version(v.Major,v.Minor,v.Build,Math.Max(0,v.Revision));
            if(latest<=typeof(Shell).Assembly.GetName().Version!){
                if(!automatic)desktop.Notice(this,"You already have the latest release.","Updates");
                return;
            }
            var asset=doc.RootElement.GetProperty("assets").EnumerateArray().Single(a=>a.GetProperty("name").GetString()==Releases.Setup);
            string digest=asset.GetProperty("digest").GetString()!;
            long bytes=asset.GetProperty("size").GetInt64();
            if(!digest.StartsWith("sha256:") || bytes is <=0 or >1073741824)throw new InvalidDataException();
            if(!IsLoaded || !desktop.Confirm(this,$"Download LocDex {v} ({bytes/1048576d:N1} MiB) from GitHub and verify SHA-256? The unsigned installer will not run automatically.","Update available"))return;
            var dir=Directory.CreateDirectory(AppPaths.Child(AppPaths.Home,"Updates","v"+v)).FullName;
            var path=Path.Combine(dir,Releases.Setup);
            await Releases.Fetch($"https://github.com/mcaoestudios/LocDex/releases/download/{tag}/{Releases.Setup}",path,digest[7..],bytes,default);
            if(LocalRelease(dir)!=latest)throw new InvalidDataException();
            if(IsLoaded && desktop.Confirm(this,"SHA-256 and version match. Open the download folder? Save your work and exit LocDex before running setup.","Verified download"))desktop.OpenExplorer(this,dir);
        }catch(Exception){if(!automatic && IsLoaded)desktop.Notice(this,"Could not verify a GitHub update. No installer was started.","Updates");}
        finally{checkingRelease=false;}
    }
    void UpdateOptions(){
        SettingsHeading("Online updates");
        Option("GitHub releases","Check mcaoestudios/LocDex for an update. Downloads require approval and SHA-256 verification.","Check GitHub",()=>_=CheckGitHub(false));
        ToggleOption("Check GitHub on startup","Contact GitHub when LocDex opens. No workspace data is included.",library.CheckGitHub,()=>library.CheckGitHub=!library.CheckGitHub);
        SettingsHeading("Local installer");
        Option("Local updates",library.ReleaseFolder==""?"Choose a local folder containing LocDex-Setup-x64.exe. Version checks never run the installer.":library.ReleaseFolder,"Choose folder…",()=>{
            var path=desktop.PickFolders(this,new OpenFolderDialog{Title="LocDex installer folder"}).FirstOrDefault();
            if(path==null)return;
            if(!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || path.StartsWith('/')){desktop.Notice(this,"Choose a local drive.","Updates");return;}
            Change(()=>library.ReleaseFolder=path);
            _=CheckLocalRelease(false);
        });
        if(library.ReleaseFolder=="")return;
        ToggleOption("Check on startup","Notify me when this folder contains a newer version.",library.CheckUpdates,()=>library.CheckUpdates=!library.CheckUpdates);
        Option("Check for updates","Compare the installer version with the running app.","Check now",()=>_=CheckLocalRelease(false));
        Option("Stop checking this folder","Forget the path. Files stay in place.","Disconnect",()=>Change(()=>{library.ReleaseFolder="";library.CheckUpdates=false;}));
    }
}
