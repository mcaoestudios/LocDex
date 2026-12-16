using System.Windows;
using System.Windows.Controls;

namespace LocDex;

public partial class Shell
{
    ResearchView? research;
    Chat? researchChat;
    int visits;
    ContentPage? researchPage;
    ContentPage? beforeResearch;
    bool openedPane;

    void FinishBrowsing()
    {
        if(researchChat==null || Current!=researchChat)return;
        Active(researchChat.Turns)?.FinishResearch?.Invoke();
        EndResearch();
    }

    void ResearchWaiting(Chat chat,bool waiting)
    {
        if(Active(chat.Turns) is not {} job || job.Stopped)return;
        job.Status=waiting?"Waiting for website":"Running";
        job.Work?.Website(waiting,ShowResearch,FinishBrowsing);
        StatusChanged();
    }

    void ShowResearch()
    {
        if(research==null || !ReferenceEquals(Current,researchChat))throw new InvalidOperationException();
        if(researchPage==null)
        {
            openedPane=!Pane.Visible;
            beforeResearch=Pane.Items.ElementAtOrDefault(Pane.Index);
            Root.Children.Remove(research);
            research.Visibility=Visibility.Visible;
            researchPage=new ContentPage {Title="Web research",Tool="Browser",Browser=research};
            Pane.Items.Add(researchPage);
        }
        Pane.Index=Pane.Items.IndexOf(researchPage);
        Pane.Visible=true;
        DrawTabs();
    }

    void EndResearch()
    {
        if(research==null)return;
        if(researchChat!=null && research.IsWaiting)ResearchWaiting(researchChat,false);
        if(researchChat!=null && panes.TryGetValue(researchChat,out var state) && researchPage!=null)
        {
            var selected=state.Items.ElementAtOrDefault(state.Index);
            state.Items.Remove(researchPage);
            if(selected==researchPage)
            {
                selected=beforeResearch;
                if(openedPane)state.Visible=false;
            }
            state.Index=selected==null?0:Math.Max(0,state.Items.IndexOf(selected));
            if(state.Items.Count==0)state.Visible=false;
        }
        Root.Children.Remove(research);
        if(TabPage.Content==research)TabPage.Content=null;
        research.Dispose();
        research=null;researchChat=null;researchPage=null;beforeResearch=null;visits=0;
        if(position>=0)DrawTabs();
    }

    async Task<WebResult> Browse(Chat chat,string tool,string value,CancellationToken ct,bool? showTabs=null)
    {
        ct.ThrowIfCancellationRequested();
        if(!ReferenceEquals(chat,Current) || !library.AllowResearchRequests)throw new InvalidOperationException();
        if(research!=null && researchChat!=chat)throw new InvalidOperationException("Another chat is using the research browser.");
        if(research==null)
        {
            if(!RuntimeChecks.HasBrowser()){
                desktop.Notice(this,RuntimeChecks.BrowserHelp,"Web research unavailable");
                throw new InvalidOperationException(RuntimeChecks.BrowserHelp);
            }
            researchChat=chat;
            research=new ResearchView {Visibility=Visibility.Hidden,ShowPage=ShowResearch,
                Waiting=waiting=>ResearchWaiting(chat,waiting),
                Activity=message=>Active(chat.Turns)?.Work?.Activity(message)};
            Root.Children.Add(research);
        }
        if(++visits==2 && researchPage==null && (library.LongResearch=="Show tabs" ||
            library.LongResearch=="Ask" && (showTabs??AskResearchView())))
            ShowResearch();
        ct.ThrowIfCancellationRequested();
        Active(chat.Turns)?.Work?.Activity(tool+" · "+value);
        var result=await research.Research(tool,value,ct);
        if(!ReferenceEquals(chat,Current) || !library.AllowResearchRequests)throw new InvalidOperationException();
        return result;
    }

    bool AskResearchView()=>ShowMessage(this,
        "LocDex is checking another page. Where would you like to follow this research? You can open Show tabs at any time.",
        "Longer research",true,"Show tabs","Background");

    void OpenWebsite(Uri url,ContentPage? existing=null)
    {
        if(!ResearchView.Allowed(url))return;
        var page=existing??new ContentPage();
        if(existing==null)Pane.Items.Add(page);
        page.Title=url.Host;
        page.Tool="Browser";
        page.Address=url;
        Pane.Index=Pane.Items.IndexOf(page);
        Pane.Visible=true;
        DrawTabs();
    }
}
