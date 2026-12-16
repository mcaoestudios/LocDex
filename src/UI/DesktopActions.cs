using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace LocDex;

// Keep native dialogs and clipboard access at the desktop boundary.
internal class DesktopActions
{
    public virtual string[] PickFiles(Window owner, OpenFileDialog dialog) =>
        dialog.ShowDialog(owner)==true ? dialog.FileNames : [];
    public virtual string[] PickFolders(Window owner, OpenFolderDialog dialog) =>
        dialog.ShowDialog(owner)==true ? dialog.FolderNames : [];
    public virtual string? SaveAs(Window owner, SaveFileDialog dialog) =>
        dialog.ShowDialog(owner)==true ? dialog.FileName : null;
    public virtual bool Confirm(Window owner,string message,string title) =>
        Shell.ShowMessage(owner,message,title,confirm:true);
    public virtual ResearchDecision ApproveResearch(Window owner,string request,CancellationToken ct,bool askTabs)
    {
        var dialog=new Window {Owner=owner,Title="Allow web research?",Width=530,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};
        var body=new StackPanel();
        body.Children.Add(new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,12),
            Text="For this reply, the model can send search queries and read HTTPS pages across websites. Providers receive queries and websites receive page requests. This grants no access to PowerShell, files or desktop controls."});
        body.Children.Add(new TextBox {Text=request,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=135,Margin=new(0,0,0,16)});
        var tabs=new CheckBox {Content="Show follow-up pages in tabs",Foreground=System.Windows.Media.Brushes.White,Margin=new(0,0,0,16)};
        if(askTabs)body.Children.Add(tabs);
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var scope=ResearchScope.Deny;
        Button Choice(string label,ResearchScope value)
        {
            var button=new Button {Content=label,MinWidth=72,Margin=new(6,0,0,0)};
            button.Click+=(_,_)=>{scope=value;dialog.DialogResult=value!=ResearchScope.Deny;};
            buttons.Children.Add(button);
            return button;
        }
        var deny=Choice("Deny",ResearchScope.Deny);
        Choice("Allow once",ResearchScope.Once);
        Choice("Allow for this reply",ResearchScope.Reply).Background=System.Windows.Media.Brushes.DimGray;
        body.Children.Add(buttons);
        Shell.StyleDialog(dialog,body);
        dialog.Loaded+=(_,_)=>deny.Focus();
        return ((Shell)owner).ShowApproval(dialog,ct)?new(scope,tabs.IsChecked==true):new(ResearchScope.Deny);
    }
    public virtual bool Approve(Window owner,string request,CancellationToken ct=default,Action<bool>? remember=null,Action<bool>? computerScope=null)
    {
        bool computerTask=computerScope!=null;
        var dialog=new Window {Owner=owner,Title=computerTask?"Allow computer use for this task?":"Allow this project action?",Width=530,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};
        var body=new StackPanel();
        body.Children.Add(new TextBox {Text=request,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=300,Margin=new(0,10,0,18)});
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var deny=new Button {Content="Deny",MinWidth=80};
        var allow=new Button {Content=computerTask?"Allow for this task":"Allow once",Background=System.Windows.Media.Brushes.DimGray,MinWidth=100,Margin=new(10,0,0,0)};
        var keep=new CheckBox {Content="Remember my choice for this exact action in this chat",
            Foreground=System.Windows.Media.Brushes.White,Margin=new(0,0,0,18),IsChecked=remember!=null && !computerTask};
        if(computerTask){
            keep.Content="Include sensitive actions such as Send, Publish or Delete";
            body.Children.Add(keep);
        }
        if(remember!=null && !computerTask)
        {
            body.Children.Add(keep);
            void Labels()
            {
                allow.Content=keep.IsChecked==true?"Allow and remember":"Allow once";
                deny.Content=keep.IsChecked==true?"Deny and remember":"Deny";
            }
            keep.Checked+=(_,_)=>Labels();
            keep.Unchecked+=(_,_)=>Labels();
            Labels();
        }
        void Finish(bool approved)
        {
            if(computerTask){
                if(approved && !ct.IsCancellationRequested)computerScope!(keep.IsChecked==true);
            }else if(keep.IsChecked==true && !ct.IsCancellationRequested)remember?.Invoke(approved);
            dialog.DialogResult=approved;
        }
        deny.Click+=(_,_)=>Finish(false);
        allow.Click+=(_,_)=>Finish(true);
        buttons.Children.Add(deny);buttons.Children.Add(allow);
        body.Children.Add(buttons);
        Shell.StyleDialog(dialog,body);
        dialog.Loaded+=(_,_)=>deny.Focus();
        return ((Shell)owner).ShowApproval(dialog,ct);
    }
    public virtual void Notice(Window owner,string message,string title) => Shell.ShowMessage(owner,message,title);
    public virtual string[] ClipboardFiles() => Clipboard.ContainsFileDropList() ? Clipboard.GetFileDropList().Cast<string>().ToArray() : [];
    public virtual BitmapSource? ClipboardImage() => Clipboard.ContainsImage() ? Clipboard.GetImage() : null;
    public virtual void Copy(string text) => Clipboard.SetText(text);
    public virtual void OpenExplorer(Window owner,string folder)
    {
        if(!System.IO.Path.IsPathFullyQualified(folder) || !System.IO.Directory.Exists(folder))
        {Notice(owner,"The project folder is unavailable.","Open in Explorer");return;}
        try
        {
            var start=new System.Diagnostics.ProcessStartInfo(AppPaths.Child(AppPaths.Windows,"explorer.exe")){UseShellExecute=false};
            start.ArgumentList.Add(System.IO.Path.GetFullPath(folder));
            System.Diagnostics.Process.Start(start)?.Dispose();
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or System.IO.IOException){Notice(owner,ex.Message,"Open in Explorer");}
    }
    public virtual void OpenTerminal(Window owner,string folder)
    {
        string terminal;
        try{
            // wt.exe itself is a Windows app execution alias. Its parent must be a real directory.
            terminal=System.IO.Path.Combine(AppPaths.Child(AppPaths.Local,"Microsoft","WindowsApps"),"wt.exe");
        }catch(System.IO.IOException ex){Notice(owner,ex.Message,"Terminal");return;}
        if(!System.IO.Path.IsPathFullyQualified(folder) || !System.IO.Directory.Exists(folder) || folder.StartsWith(@"\\") || !System.IO.File.Exists(terminal))
        {
            Notice(owner,"Windows Terminal or the local project folder is unavailable.","Terminal");
            return;
        }
        try
        {
            var start=new System.Diagnostics.ProcessStartInfo(terminal){WorkingDirectory=folder,UseShellExecute=false};
            start.ArgumentList.Add("-d");
            start.ArgumentList.Add(".");
            System.Diagnostics.Process.Start(start)?.Dispose();
        }
        catch(System.ComponentModel.Win32Exception ex){Notice(owner,ex.Message,"Terminal");}
    }
    public virtual void Paste(TextBox box) => box.Paste();
}
