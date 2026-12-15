using System.IO;
using System.Windows;

namespace LocDex;

public partial class Shell
{
    static void CheckReorder(string tempDir)
    {
        string path=Path.Combine(tempDir,"reorder.json");
        var s=new Shell(path);
        static void Expect(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("Sidebar reorder · "+name);
        }
        static Chat Sample(string folder,string title,bool pinned=false)=>new(folder,[new Turn(title,[])])
            { General=folder.Length==0,Pinned=pinned };
        static IEnumerable<SidebarEntry> Entries(Shell shell)=>shell.History.Children.OfType<FrameworkElement>()
            .Select(row=>row.Tag).OfType<SidebarEntry>();
        static IEnumerable<string> Titles(Shell shell,string folder)=>Entries(shell)
            .Where(row=>row.Folder==folder && row.Chat!=null).Select(row=>row.Chat!.Title);
        static IEnumerable<string> Folders(Shell shell)=>Entries(shell).Where(row=>row.Chat==null).Select(row=>row.Folder);
        s.library.Projects.Clear();
        s.library.Projects.AddRange(["A","B","C","D"]);
        s.library.Pins.AddRange(["B","D"]);
        var first=Sample("A","First");
        var last=Sample("A","Last");
        var pinned=Sample("A","Pinned",true);
        var other=Sample("C","Other");
        var one=Sample("","One");
        var two=Sample("","Two");
        s.library.Chats.AddRange([first,pinned,other,last,one,two]);
        s.Open(first);
        s.Prompt.Text="Retain draft";
        Expect(Folders(s).SequenceEqual(["B","D","A","C"]),"initial project ordering");
        Expect(Titles(s,"A").SequenceEqual(["Pinned","First","Last"]),"initial chat ordering");
        Expect(!s.MoveSidebarEntry(new("A",null),new("D",null),false),"project pin boundary");
        Expect(!s.MoveSidebarEntry(new("A",first),new("A",pinned),false),"chat pin boundary");
        Expect(!s.MoveSidebarEntry(new("A",first),new("C",other),false),"project membership");
        Expect(s.MoveSidebarEntry(new("B",null),new("D",null),true),"pinned project moves down");
        Expect(s.MoveSidebarEntry(new("C",null),new("A",null),false),"project moves up");
        Expect(Folders(s).SequenceEqual(["D","B","C","A"]),"rendered project order");
        Expect(s.MoveSidebarEntry(new("A",last),new("A",first),false),"project chat moves up");
        Expect(Titles(s,"A").SequenceEqual(["Pinned","Last","First"]),"rendered Code order");
        Expect(ReferenceEquals(s.Current,first) && s.Prompt.Text=="Retain draft","active chat and draft");
        s.Open(one);
        Expect(s.MoveSidebarEntry(new("",one),new("",two),true),"general chat moves down");
        Expect(Titles(s,"").SequenceEqual(["Two","One"]),"rendered Chat order");
        var restored=new Shell(path);
        Expect(Folders(restored).SequenceEqual(["D","B","C","A"]),"projects persisted");
        Expect(Titles(restored,"A").SequenceEqual(["Pinned","Last","First"]),"Code order persisted");
        restored.Open(restored.library.Chats.First(c=>c.General));
        Expect(Titles(restored,"").SequenceEqual(["Two","One"]),"Chat order persisted");
        restored.library.Chats.Insert(0,Sample("","New"));
        restored.RefreshHistory();
        Expect(Titles(restored,"").SequenceEqual(["New","Two","One"]),"new chat above ranked chats");
        restored.Close();
        s.Close();
    }
}
