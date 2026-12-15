using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocDex;

// Credentials belong to Git Credential Manager. Only GitHub.com requests use this client.
internal sealed class GitHubClient : IDisposable
{
    readonly HttpClient http;
    internal GitHubClient(HttpMessageHandler? handler=null){
        http=new(handler??new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false}){
            BaseAddress=new("https://api.github.com/"),Timeout=TimeSpan.FromSeconds(40),MaxResponseContentBufferSize=8*1024*1024};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LocDex/0.23");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }
    public void Dispose()=>http.Dispose();
    internal static string Repository(string url){
        var match=Regex.Match(url,@"\A(?:https://github\.com/|git@github\.com:|ssh://git@github\.com/)([a-z0-9-]+)/([a-z0-9_.-]+?)(?:\.git)?/?\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        if(!match.Success || match.Groups[2].Value is "." or "..")
            throw new IOException("Select a github.com remote for GitHub tools. Other hosts support Git operations in Remotes.");
        return match.Groups[1].Value+"/"+match.Groups[2].Value;
    }
    internal async Task<string> Account(CancellationToken ct){
        using var exe=GitClient.OpenVerified()??throw new IOException("Install Git for Windows with Git Credential Manager.");
        var info=new ProcessStartInfo(exe.PathName){WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string key in info.Environment.Keys.Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)||k.StartsWith("GCM_",StringComparison.OrdinalIgnoreCase)).ToArray())info.Environment.Remove(key);
        info.Environment["GCM_INTERACTIVE"]="never";
        info.Environment["GIT_TERMINAL_PROMPT"]="0";
        info.ArgumentList.Add("credential-manager");
        info.ArgumentList.Add("get");
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        using var process=Process.Start(info)??throw new IOException("Could not start Git Credential Manager.");
        using var stop=limit.Token.Register(()=>{try{process.Kill(true);}catch(Exception){}});
        var discard=process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await process.StandardInput.WriteAsync("protocol=https\nhost=github.com\n\n");
        process.StandardInput.Close();
        string? token=null;
        while(await process.StandardOutput.ReadLineAsync(limit.Token) is {} line)
            if(line.StartsWith("password=",StringComparison.Ordinal))token=line[9..];
        await process.WaitForExitAsync(limit.Token);
        await discard;
        if(process.ExitCode!=0 || string.IsNullOrWhiteSpace(token))throw new IOException("Sign in to GitHub with Git Credential Manager first.");
        http.DefaultRequestHeaders.Authorization=new("Bearer",token);
        return (await Request(HttpMethod.Get,"user",null,ct)).GetProperty("login").GetString()??throw new IOException("GitHub account unavailable.");
    }
    async Task<JsonElement> Request(HttpMethod method,string path,object? data,CancellationToken ct){
        using var request=new HttpRequestMessage(method,path);
        if(data!=null)request.Content=JsonContent.Create(data);
        using var response=await http.SendAsync(request,ct);
        if(!response.IsSuccessStatusCode)throw new IOException((int)response.StatusCode switch{
            401=>"GitHub sign-in expired. Sign in again.",
            403=>"GitHub denied access. Check repository permissions, organisation authorisation and API limits.",
            404=>"Repository or item not found. Check the remote and your access.",
            422=>"GitHub rejected the details. Check that branches exist on GitHub, differ and have no open duplicate pull request.",
            _=>"GitHub returned HTTP "+(int)response.StatusCode+". Check GitHub before retrying."});
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }
    internal async Task<string> List(string repo,bool pulls,CancellationToken ct){
        var result=await Request(HttpMethod.Get,$"repos/{repo}/"+(pulls?"pulls":"issues")+"?state=open&per_page=100",null,ct);
        var rows=result.EnumerateArray().Where(item=>pulls || !item.TryGetProperty("pull_request",out _))
            .Select(item=>$"#{item.GetProperty("number").GetInt32()}   {item.GetProperty("title").GetString()}").ToArray();
        return "Open "+(pulls?"pull requests":"issues")+" · "+repo+" · first results page\n\n"+(rows.Length==0?"No matching items on this page.":string.Join("\n",rows));
    }
    internal async Task<string> Submit(string repo,string action,int number,string title,string body,string head,string target,CancellationToken ct){
        string path="repos/"+repo+"/";
        object data;
        HttpMethod method=HttpMethod.Post;
        switch(action){
            case "Create PR":path+="pulls";data=new{title,body,head,@base=target};break;
            case "New issue":path+="issues";data=new{title,body};break;
            case "Comment":path+=$"issues/{number}/comments";data=new{body};break;
            case "Close issue":case "Reopen issue":
                path+=$"issues/{number}";
                if((await Request(HttpMethod.Get,path,null,ct)).TryGetProperty("pull_request",out _))throw new IOException("Choose an issue number, not a pull request.");
                method=HttpMethod.Patch;data=new{state=action=="Close issue"?"closed":"open"};break;
            default:throw new IOException("Unknown GitHub action.");
        }
        return (await Request(method,path,data,ct)).GetProperty("html_url").GetString()??"Saved on GitHub.";
    }
}
