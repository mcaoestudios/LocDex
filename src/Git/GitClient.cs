using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LocDex;

internal static class GitClient
{
#if FLOW_TEST
    internal static bool AllowTestFiles;
#endif
    internal static string? Find(){
        using var git=OpenVerified();
        return git?.PathName;
    }
    internal static TrustedGit? OpenVerified(){
        IEnumerable<string> Locations(){
            foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine}){
                string? path=null;
                try{using var key=hive.OpenSubKey(@"Software\GitForWindows");path=key?.GetValue("InstallPath") as string;}catch(Exception){}
                if(!string.IsNullOrWhiteSpace(path))yield return Path.Combine(path,"cmd");
            }
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Git","cmd");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Git","cmd");
            foreach(var dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(';'))yield return dir.Trim(' ','"');
        }
        foreach(var location in Locations().Distinct(StringComparer.OrdinalIgnoreCase)){
            if(!Path.IsPathFullyQualified(location) || location.StartsWith('\\'))continue;
            if(TrustedGit.Resolve(Path.Combine(location,"git.exe")) is {} verified)return verified;
        }
        return null;
    }
    internal static string Redact(string text){
        text=Regex.Replace(text,@"(?i)(https?://)[^/\s]+@","$1[hidden]@");
        return Regex.Replace(text,@"(?i)\b(gh[pousr]_|github_pat_|glpat-)[\w-]+","[hidden]");
    }
    static async Task<string> Read(StreamReader reader,int limit){
        var result=new StringBuilder();
        var buffer=new char[4096];
        int read;
        while((read=await reader.ReadAsync(buffer))>0){
            if(result.Length<=limit)result.Append(buffer,0,Math.Min(read,limit+1-result.Length));
        }
        return result.ToString();
    }
    internal static async Task<string> Run(string root,string[] args,bool setup=false,bool network=false,CancellationToken ct=default){
        if(!setup && !Path.Exists(Path.Combine(root,".git")))throw new IOException("Open a repository root or initialise this project first.");
        using var exe=OpenVerified()??throw new IOException("Install a signed copy of Git for Windows, then reopen Settings → Git.");
        var info=new ProcessStartInfo(exe.PathName){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(var key in info.Environment.Keys.Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase) || k.StartsWith("GCM_",StringComparison.OrdinalIgnoreCase)).ToArray())info.Environment.Remove(key);
        info.Environment["GIT_TERMINAL_PROMPT"]="0";
        info.Environment["GIT_NO_LAZY_FETCH"]="1";
        info.Environment["GIT_ALLOW_PROTOCOL"]="https:ssh";
#if FLOW_TEST
        if(AllowTestFiles)info.Environment["GIT_ALLOW_PROTOCOL"]="file";
#endif
        foreach(string arg in new[]{"--no-pager","--no-optional-locks","-c","core.fsmonitor=false","-c","core.quotePath=false"}.Concat(args))info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Could not run Git.");
        process.StandardInput.Close();
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(network?300:45));
        using var cleanup=stop.Token.Register(()=>{try{process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
        var stdout=Read(process.StandardOutput,256000);
        var stderr=Read(process.StandardError,4000);
        await process.WaitForExitAsync();
        var result=(await stdout).TrimEnd('\r','\n');
        var error=(await stderr).Trim();
        stop.Token.ThrowIfCancellationRequested();
        if(process.ExitCode!=0){
            if(network)throw new IOException("Git could not complete the remote operation. Check the URL, credentials, branch and access. Pull requires a clean fast-forward. No force operation was attempted.");
            string reason=Redact(error.Length>0?error:result);
            throw new IOException(reason.Length>800?reason[..800]:reason);
        }
        if(result.Length>256000)throw new IOException("Git returned too much data. Narrow the selection and try again.");
        return result;
    }
    internal static string Url(string value){
        value=value.Trim();
#if FLOW_TEST
        if(AllowTestFiles && Path.IsPathFullyQualified(value) && Directory.Exists(value))return value;
#endif
        if(value.Length>2048 || value.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)) || value.IndexOfAny(['\\','?','#','%'])>=0 ||
            value.Split('/').Any(p=>p is ".." or "."))throw new IOException("Enter a clean HTTPS or SSH repository URL.");
        if(Regex.IsMatch(value,@"^git@[\w.-]+:[\w./-]+$"))return value;
        if(!Uri.TryCreate(value,UriKind.Absolute,out var uri) || uri.Scheme is not ("https" or "ssh") ||
            uri.AbsolutePath.Length<2 || uri.Host=="" || uri.IsLoopback ||
            (uri.UserInfo!="" && (uri.Scheme!="ssh" || !Regex.IsMatch(uri.UserInfo,@"^[\w.-]+$"))))
            throw new IOException("Use HTTPS or SSH, for example https://github.com/owner/project.git. Never paste a password or token.");
        return value;
    }
    internal static string Ref(string name){
        if(!Regex.IsMatch(name,@"\A[A-Za-z0-9_][a-zA-Z0-9._/-]{0,199}\z") || name.Contains("..") ||
            name.Split('/').Any(p=>p=="" || p.StartsWith('.') || p.EndsWith('.') || p.EndsWith(".lock")) || name=="HEAD")
            throw new IOException("Enter a valid branch or remote name.");
        return name;
    }
    internal static async Task<string> Sync(string root,string action,string remote,string branch,string expectedUrl,string expectedHead,CancellationToken ct){
        Ref(remote);
        if(await Remote(root,remote,action=="Push",ct)!=expectedUrl)
            throw new IOException("Remote changed. Review and try again.");
        if(action!="Fetch"){
            Ref(branch);
            if(await Run(root,["branch","--show-current"],ct:ct)!=branch || await Run(root,["rev-parse","HEAD"],ct:ct)!=expectedHead)
                throw new IOException("Branch or commit changed. Review and try again.");
        }
        if(action=="Pull" && (await Run(root,["status","--porcelain"],ct:ct)).Length>0)
            throw new IOException("Commit or set aside local changes before pulling.");
        string[] args=action switch{
            "Fetch"=>["fetch","--no-recurse-submodules",remote],
            "Pull"=>["pull","--no-rebase","--ff-only","--no-recurse-submodules",remote,"refs/heads/"+branch],
            "Push"=>["-c","remote."+remote+".mirror=false","push","--no-follow-tags","--recurse-submodules=no",remote,expectedHead+":refs/heads/"+branch],
            _=>throw new IOException("Unknown Git action.")
        };
        await Run(root,args,network:true,ct:ct);
        return action+" completed · "+remote+(branch==""?"":"/"+branch)+"\n"+await Run(root,["status","--short","--branch"],ct:ct);
    }
    internal static string FileName(string name){
        if(string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['\0','\n','\r',':','*','?'])>=0 ||
            Path.IsPathRooted(name) || name.Split('/','\\').Any(p=>p is "." or ".." or "" || p.Equals(".git",StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Enter one project-relative file path, without wildcards.");
        return name;
    }
    internal static async Task<string> Stage(string root,string path,bool undo,CancellationToken ct){
        path=FileName(path);
        bool unborn=undo && (await Run(root,["rev-parse","--revs-only","HEAD"],ct:ct)).Length==0;
        string[] args=!undo?["add","--",path]:unborn?["rm","--cached","--",path]:["restore","--staged","--",path];
        await Run(root,["--literal-pathspecs",..args],ct:ct);
        return await Run(root,["status","--short","--branch"],ct:ct);
    }
    internal static async Task<string> Remote(string root,string remote,bool push,CancellationToken ct){
        var result=await Run(root,["remote","get-url",..(push?new[]{"--push"}:Array.Empty<string>()),"--all",Ref(remote)],ct:ct);
        return Url(result);
    }
}
