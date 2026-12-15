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
        bool alert=WindowState==WindowState.Minimized || !IsActive;
        if(WindowState==WindowState.Minimized)
        {
            dialog.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar=true;
        }
        string originalTitle=Title;
        pendingReview=dialog;
        alerted=null;
        var waiting=jobs.Values.FirstOrDefault(j=>j.Cancel.Token==ct);
        if(waiting!=null){waiting.Status="Waiting for approval";StatusChanged();}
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
            if(waiting!=null){waiting.Status="Running";StatusChanged();}
            if(alert)
            {
                Title=originalTitle;
                showApprovalAlert?.Invoke(false);
            }
        }
    }
}
