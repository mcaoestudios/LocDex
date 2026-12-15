using System.IO;
using System.Net.Http;
namespace LocDex;

public partial class Shell
{
    int connectionRevision;
    DateTime nextRestart;
    bool diagnosing;

    // Never replay a conversation or a tool call. Only reconnect to the selected service.
    async Task RecoverConnection(bool exited){
        if(closing || !useBasalt || stoppingEngine || connecting)return;
        var profile=Profile;
        int revision=++connectionRevision;
        selected=null;models=[];queuedModel=null;
        runningEngines.Remove(Basalt.Engine);
        connection=Basalt.Engine+" disconnected. Waiting to reconnect…";
        DisplayModel();
        bool launch=exited && profile.Auto && profile.Restart && profile.Program!="" && DateTime.UtcNow>=nextRestart;
        foreach(int delay in new[]{2,5,15}){
            await Task.Delay(TimeSpan.FromSeconds(delay));
            if(closing || revision!=connectionRevision || connecting || stoppingEngine || installing)return;
            if(jobs.Count!=0)continue;
            if(launch && ReferenceEquals(profile,Profile) && profile.Auto && profile.Restart && !Owned){
                nextRestart=DateTime.UtcNow.AddMinutes(5);
                await Connect(start:true);
                return;
            }
            await Connect(recovery:true);
            if(selected!=null || (runningEngines.ContainsKey(Basalt.Engine) && !serverLoading))return;
        }
        if(revision==connectionRevision && selected==null && !runningEngines.ContainsKey(Basalt.Engine) && !closing){
            connection=Basalt.Engine+" disconnected. Refresh models or check the connection in Settings → Models.";
            DisplayModel();
        }
    }

    internal static async Task<string> BackendReport(CancellationToken ct){
        var health=await Basalt.Health(ct);
        var ids=await Basalt.Models(ct);
        string state=health.Loading?"Loading":!health.Loaded?"No model loaded":ids.Contains(health.Name)?health.Name:"Loaded model is missing from the server list";
        static string Support(bool? value)=>value switch{true=>"Supported",false=>"Unsupported",_=>"Not reported"};
        string features=health.Loaded?$"\nContext · {(health.Context>0?health.Context.ToString("N0"):"Unknown")}\nVision · {(health.Images?"Supported":"Not advertised")}\nTool calling · {Support(health.Tools)}\nReasoning · {Support(health.Reasoning)}":"";
        return $"Server ready · Models · {ids.Length}\n{state}{features}";
    }
    async Task DiagnoseEngine(){
        if(diagnosing)return;
        diagnosing=true;
        string endpoint=Basalt.Endpoint,name=Basalt.Engine;
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(6));
        string detail;
        try{detail=await BackendReport(limit.Token);}
        catch(HttpRequestException ex) when(ex.StatusCode==null){detail="No response. Start the server and match its local port in Models.";}
        catch(Exception ex){detail=Error(ex)+" Check the service and its /health and /v1/models endpoints.";}
        finally{diagnosing=false;}
        if(!closing && endpoint==Basalt.Endpoint && name==Basalt.Engine)
            desktop.Notice(this,name+" · "+endpoint+"\n"+detail+"\n\nLauncher · "+(ProgramFor(name)??"Not detected"),"Connection check");
    }
}
