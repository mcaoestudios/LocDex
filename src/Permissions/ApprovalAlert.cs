using System.Windows;
using System.Windows.Forms;

namespace LocDex;

public partial class Shell
{
    Action<bool>? showApprovalAlert;
    Window? pendingReview;

    void ConnectAlerts(NotifyIcon tray)
    {
        TaskTray(tray);
        tray.Click+=(_,_)=>OpenFromTray();
        tray.BalloonTipClicked+=(_,_)=>{
            OpenFromTray();
            if(pendingReview==null && alerted is {} job){alerted=null;VisitJob(job);}
        };
        showApprovalAlert=pending=>{
            tray.Text=pending?"LocDex · Approval needed":jobs.Count>0?$"LocDex · {jobs.Count} active":"LocDex";
            if(pending)
                tray.ShowBalloonTip(10000,"LocDex · Approval needed",
                    "A project action is waiting. Click to review it in LocDex.",ToolTipIcon.Info);
        };
    }

    void OpenFromTray()
    {
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        var target=pendingReview??this;
        if(target.WindowState==WindowState.Minimized)target.WindowState=WindowState.Normal;
        target.Activate();
    }

    internal bool ShowApproval(Window dialog,CancellationToken ct)
    {
        if(ct.IsCancellationRequested || pendingReview!=null)return false;
        var waiting=jobs.Values.FirstOrDefault(j=>j.Cancel.Token==ct);
        if(waiting!=null && chatWindows.TryGetValue(waiting.Chat,out var pop) && pop.IsVisible && pop.WindowState!=WindowState.Minimized)
            dialog.Owner=pop;
        // Windows can report the owner as active while minimisation is still in progress.
        bool alert=dialog.Owner.WindowState==WindowState.Minimized || !dialog.Owner.IsActive;
        if(dialog.Owner.WindowState==WindowState.Minimized)
        {
            dialog.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar=true;
        }
        string originalTitle=Title;
        pendingReview=dialog;
        alerted=null;
        if(waiting!=null){waiting.Status="Waiting for approval";StatusChanged();RefreshPopout(waiting.Chat);}
        using var registration=ct.Register(()=>Dispatcher.InvokeAsync(()=>{
            if(pendingReview==dialog && dialog.IsVisible)dialog.Close();
        }));
        try
        {
            if(alert)
            {
                Title="LocDex · Approval needed";
                dialog.Loaded+=(_,_)=>showApprovalAlert?.Invoke(true);
            }
            return dialog.ShowDialog()==true && !ct.IsCancellationRequested;
        }
        finally
        {
            pendingReview=null;
            if(waiting!=null){waiting.Status="Running";StatusChanged();RefreshPopout(waiting.Chat);}
            if(alert)
            {
                Title=originalTitle;
                showApprovalAlert?.Invoke(false);
            }
        }
    }
}
