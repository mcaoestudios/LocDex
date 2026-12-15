using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{
    static readonly string[] DefaultTools=["Side chat","Terminal","Page","Files"];
    static readonly (string title,string icon)[] Tools=[
        ("Side chat","\uE8BD"),("Terminal","\uE756"),("Page","\uE8A5"),("Files","\uE8B7"),
        ("Open file…","\uE8E5"),("Conversation","\uE8BD"),("Summary","\uE9D9"),("Keyboard shortcuts","\uE765")];

    void Launch(ContentPage page,string name)
    {
        switch(name)
        {
            case "Open file…":
                if(!FilesAllowed()) return;
                var picker=new OpenFileDialog {Title="Open in tab"};
                if(!Current.General && Directory.Exists(Primary(Current.Folder)))picker.InitialDirectory=Primary(Current.Folder);
                if(desktop.PickFiles(this,picker).FirstOrDefault() is string file)PreviewFile(file);
                return;
            case "Conversation": OpenContent(name,Current.Turns.Count==0?"No saved messages yet":Transcript(Current));return;
            case "Summary": OpenContent(name,Digest(Current));return;
            case "Keyboard shortcuts":Page(name);return;
            case "Files": if(!FilesAllowed())return;break;
        }
        page.Filter="";
        page.Title=page.Tool=name;
        DrawTabs();
    }

    FrameworkElement TabLauncher(ContentPage page)
    {
        var panel=new StackPanel {Margin=new(20,12,20,12),MaxWidth=500,VerticalAlignment=VerticalAlignment.Center};
        var search=new DockPanel {Margin=new(17,0,14,0)};
        search.Children.Add(new TextBlock {Text="\uE721",FontFamily=new("Segoe Fluent Icons"),FontSize=15,Foreground=Paint("#B8B8B8"),VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,9,0)});
        var query=new TextBox {Text=page.Filter,VerticalContentAlignment=VerticalAlignment.Center};
        var hint=new TextBlock {Text="Search files or enter a URL",Foreground=Paint("#ADADAD"),IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Center,Margin=new(2,0,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
        var field=new Grid();
        field.Children.Add(query);field.Children.Add(hint);search.Children.Add(field);
        panel.Children.Add(new Border {CornerRadius=new(28),Background=Paint("#353535"),Height=54,Child=search});
        var rows=new StackPanel {Margin=new(0,32,0,0)};
        panel.Children.Add(rows);
        void Refresh()
        {
            page.Filter=query.Text;
            string term=query.Text.Trim();
            bool searching=query.Text.Length>0;
            hint.Visibility=searching?Visibility.Collapsed:Visibility.Visible;
            rows.Children.Clear();
            void SaveTools(){Save();Refresh();}
            var tools=Tools.Where(t=>library.AllowFiles || t.title is not ("Files" or "Open file…")).ToList();
            if(!searching)
            {
                var header=new DockPanel {Margin=new(0,0,0,10)};
                var more=new Button {Style=(Style)FindResource("Icon"),Content="\uE712",ToolTip="More tools and shortcut options",Foreground=Paint("#B8B8B8")};
                more.Click+=(_,_)=>{
                    var items=new List<(string,Action?)>();
                    foreach(var (title,_) in tools.Where(t=>!library.TabShortcuts.Contains(t.title)))
                        items.Add((title,()=>Launch(page,title)));
                    items.Add(("-",null));
                    items.Add(("Customize",()=>{page.Customizing=true;Refresh();}));
                    items.Add(("Reset to default",()=>{library.TabShortcuts=[..DefaultTools];SaveTools();}));
                    Popup(more,items);
                };
                var done=new Button {Content="Done"};
                done.Click+=(_,_)=>{page.Customizing=false;Refresh();};
                Button action=page.Customizing?done:more;
                DockPanel.SetDock(action,Dock.Right);header.Children.Add(action);
                header.Children.Add(new TextBlock {Text=page.Customizing?"Shortcuts":"Open",FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
                rows.Children.Add(header);
            }
            if(page.Customizing && !searching)
            {
                foreach(var (name,_) in tools.OrderBy(t=>library.TabShortcuts.Contains(t.title)?library.TabShortcuts.IndexOf(t.title):99))
                {
                    bool pinned=library.TabShortcuts.Contains(name);
                    var line=new DockPanel();
                    if(pinned && library.TabShortcuts.IndexOf(name)>0)
                    {
                        var up=new Button {Style=(Style)FindResource("Icon"),Content="\uE74A",ToolTip="Move "+name+" up"};
                        up.Click+=(_,_)=>{int i=library.TabShortcuts.IndexOf(name);library.TabShortcuts.RemoveAt(i);library.TabShortcuts.Insert(i-1,name);SaveTools();};
                        DockPanel.SetDock(up,Dock.Right);line.Children.Add(up);
                    }
                    line.Children.Add(Row(pinned?"\uE73E":"\uE710",name,()=>{
                        if(!library.TabShortcuts.Remove(name))library.TabShortcuts.Add(name);
                        SaveTools();
                    },(pinned?"Unpin ":"Pin ")+name));
                    rows.Children.Add(line);
                }
                rows.Children.Add(Row("\uE72C","Reset to default",()=>{library.TabShortcuts=[..DefaultTools];SaveTools();}));
                return;
            }
            if(searching && Uri.TryCreate(term,UriKind.Absolute,out var url) && url.Scheme is "http" or "https")
            {
                if(ResearchView.Allowed(url))rows.Children.Add(Row("\uE774","Open "+url.Host,()=>OpenWebsite(url,page)));
                else rows.Children.Add(new TextBlock {Text="Enter a public HTTPS address."});
                return;
            }
            var grid=new UniformGrid {Columns=2,Margin=new(-4,0,-4,0)};
            if(!searching) rows.Children.Add(grid);
            foreach(var (name,icon) in tools.OrderBy(t=>library.TabShortcuts.IndexOf(t.title)))
            {
                if(searching)
                {
                    if(name.Contains(term,StringComparison.OrdinalIgnoreCase))
                        rows.Children.Add(Row(icon,name,()=>Launch(page,name)));
                    continue;
                }
                if(!library.TabShortcuts.Contains(name)) continue;
                var card=new Grid();
                string shape=name switch {
                    "Side chat"=>"M8,1 C-2,1 -2,14 8,14 H10 L14,15 L13,12 C18,8 15,1 8,1 M5,7.5 H11 M8,4.5 V10.5",
                    "Terminal"=>"M3,1 H13 Q16,1 16,4 V12 Q16,15 13,15 H3 Q0,15 0,12 V4 Q0,1 3,1 Z M4,5 L7,8 L4,11 M8,11 H12",
                    "Page"=>"M4,0 H11 Q14,0 14,3 V13 Q14,16 11,16 H4 Q1,16 1,13 V3 Q1,0 4,0 Z M5,5 H10 M5,9 H8",
                    "Files"=>"M2,4 H6 L8,6 H13 Q15,6 15,8 V14 Q15,16 13,16 H2 Q0,16 0,14 V6 Q0,4 2,4 Z M4,2 Q4,0 6,0 H10 L12,2 H16 Q18,2 18,4 V10 Q18,12 16,12",
                    _=>""
                };
                if(shape.Length>0)card.Children.Add(new System.Windows.Shapes.Path {Data=Geometry.Parse(shape),Stroke=Brushes.White,
                    StrokeThickness=1.2,StrokeLineJoin=PenLineJoin.Round,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top});
                else card.Children.Add(new TextBlock {Text=icon,FontFamily=new("Segoe Fluent Icons"),FontSize=16,VerticalAlignment=VerticalAlignment.Top});
                card.Children.Add(new TextBlock {Text=name,VerticalAlignment=VerticalAlignment.Bottom,TextTrimming=TextTrimming.CharacterEllipsis});
                var button=new Button {Content=card,ToolTip=name,Height=96,Margin=new(4),Padding=new(17,21,12,16),
                    HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,
                    Background=Paint("#242424"),Style=(Style)FindResource("ToolCard")};
                button.Click+=(_,_)=>Launch(page,name);
                button.MouseRightButtonUp+=(_,e)=>{e.Handled=true;Popup(button,[("Unpin "+name,()=>{library.TabShortcuts.Remove(name);SaveTools();})]);};
                grid.Children.Add(button);
            }
            bool suggested=false;
            void Suggest(string icon,string title,Action action)
            {
                if(!title.Contains(term,StringComparison.OrdinalIgnoreCase))return;
                if(!suggested&&!searching)rows.Children.Add(new TextBlock {Text="Suggested",Margin=new(4,18,0,6),FontWeight=FontWeights.SemiBold});
                suggested=true;
                rows.Children.Add(Row(icon,title,action));
            }
            foreach(var output in Current.Activity.Outputs) Suggest("\uE8A5",output.Title,()=>OpenContent(output.Title,output.Content));
            foreach(var t in Current.Turns.Where(t=>Guid.TryParseExact(t.AttachmentId,"N",out _)))
                foreach(var f in t.Files.Where(f=>Path.GetFileName(f)==f && !f.Contains(':')))
                    Suggest("\uE723",f,()=>{
                        try{PreviewFile(AppPaths.Attachment(FileRoot,t.AttachmentId,f));}
                        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){desktop.Notice(this,"Attachment unavailable.","Preview");}
                    });
            if(searching && library.AllowFiles && !Current.General && term.Length>=2)
                foreach(var path in ProjectFiles(Primary(Current.Folder),term))
                    Suggest("\uE8A5",Path.GetFileName(path),()=>PreviewFile(path));
            if(rows.Children.Count==0) rows.Children.Add(new TextBlock { Text="No matches",Margin=new(8) });
        }
        query.TextChanged+=(_,_)=>Refresh();
        query.KeyDown+=(_,e)=>{if(e.Key==Key.Enter && rows.Children.OfType<Button>().FirstOrDefault() is { } b)
            {e.Handled=true;b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
        Refresh();
        var stage=new Grid(); stage.Children.Add(panel);
        var scroll=new ScrollViewer {Content=stage,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        scroll.SizeChanged+=(_,_)=>stage.MinHeight=Math.Max(0,scroll.ActualHeight*.73);
        return scroll;
    }
    static string[] ProjectFiles(string root,string term)
    {
        try
        {
            if(root.StartsWith(@"\\") || !Directory.Exists(root))return [];
            return Directory.EnumerateFiles(root,"*",new EnumerationOptions{IgnoreInaccessible=true})
                .Take(500).Where(f=>Path.GetFileName(f).Contains(term,StringComparison.OrdinalIgnoreCase)).Take(12).ToArray();
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return [];}
    }
}
