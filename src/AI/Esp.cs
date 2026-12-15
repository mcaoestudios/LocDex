using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    Button? settingsEsp,monitorEsp;
    EspState? espState;
    bool espSaving;
    int espRevision;
    CancellationTokenSource? espPolling;
#if FLOW_TEST
    HttpClient? testEsp;
    HttpClient? EspClient=>testEsp;
#else
    static HttpClient? EspClient=>null;
#endif

    Button EspButton()
    {
        var button=new Button{IsEnabled=false,Content="Checking…",Background=Brushes.Transparent,
            Padding=new(4,0,4,0),MinWidth=44,FontSize=12};
        ToolTipService.SetShowOnDisabled(button,true);
        button.Click+=async (_,_)=>await ToggleEsp();
        return button;
    }

    void SetEsp(EspState? state)
    {
        espState=state;
        foreach(var button in new[]{monitorEsp,settingsEsp}){
            if(button==null)continue;
            string label=espSaving?"Saving…":state==null?"Unavailable":state.Enabled?"On":"Off";
            button.IsEnabled=!espSaving && state!=null;
            button.Content=button.IsEnabled
                ? SwitchTrack(state!.Enabled,state.Enabled?Paint("#28DA76"):Brushes.White)
                : label;
            button.ToolTip=state==null?"Connect to a backend and load a model that supports ESP.":
                $"ESP · {label} · {state.Model}\nShared by all apps using this {Basalt.Engine} server.";
            AutomationProperties.SetName(button,"ESP "+label);
        }
    }

    async Task ToggleEsp()
    {
        if(espSaving || espState is not {} before)return;
        espSaving=true;
        espRevision++;
        SetEsp(before);
        var current=await Basalt.Esp(default,before,EspClient) ?? await Basalt.Esp(default,client:EspClient);
        espSaving=false;
        espRevision++;
        SetEsp(current);
        if(IsVisible && (current==null || current.Model!=before.Model || current.Enabled==before.Enabled))
            desktop.Notice(this,current!=null && current.Model!=before.Model?
                "The active model changed. Review ESP for the new model.":
                "The backend could not confirm the ESP change. Check the loaded model and try again.","ESP");
    }

    // The side panel already reads /health. Only the Models page needs its own refresh.
    void UpdateEspPolling()
    {
        if(settingsEsp?.IsVisible!=true || !Preferences.IsVisible || WindowState==WindowState.Minimized){
            espPolling?.Cancel();
            espPolling=null;
            return;
        }
        if(espPolling!=null)return;
        espPolling=new();
        _=PollEsp(espPolling);
    }

    async Task PollEsp(CancellationTokenSource session)
    {
        var ct=session.Token;
        try{
            if(!espSaving)SetEsp(null);
            while(!ct.IsCancellationRequested){
                if(!espSaving){
                    int revision=espRevision;
                    var state=await Basalt.Esp(ct,client:EspClient);
                    if(!ct.IsCancellationRequested && revision==espRevision)SetEsp(state);
                }
                await Task.Delay(3000,ct);
            }
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        finally{
            if(espPolling==session)espPolling=null;
            session.Dispose();
        }
    }
}
