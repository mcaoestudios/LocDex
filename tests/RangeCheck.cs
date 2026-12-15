#if FLOW_TEST
using System.Windows;
using System.Windows.Input;

namespace LocDex;
public partial class Shell
{
    void CheckRanges(string path,ArchiveEntry chat)
    {
        static void Check(bool ok,string what)
        {
            if(!ok)throw new InvalidOperationException(what);
            Console.WriteLine("PASS "+what);
        }
        desktop=new TestDesktop {folders=[path],yes=true};
        archiveLines=Enumerable.Range(1,125).Select(n=>new ArchiveLine(n%2==0?"Codex":"You","Test "+n)).ToList();
        archiveLines.Insert(1,new ArchiveLine("Progress","Work"));
        BindArchiveRows();
        ContinueArchive(ContinueCode,new());
        Check(numbered.Length==125 && rangeFirst==86 && rangeLast==125 && numbered.Count(r=>r.Highlight)==40,"Last 40 excludes progress");
        RangeCustom.IsChecked=true;
        SetBounds(8,4);
        Check(!RangeApply.IsEnabled && numbered.All(r=>!r.Highlight),"Reversed range blocked");
        SetBounds(1,126);
        Check(!RangeApply.IsEnabled,"Past end blocked");
        SetBounds(2,2);
        Check(RangeApply.IsEnabled && numbered.Single(r=>r.Highlight).Number==2,"Single message range");
        ArchiveReader.ScrollToTop();
        UpdateLayout();
        var second=(FrameworkElement)ArchiveThread.ItemContainerGenerator.ContainerFromIndex(2);
        Point point=second.TranslatePoint(new Point(10,second.ActualHeight/2),ArchiveReader);
        MouseButtonEventArgs Left()=>new(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent};
        void Press(int index)
        {
            var presenter=(System.Windows.Controls.ContentPresenter)ArchiveThread.ItemContainerGenerator.ContainerFromIndex(index);
            var grip=(FrameworkElement)presenter.ContentTemplate.FindName("NumberGrip",presenter);
            grip.RaiseEvent(Left());
        }
        ClearRange();
        UpdateLayout();
        Press(5);
        ExtendRange(point);
        ReleaseRange(this,Left());
        Check(RangePanel.IsVisible && RangeCustom.IsChecked==true && rangeFirst==2 && rangeLast==5 && numbered.Count(r=>r.Highlight)==4 && !ArchiveThread.IsMouseCaptured,"Reverse drag and release");
        UpdateLayout();
        point=second.TranslatePoint(new Point(10,second.ActualHeight/2),ArchiveReader);
        Press(0);
        ExtendRange(point);
        ReleaseRange(this,Left());
        Check(rangeFirst==1 && rangeLast==2 && numbered.Count(r=>r.Highlight)==2,"Forward drag");
        ContinueArchive(ContinueCode,new());
        CopyRange(this,new());
        Check(!Current.General && Current.Turns.Select(t=>t.Text).SequenceEqual(new[]{"Test 1","Test 2"}),"Selected messages copied to Code");
        OpenArchive("Codex");
        ReadArchive(chat);
        ContinueArchive(ContinueHistory,new());
        var tail=numbered.TakeLast(40).Select(row=>row.Text).ToArray();
        CopyRange(this,new());
        Check(Current.Turns.Select(t=>t.Text).SequenceEqual(tail),"Exact last 40 copied");
        OpenArchive("Codex");
        ReadArchive(chat);
        ContinueArchive(ContinueHistory,new());
        RangeAll.IsChecked=true;
        var expected=archiveLines.Where(l=>l.Role!="Progress").Select(l=>l.Text).ToArray();
        CopyRange(this,new());
        UpdateLayout();
        Check(Current.General && Current.Turns.Select(t=>t.Text).SequenceEqual(expected) && Messages.Children.Count<=80,"Entire saved chat copied with bounded initial rendering");
        var initial=firstBubble;
        Conversation.ScrollToTop();
        UpdateLayout();
        Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        UpdateLayout();
        Check(firstBubble<initial && Conversation.VerticalOffset>0,"Earlier messages load with scroll position preserved");
        var turns=Current.Turns.Append(new Turn("Latest",[])).ToArray();
        var small=ContextMemory.Prepare(turns,2048,FileRoot,"",out _);
        var large=ContextMemory.Prepare(turns,65536,FileRoot,"",out _);
        Check(small.Length<large.Length && small.Last().Text.EndsWith(turns.Last().Text) && Current.Turns.Count==expected.Length,"Model context adjusts independently of saved history");
    }
}
#endif
