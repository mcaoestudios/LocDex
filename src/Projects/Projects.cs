using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LocDex;

public record ProjectInfo(string Name,List<string> Folders);

public partial class Shell
{
    readonly HashSet<string> collapsedProjects=[];
    internal static void StyleDialog(Window dialog,Panel body)
    {
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary {
            Source=new Uri("/LocDex;component/src/UI/DialogControls.xaml", UriKind.Relative)
        });
        dialog.FontFamily=new("Segoe UI");
        dialog.FontSize=14;
        dialog.WindowStyle=WindowStyle.None;
        dialog.AllowsTransparency=true;
        dialog.ShowInTaskbar=false;
        dialog.Background=Brushes.Transparent;
        dialog.Foreground=Brushes.White;
        dialog.Content=null;
        var panel=new DockPanel();
        var header=new DockPanel { Margin=new(22,16,16,0) };
        var close=new Button {Content="\uE711",Style=(Style)dialog.FindResource("Icon"),ToolTip="Close"};
        System.Windows.Automation.AutomationProperties.SetName(close,"Close");
        close.Click+=(_,_)=>dialog.Close();
        DockPanel.SetDock(close,Dock.Right);
        header.Children.Add(close);
        var title=new TextBlock {Text=dialog.Title,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold,FontSize=20,
            TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=dialog.Title};
        title.MouseLeftButtonDown+=(_,_)=>dialog.DragMove();
        header.Children.Add(title);
        DockPanel.SetDock(header,Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(body);
        body.Margin=new(22,10,22,22);
        dialog.Content=new Border {Background=Paint("#222222"),CornerRadius=new(20),BorderThickness=new(1),BorderBrush=Paint("#454545"),Child=panel};
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;dialog.Close();}};
    }
    void SetProjectHidden(string key,bool hidden)
    {
        Change(()=>{
            if(hidden) library.Hidden.Add(key);
            else library.Hidden.Remove(key);
        });
        if(hidden && !Current.General && Current.Folder==key) Start(!OrderedProjects.Any());

        UpdateNavigation();
        DrawTabs();
    }

    string NameOf(string key) => library.Details.TryGetValue(key,out var info) ? info.Name : new DirectoryInfo(key).Name;
    string Primary(string key) => library.Details.TryGetValue(key,out var info) ? info.Folders[0] : key;
    void Archive(Chat chat)
    {
        Change(()=>{chat.AllowWebForChat=false;chat.Archived=true;});
        if(chat==Current) NewCurrent();

        UpdateNavigation();
        DrawTabs();
    }
    void RenameChat(Chat chat)
    {
        var body=new StackPanel { Margin=new(18) };
        var field=new TextBox {Text=chat.Title,Background=Paint("#303030"),Padding=new(8),MaxLength=120};
        body.Children.Add(field);
        var dialog=new Window {Title="Rename chat",Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=390,SizeToContent=SizeToContent.Height,Background=Paint("#202020"),Content=body};
        var submit=new Button { Content="Save",Style=(Style)FindResource(typeof(Button)),IsDefault=true,Margin=new(0,10,0,0),
            HorizontalAlignment=HorizontalAlignment.Right,Background=Paint("#383838") };
        body.Children.Add(submit);
        submit.Click+=(_,_)=>{ if(!string.IsNullOrWhiteSpace(field.Text)) dialog.DialogResult=true; };
        dialog.Loaded+=(_,_)=>{field.Focus();field.SelectAll();};
        StyleDialog(dialog,body);
        if(dialog.ShowDialog()==true)
        {
            Change(()=>chat.CustomTitle=field.Text.Trim());
            RenderSummary();
        }
    }
    void ProjectMenu(object sender,RoutedEventArgs e) => ProjectDialog();
    bool StoreProject(string key,string name,List<string> folders)
    {
        var previous=library.Details.GetValueOrDefault(key);
        bool added=!library.Projects.Contains(key);
        if(added) library.Projects.Add(key);
        library.Details[key]=new(name,[..folders]);
        if(Save()) return true;
        if(added) library.Projects.Remove(key);
        if(previous==null) library.Details.Remove(key); else library.Details[key]=previous;
        return false;
    }
    void ProjectDialog(string? key=null,bool selectForCurrent=false,Action<string>? onCreate=null)
    {
        var folders=key==null?new List<string>():new List<string>(library.Details.GetValueOrDefault(key)?.Folders??[key]);
        var title=key==null?"Create project":"Edit project";
        var body=new StackPanel {Margin=new(24)};
        var dialog=new Window {Title=title,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Paint("#202020"),Foreground=Brushes.White,Width=510,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize,Content=body,FontSize=14};
        Button ActionButton(string label,Action click)
        {
            var button=new Button {Content=label,Style=(Style)FindResource(typeof(Button)),Margin=new(4,0,0,0),Padding=new(11,0,11,0)};
            button.Click+=(_,_)=>click();
            return button;
        }
        void Label(string label) => body.Children.Add(new TextBlock {Text=label,FontWeight=FontWeights.SemiBold,Margin=new(0,16,0,8)});
        StyleDialog(dialog,body);
        body.Children.Add(new TextBlock {Text="Local  ·  This computer",Foreground=Paint("#AAAAAA"),Margin=new(0,6,0,0)});
        Label("Project name");
        var name=new TextBox {Text=key==null?"":NameOf(key),Foreground=Brushes.White,CaretBrush=Brushes.White,
            Background=Paint("#2C2C2C"),Padding=new(10,8,10,8),BorderThickness=new(0),MaxLength=100};
        body.Children.Add(name);
        Label("Source folders");
        var sources=new StackPanel();
        body.Children.Add(new ScrollViewer {Content=sources,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=175});
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,Margin=new(0,16,0,0)};
        body.Children.Add(buttons);
        var footer=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,22,0,0)};
        body.Children.Add(footer);
        footer.Children.Add(ActionButton("Cancel",dialog.Close));
        var submit=ActionButton(key==null?"Create project":"Save",()=>{
            if(folders.Any(path=>!Directory.Exists(path))) {desktop.Notice(dialog,"Choose accessible source folders.",title);return;}
            var id=key??"project-"+Guid.NewGuid().ToString("N");
            if(!StoreProject(id,name.Text.Trim(),folders)) return;
            dialog.DialogResult=true;
            if(key==null && onCreate!=null){RefreshHistory();onCreate(id);}
            else if(key==null && selectForCurrent) ChangeProject(id);
            else if(key==null) New(id);
            else {RefreshHistory(); UpdateMode(); Folder.ToolTip=Current.General?null:Primary(Current.Folder);}
        });
        submit.Background=Paint("#F0F0F0");
        submit.Foreground=Paint("#161616");
        submit.MouseEnter+=(_,_)=>submit.Foreground=Brushes.White;
        submit.MouseLeave+=(_,_)=>submit.Foreground=Paint("#161616");
        submit.IsDefault=true;
        footer.Children.Add(submit);
        void Validate() => submit.IsEnabled=folders.Count>0 && !string.IsNullOrWhiteSpace(name.Text);
        void Draw()
        {
            sources.Children.Clear();
            if(folders.Count==0) sources.Children.Add(new TextBlock {Text="Add a folder on this computer to get started.",Foreground=Paint("#AAAAAA")});
            foreach(var path in folders)
            {
                var row=new DockPanel {Margin=new(0,3,0,3)};
                var remove=ActionButton("×",()=>{folders.Remove(path);Draw();});
                remove.ToolTip="Remove folder from project";
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                var primary=ActionButton(path==folders[0]?"Primary":"Make primary",()=>{folders.Remove(path);folders.Insert(0,path);Draw();});
                primary.IsEnabled=path!=folders[0];
                DockPanel.SetDock(primary,Dock.Right);
                row.Children.Add(primary);
                row.Children.Add(new TextBlock {Text=path,ToolTip=path,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
                sources.Children.Add(row);
            }
            Validate();
        }
        var add=ActionButton("+  Add folder",()=>{
            var picker=new OpenFolderDialog {Title="Choose source folders",Multiselect=true};
            var selected=desktop.PickFolders(dialog,picker);
            if(selected.Length==0) return;
            foreach(var path in selected)
                if(!folders.Contains(path,StringComparer.OrdinalIgnoreCase)) folders.Add(path);
            if(string.IsNullOrWhiteSpace(name.Text)) name.Text=new DirectoryInfo(folders[0]).Name;
            Draw();
        });
        add.Background=Paint("#303030");
        buttons.Children.Add(add);
        name.TextChanged+=(_,_)=>Validate();
        dialog.Loaded+=(_,_)=>name.Focus();

        Draw();
        dialog.ShowDialog();
    }
}
