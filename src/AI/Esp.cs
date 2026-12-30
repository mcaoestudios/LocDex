using System.Net.Http;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    Button? settingsEsp,monitorEsp;
    TextBlock? espDescription,monitorEspHint;
    const string LiveEspHint="Applies to the next reply in your current Chat or Code thread. No restart needed.";
    static string RestartEspHint=>$"LocDex needs to restart {Basalt.Engine} and reload the model. You can continue in the same Chat or Code thread.";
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

    bool ProfileSwitch(EspState? state)=>state is {Enabled:null,ChangesRefusals:true} && Owned &&
        IsServerProfile(Profile.Config) && (state.Vector=="0" ||
        state.Vector=="project:8-33" && Profile.EspModels.Contains(state.Model));

    string ExternalEspHint(string model)=>IsServerProfile(Profile.Config)
        ? $"{ExternalRestartHint} Reselect {model} if needed."
        : $"Click Stop AI for {Basalt.Engine}. In Settings → Models, configure a compatible Qwen4 profile and click Start AI.";

    void SetEsp(EspState? state)
    {
        espState=state;
        bool managed=ProfileSwitch(state);
        bool? active=managed?state!.Vector=="project:8-33":state?.Enabled;
        string label=espSaving?"Saving…":active is bool on?on?"On":"Off":"Unavailable";
        string? externalHint=!Owned && state is {Enabled:null,ChangesRefusals:true}?ExternalEspHint(state.Model):null;
        string detail=managed?$"{state!.Model} · This projection can reduce safety refusals and change answer quality for all connected apps.":state switch {
            null=>"Connect to a backend and load a model to check ESP.",
            {Enabled:null,ChangesRefusals:true} when externalHint!=null=>$"This external server has no ESP switch. {externalHint}",
            {Enabled:null,ChangesRefusals:true} when !IsServerProfile(Profile.Config)=>"Stop AI and configure a compatible JSON profile in Settings → Models. Then click Start AI.",
            {Enabled:null,ChangesRefusals:true}=>"This profile has an existing projection or the engine did not report compatible control-vector support.",
            {Enabled:null}=>$"{Basalt.Engine} does not offer ESP for {state.Model}. Select a model configured for ESP.",
            {ChangesRefusals:true}=>$"Warning: this projection can reduce safety refusals and change answer quality. It affects all apps using {state.Model} on {Basalt.Engine}.",
            _=>$"Shared by all apps using {state.Model} on this {Basalt.Engine} server."
        };
        string timing=managed?RestartEspHint:LiveEspHint;
        if(active!=null)detail+=" "+timing;
        if(espDescription!=null)espDescription.Text=detail;
        if(monitorEspHint!=null){
            monitorEspHint.Text=active!=null?timing:externalHint??"";
            monitorEspHint.Visibility=monitorEspHint.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        }
        string help=managed?detail+"\n\nManual restart\n"+ManualRestartHint:
            externalHint!=null?detail+"\n\n"+ExternalStopHint:detail;
        foreach(var button in new[]{monitorEsp,settingsEsp}){
            if(button==null)continue;
            button.IsEnabled=!espSaving && active!=null;
            button.Content=!espSaving && active is bool enabled
                ? SwitchTrack(enabled,enabled?Paint("#28DA76"):Brushes.White)
                : label;
            EngineHint(button,$"ESP · {label}\n{help}");
            AutomationProperties.SetName(button,"ESP "+label);
        }
    }

    async Task ToggleEsp()
    {
        if(espSaving || stoppingEngine || espState is not {} before)return;
        if(ProfileSwitch(before)){await ChangeProfileEsp(before);return;}
        if(before.Enabled==null)return;
        if(before is {ChangesRefusals:true,Enabled:false} &&
            (!desktop.Confirm(this,$"This third-party projection can reduce safety refusals and change answer quality. It has no proven speed benefit here. Turn it on for {before.Model} in every app using {Basalt.Engine}?\n\n{LiveEspHint}","Enable shared ESP?") ||
             espState!=before))return;
        espSaving=true;
        RefreshEngineControls();
        espRevision++;
        SetEsp(before);
        var current=await Basalt.Esp(default,before,EspClient) ?? await Basalt.Esp(default,client:EspClient);
        espSaving=false;
        RefreshEngineControls();
        espRevision++;
        SetEsp(current);
        if(IsVisible && (current==null || current.Model!=before.Model || current.Enabled==null || current.Enabled==before.Enabled))
            desktop.Notice(this,current!=null && current.Model!=before.Model?
                "The active model changed. Review ESP for the new model.":
                "The backend could not confirm the ESP change. Check the loaded model and try again.","ESP");
    }

    async Task<EspProfile> PrepareEspProfile(EngineProfile p,string[] enabled,CancellationToken ct)
    {
        if(!IsServerProfile(p.Config) || new FileInfo(p.Config).Length>8*1024*1024)
            throw new InvalidDataException("Choose a compatible JSON server profile in Models.");
        var bytes=await File.ReadAllBytesAsync(p.Config,ct);
        if(Signature(p,bytes)!=p.Fingerprint)throw new InvalidDataException("Your server profile changed. Review it in Models first.");
        var file=EspProfile.VectorPath(Path.GetDirectoryName(storage)!);
        var generated=EspProfile.Build(Basalt.Engine,bytes,enabled,file);
        if(Basalt.Engine=="Basalt" && Version.TryParse(p.InstalledVersion,out var version))
            generated=MigrateBasaltVectors(generated,p.Config,version);
        return new EspProfile(p,generated,file);
    }

    async Task ChangeProfileEsp(EspState before)
    {
        if(connecting || installing || stoppingEngine || jobs.Count>0 || running!=null){
            desktop.Notice(this,"Wait until the engine is idle before changing ESP.","ESP");
            return;
        }
        var p=Profile;
        var owner=ownedEngine;
        bool enable=before.Vector=="0";
        string warning=enable?"LocDex will download the Qwen4 projection from cxfcxf/qwen4-35b-cvec on GitHub if needed (210 KB) and verify its SHA-256. This can reduce safety refusals and change answer quality. There is no proven speed benefit here.\n\n":"";
        if(!desktop.Confirm(this,$"{RestartEspHint}\n\n{warning}All clients will disconnect briefly and the live cache will clear. This setting applies to every app using {before.Model} when LocDex starts the server.\n\nRestart {Basalt.Engine} now?",$"Turn ESP {(enable?"on":"off")}?"))return;
        var prior=p.EspModels;
        string[] next=enable?prior.Append(before.Model).Distinct().ToArray():prior.Where(m=>m!=before.Model).ToArray();
        espSaving=true;
        RefreshEngineControls();
        espRevision++;
        SetEsp(before);
        bool restarted=false;
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            if(enable)await EspProfile.Fetch(Path.GetDirectoryName(storage)!,timeout.Token);
            if(next.Length!=0)using(await PrepareEspProfile(p,next,timeout.Token)){}
            if(await Basalt.Esp(timeout.Token)!=before || owner!=ownedEngine || !Owned || Profile!=p ||
               connecting || installing || closing || jobs.Count!=0 || running!=null)
                throw new InvalidDataException("The active model or server changed. Check Models and try again.");
            if(!await StopSelected(false,espRestart:true))return;
            restarted=true;
            p.EspModels=next;
            await Connect(load:before.Model,start:true);
            var live=await Basalt.Esp(default);
            if(!Owned || selected!=before.Model || live?.Model!=before.Model || live.Vector!=(enable?"project:8-33":"0"))
                throw new InvalidDataException($"The engine could not confirm ESP for {before.Model}. Check that this backend version supports Qwen4 control vectors.");
            if(!Save())throw new IOException("Could not save the ESP choice.");
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or
                                     InvalidOperationException or HttpRequestException or OperationCanceledException){
            string message=ex is HttpRequestException or OperationCanceledException?"The projection download or engine check failed. Check your connection and try again.":ex.Message;
            if(restarted){
                p.EspModels=prior;
                if(!Owned || await StopSelected(false,espRestart:true))await Connect(load:before.Model,start:true);
                message+=selected==before.Model && Owned?" The previous profile was restarted.":" Check the active server in Models.";
            }
            desktop.Notice(this,message,"ESP");
        }finally{
            var state=await Basalt.Esp(default);
            espSaving=false;
            RefreshEngineControls();
            espRevision++;
            SetEsp(state);
        }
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
                    int revision=espRevision,engineRevision=connectionRevision;
                    bool? online=null;
                    var state=await Basalt.Esp(ct,client:EspClient,availability:value=>online=value);
                    if(!ct.IsCancellationRequested && revision==espRevision && engineRevision==connectionRevision){
                        SetEsp(state);
                        ObserveEngine(online,engineRevision);
                    }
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
