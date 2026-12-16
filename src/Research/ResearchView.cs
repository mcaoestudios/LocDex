using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace LocDex;

public sealed record WebSource(string Title,string Url);
internal sealed record WebResult(string Text,WebSource[] Sources);

// One private browser for the lifetime of a reply. Only fixed extraction scripts run.
internal sealed class ResearchView : DockPanel, IDisposable
{
    readonly WebView2 web=new() {CreationProperties=new CoreWebView2CreationProperties {
        UserDataFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LocDex","Research"),
        IsInPrivateModeEnabled=true, ProfileName="Research"}};
    readonly TextBlock address=new() {TextWrapping=TextWrapping.Wrap,Margin=new(10),MaxHeight=58};
    readonly Button resume=new() {Content="Resume research",Visibility=Visibility.Collapsed,Margin=new(6)};
    readonly CancellationTokenSource closed=new();
    TaskCompletionSource? waiting;
    internal bool IsWaiting=>waiting!=null;
    internal Action<bool>? Waiting;
    bool configured;
    internal Action? ShowPage;
    internal Action<string>? Activity;
    internal static ResearchView Open(Uri url)
    {
        var view=new ResearchView();
        view.web.CreationProperties.ProfileName="Manual";
        view.Loaded+=async (_,_)=>{
            if(view.configured)return;
            try {view.web.IsEnabled=true;await view.Visit(url,view.closed.Token);}
            catch(Exception){view.address.Text=RuntimeChecks.HasBrowser()?"Unable to open "+url.Host:RuntimeChecks.BrowserHelp;}
        };
        return view;
    }

    internal ResearchView()
    {
        var bar=new DockPanel();
        SetDock(bar,Dock.Top);
        SetDock(resume,Dock.Right);
        bar.Children.Add(resume);
        bar.Children.Add(address);
        Children.Add(bar);
        Children.Add(web);
        resume.Click+=(_,_)=>waiting?.TrySetResult();
        web.IsEnabled=false;
    }

    internal static bool Allowed(Uri url)=>url.IsAbsoluteUri && url.Scheme=="https" && url.IsDefaultPort &&
        url.UserInfo.Length==0 && url.HostNameType==UriHostNameType.Dns && url.Host.Contains('.') &&
        !url.IsLoopback && !url.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase) &&
        !url.Host.EndsWith(".localhost",StringComparison.OrdinalIgnoreCase);

    async Task Ready(CancellationToken ct)
    {
        if(configured)return;
        await web.EnsureCoreWebView2Async().WaitAsync(TimeSpan.FromSeconds(20),ct);
        var core=web.CoreWebView2;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.AreDefaultScriptDialogsEnabled=false;
        core.Settings.AreDefaultContextMenusEnabled=false;
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.NewWindowRequested+=(_,e)=>e.Handled=true;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        core.LaunchingExternalUriScheme+=(_,e)=>e.Cancel=true;
        core.BasicAuthenticationRequested+=(_,e)=>e.Cancel=true;
        core.NavigationStarting+=(_,e)=>{
            if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var u) || !Allowed(u)){e.Cancel=true;return;}
            address.Text=u.GetLeftPart(UriPartial.Path);
            resume.IsEnabled=false;
        };
        core.NavigationCompleted+=(_,e)=>resume.IsEnabled=e.IsSuccess;
        configured=true;
    }

    async Task Visit(Uri url,CancellationToken ct)
    {
        if(!Allowed(url))throw new InvalidDataException();
        await Ready(ct);
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Finish(object? sender,CoreWebView2NavigationCompletedEventArgs e)=>done.TrySetResult(e.IsSuccess);
        web.NavigationCompleted+=Finish;
        try
        {
            Activity?.Invoke("Visiting · "+url.GetLeftPart(UriPartial.Path));
            web.CoreWebView2.Navigate(url.AbsoluteUri);
            if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(20),ct))throw new IOException("Navigation failed.");
        }
        finally {web.NavigationCompleted-=Finish;}
        await Task.Delay(400,ct);
    }

    async Task<T> Extract<T>(string script,CancellationToken ct)
    {
        if(!Allowed(web.Source))throw new InvalidDataException();
        var json=await web.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(5),ct);
        return JsonSerializer.Deserialize<T>(json)??throw new InvalidDataException();
    }

    const string Gate="""
        (() => {
          const visible=e=>e.getClientRects().length && getComputedStyle(e).visibility!=='hidden';
          if([...document.querySelectorAll('input[type=password],input[autocomplete=one-time-code]')].some(visible))return true;
          const short=(document.body?.innerText||'').length<1400;
          return [...document.querySelectorAll('button,input[type=submit],[role=button]')].some(b=>
            visible(b) && (short||b.closest('dialog,[role=dialog],[aria-modal=true]')||/accept/i.test(b.innerText)) &&
            /^(accept( all)?( cookies)?|agree|i agree|log in|sign in|submit|confirm|continue to site)$/i.test((b.innerText||b.value||'').trim()));
        })()
        """;

    async Task Handoff(CancellationToken ct)
    {
        if(ShowPage==null)throw new InvalidOperationException();
        resume.ToolTip="Share the resulting page text with the local model. Do not resume on a sensitive page.";
        waiting=new(TaskCreationOptions.RunContinuationsAsynchronously);
        resume.Visibility=Visibility.Visible;
        web.IsEnabled=true;
        try
        {
            Activity?.Invoke("Waiting for you · Complete the step, then resume to share page text");
            Waiting?.Invoke(true);
            ShowPage();
            await waiting.Task.WaitAsync(ct);
            await Task.Delay(350,ct);
            if(await Extract<bool>(Gate,ct))throw new IOException("Input still required.");
        }
        finally
        {
            waiting=null;
            if(!closed.IsCancellationRequested)
            {
                web.IsEnabled=false;
                resume.Visibility=Visibility.Collapsed;
                Waiting?.Invoke(false);
            }
        }
    }

    const string Article="""
        (() => {
          const root=document.querySelector('article,main,[role=main]')||document.body;
          const blocks=[...root.querySelectorAll('h1,h2,h3,p,pre,li,tr,blockquote')].filter(e=>e.getClientRects().length&&!e.closest('nav,form,footer,aside,[contenteditable=true]'));
          let text='';
          for(const e of blocks){
            const t=e.innerText?.trim();if(!t)continue;
            text+=({H1:'# ',H2:'## ',H3:'### ',LI:'- ',BLOCKQUOTE:'> '}[e.tagName]||'')+t+'\n\n';
            if(text.length>16000)break;
          }
          return (text.length>80?text:root.innerText).slice(0,16000);
        })()
        """;

    const string Results="""
        (() => {
          const rows=[],seen=new Set();
          for(const a of document.querySelectorAll('a.result__a,a[data-testid=result-title-a],li.b_algo h2 a,.mw-search-result-heading a,a:has(> h3),a[data-testid="result-title"]')){
            try{
              const u=new URL(a.href), url=u.searchParams.get('uddg')||u.href;
              const title=a.innerText.trim(), parent=a.closest('.result,.b_algo,article,.mw-search-result')||a.parentElement.parentElement;
              if(!title||seen.has(url)||!url.startsWith('https://'))continue;
              seen.add(url);
              rows.push({Title:title.slice(0,240),Url:url,Snippet:parent.innerText.trim().slice(0,600)});
              if(rows.length===5)break;
            }catch{}
          }
          return rows;
        })()
        """;

    const string Images="""
        (() => [...document.querySelectorAll('a[href*="/wiki/File:"]')].filter(a=>a.querySelector('img'))
          .slice(0,5).map(a=>({Title:decodeURIComponent(a.href.split('/wiki/').pop()),Url:a.href,Snippet:a.querySelector('img').src})))()
        """;
    sealed record Hit(string Title,string Url,string Snippet);

    internal async Task<WebResult> Research(string tool,string value,CancellationToken cancel)
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,closed.Token);
        var ct=linked.Token;
        if(tool=="fetch_url")
        {
            await Visit(new Uri(value),ct);
            var input=await Extract<bool>(Gate,ct);
            if(input)await Handoff(ct);
            var text=await Extract<string>(Article,ct);
            var title=web.CoreWebView2.DocumentTitle;
            var source=input?web.Source.GetLeftPart(UriPartial.Path):web.Source.AbsoluteUri;
            return new($"# {title}\n{source}\n\n{text}",[new(title,source)]);
        }
        string q=Uri.EscapeDataString(value);
        bool images=tool=="image_search";
        string[] urls=images?
            ["https://commons.wikimedia.org/wiki/Special:MediaSearch?type=image&search="+q,
             "https://commons.wikimedia.org/w/index.php?title=Special:Search&ns6=1&search="+q]:
            ["https://html.duckduckgo.com/html/?q="+q,"https://www.google.com/search?q="+q,
             "https://en.wikipedia.org/w/index.php?title=Special:Search&fulltext=1&search="+q];
        Uri? gated=null;
        foreach(string url in urls)
        {
            try
            {
                await Visit(new Uri(url),ct);
                if(await Extract<bool>(Gate,ct)){gated??=new Uri(url);continue;}
                var hits=await Extract<Hit[]>(images?Images:Results,ct);
                if(hits.Length==0)
                {
                    await Task.Delay(800,ct);
                    hits=await Extract<Hit[]>(images?Images:Results,ct);
                }
                var valid=hits.Where(r=>Uri.TryCreate(r.Url,UriKind.Absolute,out var u)&&Allowed(u))
                    .DistinctBy(r=>r.Url).Take(5).ToArray();
                if(valid.Length>0)return new(JsonSerializer.Serialize(valid),valid.Select(h=>new WebSource(h.Title,h.Url)).ToArray());
            }
            catch(Exception e) when(e is IOException or TimeoutException or JsonException or InvalidDataException){ct.ThrowIfCancellationRequested();}
        }
        if(gated!=null)
        {
            await Visit(gated,ct);
            if(await Extract<bool>(Gate,ct))await Handoff(ct);
            var hits=await Extract<Hit[]>(images?Images:Results,ct);
            var valid=hits.Where(r=>Uri.TryCreate(r.Url,UriKind.Absolute,out var u)&&Allowed(u)).Take(5).ToArray();
            if(valid.Length>0)return new(JsonSerializer.Serialize(valid),valid.Select(h=>new WebSource(h.Title,h.Url)).ToArray());
        }
        return new("No readable results. Do not invent results.",[]);
    }
#if FLOW_TEST
    internal async Task PrepareTestPage(CancellationToken ct)
    {
        await Ready(ct);
        InstallTestPage();
    }
    internal void InstallTestPage()
    {
        var core=web.CoreWebView2;
        core.AddWebResourceRequestedFilter("https://fixture.invalid/*",CoreWebView2WebResourceContext.Document);
        core.WebResourceRequested+=(_,e)=>{
            if(new Uri(e.Request.Uri).Host!="fixture.invalid")return;
            var page=new Uri(e.Request.Uri).AbsolutePath.StartsWith("/read/")
                ?"<title>Fixture</title><p>Public fixture page</p>"
                :"<button onclick=\"document.body.innerHTML='<p>Accepted fixture</p>'\">Accept</button>";
            byte[] data=System.Text.Encoding.UTF8.GetBytes(page);
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(data),200,"OK","Content-Type: text/html");
        };
    }
    internal async Task TestResume()
    {
        if(waiting==null || web.Source.Host!="fixture.invalid")throw new Exception("No fixture handoff");
        await web.ExecuteScriptAsync("document.querySelector('button').click()");
        resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
#endif
    public void Dispose()
    {
        if(closed.IsCancellationRequested)return;
        Waiting=null;
        closed.Cancel();
        web.Dispose();
        closed.Dispose();
    }
}
