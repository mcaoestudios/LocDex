using System.Diagnostics;

namespace LocDex;

public partial class Shell
{
    long sessionTokens;
    int complete,failed,todayOk,todayFailed;
    DateTime totalsDay=DateTime.Today;
    void CheckDay(){
        if(totalsDay==DateTime.Today)return;
        totalsDay=DateTime.Today;
        todayOk=todayFailed=0;
    }
    void CountSessionJob(Job job){
        CheckDay();
        if(job.Status=="Completed"){
            complete++;todayOk++;
            if(job.Agents.Count==0 && job.Turns.LastOrDefault()?.Stats is {} stats)
                sessionTokens+=(long)stats.Prompt+stats.Generated;
        }else if(job.Status is "Failed" or "Timed out" or "Save failed"){failed++;todayFailed++;}
    }
    void SessionMetrics(Dictionary<string,string> values){
        CheckDay();
        values["tokens"]=sessionTokens.ToString("N0");
        values["history1"]=complete.ToString("N0");
        values["history2"]=failed.ToString("N0");
        values["today1"]=todayOk.ToString("N0");
        values["today2"]=todayFailed.ToString("N0");
        values["runner"]=jobs.Count.ToString();
        values["agents"]=jobs.Values.Sum(j=>j.Agents.Count(a=>a.Status=="Working")).ToString();
        using var process=Process.GetCurrentProcess();
        values["workingSet"]=$"{process.WorkingSet64/1048576d:N1} MiB";
        values["stamp"]="LocDex session · "+DateTime.Now.ToString("T")+" · Unavailable readings shown as —";
    }
}

