using System.Text.Json;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{
    static Version RunningVersion=>typeof(Shell).Assembly.GetName().Version!;

    static Version? LocalRelease(string folder){
        if(!Path.IsPathFullyQualified(folder) || folder.StartsWith('\\') || folder.StartsWith('/'))return null;
        return Releases.InstallerVersion(Path.Combine(folder,Releases.Setup));
    }

    async Task CheckLocalRelease(bool automatic){
        string folder=library.ReleaseFolder;
        if(folder=="" || automatic && !library.CheckUpdates)return;
        string message;
        try{
            var latest=await Task.Run(()=>LocalRelease(folder));
            if(folder!=library.ReleaseFolder || !IsLoaded || closing || automatic && !library.CheckUpdates)return;
            localCard?.Dismiss();
            if(latest!=null && latest>RunningVersion){
                ShowUpdate(new(latest,Folder:folder));
                return;
            }
            message=latest==null?"No recognised LocDex-Setup-x64.exe in the selected folder.":$"No newer installer found. Running {RunningVersion}.";
        }catch(Exception ex){message=ex.Message;}
        if(!automatic && IsLoaded && !closing)desktop.Notice(this,message,"Check for updates");
    }

    sealed record UpdateOffer(Version Version,string? Folder=null,string Tag="",string Body="",string Digest="",long Bytes=0);
    static UpdateOffer? GitHubOffer(JsonElement release){
        if(release.TryGetProperty("draft",out var draft) && draft.GetBoolean() ||
           release.TryGetProperty("prerelease",out var preview) && preview.GetBoolean())throw new InvalidDataException();
        string tag=release.GetProperty("tag_name").GetString()!;
        if(!Version.TryParse(tag.TrimStart('v'),out var v) || tag!="v"+v || v.Build<0)throw new InvalidDataException();
        var latest=new Version(v.Major,v.Minor,v.Build,Math.Max(0,v.Revision));
        if(latest<=RunningVersion)return null;
        var asset=release.GetProperty("assets").EnumerateArray().Single(a=>a.GetProperty("name").GetString()==Releases.Setup);
        string? digest=asset.GetProperty("digest").GetString();
        long bytes=asset.GetProperty("size").GetInt64();
        if(digest is not {Length:71} || !digest.StartsWith("sha256:",StringComparison.Ordinal) ||
           !digest[7..].All(Uri.IsHexDigit) || bytes is <=0 or >1073741824)throw new InvalidDataException();
        var body=release.TryGetProperty("body",out var notes)?notes.GetString()??"":"";
        return new(latest,Tag:tag,Body:body,Digest:digest[7..],Bytes:bytes);
    }

    static async Task<string> DownloadUpdate(UpdateOffer offer,IProgress<int> progress,CancellationToken ct){
        var dir=Directory.CreateDirectory(AppPaths.Child(AppPaths.Home,"Updates",offer.Tag)).FullName;
        var path=Path.Combine(dir,Releases.Setup);
        await Releases.Fetch($"https://github.com/mcaoestudios/LocDex/releases/download/{offer.Tag}/{Releases.Setup}",
            path,offer.Digest,offer.Bytes,offer.Version,progress,ct);
        return dir;
    }

    // The release feed belongs to the app, independent of workspace and backend settings.
    DispatcherTimer? releaseTimer;
    Version? notifiedVersion;
    Task StartReleaseChecks(HttpClient? client=null){
        if(releaseTimer!=null || closing)return Task.CompletedTask;
        releaseTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromHours(1)};
        releaseTimer.Tick+=async (_,_)=>await CheckGitHub(true,client);
        Closed+=(_,_)=>releaseTimer.Stop();
        releaseTimer.Start();
        return CheckGitHub(true,client);
    }

    bool checkingRelease;
    async Task CheckGitHub(bool automatic,HttpClient? client=null){
        if(checkingRelease)return;
        if(gitHubCard is {Downloading:true} active){if(!automatic)active.BringIntoView();return;}
        checkingRelease=true;
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var response=await (client??Releases.Web).GetAsync("https://api.github.com/repos/mcaoestudios/LocDex/releases/latest",timeout.Token);
            if(!IsLoaded || closing || gitHubCard is {Downloading:true})return;
            if(response.StatusCode==System.Net.HttpStatusCode.NotFound){
                gitHubCard?.Dismiss();
                if(!automatic)desktop.Notice(this,"No public release is available yet.","Updates");
                return;
            }
            response.EnsureSuccessStatusCode();
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            var offer=GitHubOffer(doc.RootElement);
            if(!IsLoaded || closing || gitHubCard is {Downloading:true})return;
            if(offer==null){
                gitHubCard?.Dismiss();
                if(!automatic)desktop.Notice(this,"You already have the latest release.","Updates");
                return;
            }
            // Respect a dismissal or a one-hour reminder. A newer release can still appear.
            if(automatic && offer.Version==notifiedVersion)return;
            notifiedVersion=offer.Version;
            ShowUpdate(offer);
        }catch(Exception){if(!automatic && IsLoaded && !closing)desktop.Notice(this,"Could not verify a GitHub update. No installer was started.","Updates");}
        finally{checkingRelease=false;}
    }
    void UpdateOptions(){
        SettingsHeading("Online updates");
        Option("GitHub releases","LocDex checks GitHub at startup and hourly while open. No workspace data is sent. You choose when to download and install.","Check GitHub",()=>_=CheckGitHub(false));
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
        Option("Stop checking this folder","Forget the path. Files stay in place.","Disconnect",()=>Change(()=>{library.ReleaseFolder="";library.CheckUpdates=false;localCard?.Dismiss();}));
    }
}
