#if FLOW_TEST
using System.IO;
using System.Windows.Input;
namespace LocDex;
public partial class Shell
{
    static int CheckStandalone()
    {
        var temp=Directory.CreateTempSubdirectory("LocDex-Isolation-");
        try
        {
            var result=CommandRunner.Execute(temp.FullName,false,"run_command","","Write-Output 'workspace ready'",false,default).GetAwaiter().GetResult();
            if(result.Code!=0 || result.Output.Trim()!="workspace ready")throw new InvalidOperationException("Sandbox startup");
            Console.WriteLine("PASS Standalone sandbox invocation");
            var save=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LocDex","History","Codex.zip");
            string copy=Directory.CreateDirectory(Path.Combine(temp.FullName,"History")).FullName;
            File.Copy(save,Path.Combine(copy,"Codex.zip"));
            var s=new Shell(Path.Combine(temp.FullName,"scratch.json")){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
            s.Show();
            s.OpenArchive("Codex");
            var chat=s.archiveIndex.Chats.Values.OrderByDescending(c=>c.Count).First();
            s.ReadArchive(chat);
            if(!s.ArchiveView.IsVisible || s.archiveLines.Count!=chat.Count || chat.Count<1)throw new InvalidOperationException("Archive unavailable");
            s.UpdateLayout();
            var reader=s.ArchiveReader;
            bool Rendered(int i)=>s.ArchiveThread.ItemContainerGenerator.ContainerFromIndex(i)!=null;
            if(chat.Count>30)
            {
                if(reader.ScrollableHeight<=0 || !Rendered(chat.Count-1) || Rendered(0))
                    throw new InvalidOperationException("End of thread or virtualization");
                void Middle(System.Windows.RoutedEvent action)=>reader.RaiseEvent(
                    new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Middle){RoutedEvent=action});
                Middle(Mouse.PreviewMouseDownEvent);
                Middle(Mouse.PreviewMouseUpEvent);
                if(s.panViewer!=reader || !reader.IsMouseCaptured)throw new InvalidOperationException("Latch");
                s.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(s),
                    Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                if(s.panViewer!=null || reader.IsMouseCaptured || !s.ArchiveView.IsVisible)
                    throw new InvalidOperationException("Escape");
                Middle(Mouse.PreviewMouseDownEvent);
                s.panOrigin=Mouse.GetPosition(reader).Y+420;
                s.PanTick(null,EventArgs.Empty);
                Middle(Mouse.PreviewMouseUpEvent);
                s.UpdateLayout();
                if(s.panViewer!=null || reader.IsMouseCaptured || PanStep(3)!=0 || PanStep(100)<=0 ||
                    reader.ScrollableHeight-reader.VerticalOffset<1)throw new InvalidOperationException("Drag release");
                Console.WriteLine("PASS Middle click, Escape, drag scroll and release");
                reader.ScrollToTop();s.UpdateLayout();
                if(!Rendered(0) || reader.VerticalOffset!=0 || Rendered(chat.Count-1))
                    throw new InvalidOperationException("Beginning of thread");
                reader.ScrollToEnd();s.UpdateLayout();
                if(!Rendered(chat.Count-1))throw new InvalidOperationException("Return to latest");
                Console.WriteLine($"PASS Continuous scrolling and virtualization across {chat.Count} messages");
            }
            var store=s.ArchiveFor("Codex");
            foreach(var entry in s.archiveIndex.Chats.Values)
                if(store.Lines(entry.Id).Count!=entry.Count)throw new InvalidOperationException("Archive incomplete");
            Console.WriteLine("PASS Independent read, "+s.archiveIndex.Chats.Count+" conversations");
            s.CheckRanges(temp.FullName,chat);
            s.Close();
            return 0;
        }
        catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.StackTrace);return 1;}
        finally{temp.Delete(true);}
    }
}
#endif
