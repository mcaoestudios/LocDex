using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace LocDex;

public partial class Shell
{
    ContextMenu? sidebarMenu;

    void WireContext(FrameworkElement row,Func<ContextMenu> create)
    {
        void Show(PlacementMode mode)
        {
            if(sidebarMenu!=null)sidebarMenu.IsOpen=false;
            Dismiss();
            var menu=create();
            menu.PlacementTarget=row;
            menu.Placement=mode;
            sidebarMenu=menu;
            menu.Closed+=(_,_)=>{if(sidebarMenu==menu)sidebarMenu=null;};
            menu.IsOpen=true;
        }
        row.PreviewMouseRightButtonUp+=(_,e)=>{e.Handled=true;Show(PlacementMode.MousePoint);};
        row.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Apps || (e.Key==Key.F10 && Keyboard.Modifiers==ModifierKeys.Shift))
            {e.Handled=true;Show(PlacementMode.Bottom);}
        };
    }

    Button QuickAction(string glyph,string label,Action action)
    {
        var b=new Button {Content=glyph,ToolTip=label,Style=(Style)FindResource("Icon"),
            FontSize=13,Opacity=.8,Width=25,Height=26};
        b.Click+=(_,_)=>action();
        return b;
    }

    void SectionHeading(string? name,bool nested)
    {
        if(string.IsNullOrEmpty(name))return;
        History.Children.Add(new TextBlock {Text=name,FontWeight=FontWeights.SemiBold,
            Margin=new(nested?35:10,12,6,5),FontSize=12,Foreground=Paint("#AAA"),TextTrimming=TextTrimming.CharacterEllipsis});
    }

    ContextMenu NewSidebarMenu()
    {
        var menu=new ContextMenu {Style=(Style)FindResource("SidebarMenu")};
        menu.PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.None || e.Key<Key.A || e.Key>Key.Z)return;
            var entry=menu.Items.OfType<MenuItem>().FirstOrDefault(i=>i.InputGestureText==e.Key.ToString());
            if(entry==null || !entry.IsEnabled)return;
            e.Handled=true;
            entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,entry));
        };
        return menu;
    }

    static FrameworkElement MenuIcon(string glyph)
    {
        string? path=glyph switch {
            "\uE8CE"=>"M2 4 H5 C10 4 9 14 15 14 H18 M14 10 L18 14 14 18 M2 15 H5 C10 15 9 5 15 5 H18 M14 1 L18 5 14 9",
            "\uE72D"=>"M10 12 V1 M5 6 L10 1 15 6 M2 10 V16 Q2 19 5 19 H15 Q18 19 18 16 V10",
            "\uE7B3"=>"M1 10 Q10 -4 19 10 Q10 24 1 10 Z M13.5 10 A3.5 3.5 0 1 1 6.5 10 A3.5 3.5 0 1 1 13.5 10 Z",
            "\uE8A7"=>"M19 9 V6 Q19 2 15 2 H5 Q1 2 1 6 V13 Q1 17 5 17 H10 M16 12 V20 M12 16 H20 M6 6 H6.4 M10 6 H10.4 M14 6 H14.4",
            "\uE8DA"=>"M1 16 V5 Q1 2 4 2 H8 L10 5 H16 Q19 5 19 8 H6 Q4 8 3 11 L1 16 Q1 18 4 18 H15 Q17 18 18 15 L20 9",
            _=>null
        };
        if(path==null)return new TextBlock {Text=glyph,FontFamily=new("Segoe Fluent Icons"),FontSize=15};
        return new System.Windows.Shapes.Path {Data=System.Windows.Media.Geometry.Parse(path),
            Stroke=Paint("#F5F5F5"),Width=15,Height=15,Stretch=System.Windows.Media.Stretch.Uniform,
            StrokeThickness=1.2,StrokeStartLineCap=System.Windows.Media.PenLineCap.Round,
            StrokeEndLineCap=System.Windows.Media.PenLineCap.Round,StrokeLineJoin=System.Windows.Media.PenLineJoin.Round};
    }

    MenuItem Entry(ItemsControl parent,string glyph,string label,Action? run=null,string key="")
    {
        var item=new MenuItem {Header=label,Icon=MenuIcon(glyph),InputGestureText=key,Style=(Style)FindResource("SidebarAction")};
        parent.Items.Add(item);
        if(run!=null)item.Click+=(_,e)=>{
            e.Handled=true;
            if(sidebarMenu!=null)sidebarMenu.IsOpen=false;
            run();
        };
        return item;
    }

    void Rule(ContextMenu menu)=>menu.Items.Add(new Separator {Style=(Style)FindResource("SidebarSeparator")});

    ContextMenu ChatMenuFor(Chat chat)
    {
        var menu=NewSidebarMenu();
        Entry(menu,"\uE70F","Rename",()=>RenameChat(chat),"R");
        Entry(menu,chat.Pinned?"\uE77A":"\uE718",chat.Pinned?"Unpin":"Pin",()=>Change(()=>chat.Pinned=!chat.Pinned),"P");
        Entry(menu,"\uE7B3",chat.Unread?"Mark as read":"Mark as unread",()=>Change(()=>chat.Unread=!chat.Unread),"U");
        Entry(menu,"\uE8A7","Open in new window",()=>OpenChatWindow(chat),"W");
        var move=Entry(menu,"\uE8DE","Move to project");
        foreach(string folder in OrderedProjects.Where(f=>f!=chat.Folder))
            Entry(move,"\uE8B7",NameOf(folder),()=>MoveChat(chat,folder));
        Entry(move,"\uE710","New project…",()=>ProjectDialog(onCreate:key=>MoveChat(chat,key)));
        AddSections(menu,chat.Section,name=>chat.Section=name);
        Rule(menu);
        var branch=Entry(menu,"\uE8CE","Branch chat");
        Entry(branch,"\uE710","From latest message",()=>BranchChat(chat,chat.Turns.Count));
        Entry(branch,"\uE8AB","From a message…",()=>ChooseBranch(chat));
        Rule(menu);
        Entry(menu,"\uE72D","Share",()=>Export("Share chat",Transcript(chat),"Review before sharing. Nothing is uploaded.",chat));
        var copy=Entry(menu,"\uE8C8","Copy");
        Entry(copy,"\uE8D2","Chat title",()=>desktop.Copy(chat.Title));
        Entry(copy,"\uE8A5","Conversation",()=>desktop.Copy(Transcript(chat)));
        if(!chat.General)Entry(copy,"\uE8B7","Project path",()=>desktop.Copy(Primary(chat.Folder)));
        Rule(menu);
        Entry(menu,"\uE7B8","Archive",()=>Archive(chat),"A");
        Entry(menu,"\uE74D","Permanently delete",()=>DeleteChat(chat)).Foreground=Paint("#FF777E");
        return menu;
    }

    ContextMenu ProjectMenuFor(string key)
    {
        var menu=NewSidebarMenu();
        bool pinned=library.Pins.Contains(key);
        Entry(menu,pinned?"\uE77A":"\uE718",pinned?"Unpin":"Pin",()=>Pin(key),"P");
        Entry(menu,"\uE713","Edit",()=>ProjectDialog(key),"E");
        Rule(menu);
        AddSections(menu,library.ProjectSections.GetValueOrDefault(key),name=>{
            if(name==null)library.ProjectSections.Remove(key);else library.ProjectSections[key]=name;
        });
        Entry(menu,"\uE8DA","Open in Explorer",()=>desktop.OpenExplorer(this,Primary(key)),"O");
        Rule(menu);
        Entry(menu,"\uE73E","Mark all as read",()=>Change(()=>{
            foreach(var chat in ProjectChats(key))chat.Unread=false;
        }));
        Entry(menu,"\uE7B8","Archive chats",()=>ArchiveProject(key),"A");
        Rule(menu);
        Entry(menu,"\uE711","Remove project",()=>{
            if(desktop.Confirm(this,"Remove this project from the sidebar? Your files and chats stay on this device. Restore it in Settings → Projects.","Remove project"))
                SetProjectHidden(key,true);
        });
        foreach(var item in menu.Items.OfType<MenuItem>())item.MinWidth=176;
        return menu;
    }

    void AddSections(ContextMenu menu,string? current,Action<string?> assign)
    {
        var sections=Entry(menu,"\uE8FD","Move to section");
        var options=library.Chats.Select(c=>c.Section).Concat(library.ProjectSections.Values)
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        if(current!=null)Entry(sections,"\uE711","No section",()=>Change(()=>assign(null)));
        foreach(var name in options)
            Entry(sections,name==current?"\uE73E":"\uE8FD",name,()=>Change(()=>assign(name)));
        Entry(sections,"\uE710","New section…",()=>{
            var input=new TextBox {Background=Paint("#363636"),Foreground=Paint("#EEE"),CaretBrush=Paint("#EEE"),
                Padding=new(10),MaxLength=60};
            if(!AskSidebar("New section",input,"Create",()=>!string.IsNullOrWhiteSpace(input.Text)))return;
            string name=options.FirstOrDefault(n=>n.Equals(input.Text.Trim(),StringComparison.OrdinalIgnoreCase))??input.Text.Trim();
            Change(()=>assign(name));
        });
    }
}
