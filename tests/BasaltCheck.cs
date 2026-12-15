#if FLOW_TEST
using System.IO;
using System.Windows;

namespace LocDex;
public partial class Shell
{
    static int TestBasalt(Application app)
    {
        var dir=Directory.CreateTempSubdirectory("LocDex-Basalt-");
        var path=Path.Combine(dir.FullName,"workspace.json");
        var s=new Shell(path){Opacity=0,ShowInTaskbar=false,ShowActivated=false,useBasalt=true};
        void CheckThat(bool ok,string name)
        {
            if(!ok)throw new Exception(name+" failed "+s.connection+" "+s.failures.GetValueOrDefault(s.Current.Turns));
            Console.WriteLine("PASS "+name);
        }
        s.Loaded+=async(_,_)=>{
            try
            {
                await s.Connect();
                CheckThat(s.selected!=null && s.models.Contains(s.selected),"Model discovery "+s.selected+" ("+s.models.Length+")");
                if(Environment.GetCommandLineArgs().Contains("--switch-test"))
                {
                    string old=s.selected!;
                    string next=s.models.First(m=>m!=old);
                    try
                    {
                        await s.Connect(next);
                        CheckThat(s.selected==next,"Switch to "+next);
                        s.NewTemporary();
                        s.Prompt.Text="Answer only with the digit for two plus three.";
                        await s.SubmitAsync();
                        CheckThat(s.Current.Turns.Count==2 && s.Current.Turns.Last().Text.Contains("5"),"Alternate model inference");
                    }
                    finally
                    {
                        await s.Connect(old);
                        CheckThat(s.selected==old,"Restore "+old);
                        s.Start(false);
                    }
                }
                s.desktop=new TestDesktop();
                s.library.Projects.Add(dir.FullName);
                s.New(dir.FullName);
                if(Environment.GetCommandLineArgs().Contains("--permissions-only"))
                {
                    await CheckPermissions(s,(TestDesktop)s.desktop,dir.FullName,CheckThat);
                    app.Shutdown(0);return;
                }
                var original=s.Current;
                var file=Path.Combine(dir.FullName,"test.txt");
                File.WriteAllText(file,"The secret number for this test is 58291.");
                s.pending.Add(file);
                s.Prompt.Text="Reply with only the number in the attached test file.";
                await s.SubmitAsync();
                CheckThat(original.Turns.Count==2 && original.Turns[1].Model==s.selected && original.Turns[1].Text.Contains("58291"),"Code · file to streamed answer");
                CheckThat(s.Usage is {Prompt:>0,Generated:>0,Limit:>0},"Usage "+s.ContextText+" "+s.CacheText);
                var reply=original.Turns.Last();
                CheckThat(reply.Work is {Milliseconds:>0} && !Transcript(original).Contains("Worked for"),"Reply duration and transcript separation");
                var panelWork=Nodes<WorkPanel>(s.Messages).Single();
                var toggle=Nodes<System.Windows.Controls.Button>(panelWork).Single();
                CheckThat(!panelWork.Expanded,"Work collapsed by default");
                toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                CheckThat(panelWork.Expanded && Nodes<System.Windows.Controls.TextBox>(panelWork).Single().Text==reply.Work!.Thinking,"Expand Basalt activity");
                toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                CheckThat(!panelWork.Expanded,"Collapse activity");
                Console.WriteLine("Basalt activity characters "+reply.Work!.Thinking.Length);
                var reopened=new Shell(path);
                CheckThat(reopened.library.Chats[0].Turns.Last().Work?.Thinking==reply.Work.Thinking && reopened.library.Chats[0].Turns.Last().Work?.Milliseconds==reply.Work.Milliseconds && reopened.library.Chats[0].Turns.Last().Stats==s.Usage &&
                    reopened.library.Chats[0].Turns.Last().Text==original.Turns.Last().Text && reopened.library.Chats[0].Turns.Last().Model==s.selected,"Reply persisted");
                s.Prompt.Text="Repeat that number only.";
                var follow=s.SubmitAsync();
                s.Start(true);
                s.Prompt.Text="unsent";
                await follow;
                CheckThat(original.Turns.Count==4 && original.Turns.Last().Text.Contains("58291") && s.Current.Turns.Count==0 && s.Prompt.Text=="unsent","Follow-up and navigation isolation");
                s.Prompt.Text="Count in words from one to one thousand.";
                var stop=s.SubmitAsync();
                await Task.Delay(250);
                await s.SubmitAsync();
                await stop;
                CheckThat(s.running==null && s.Current.Turns.Count==1 && s.failures.ContainsKey(s.Current.Turns),"Cancel without saving a partial answer");
                await Task.Delay(1000);
                s.NewTemporary();
                var previous=File.ReadAllText(path);
                s.Prompt.Text="What is 3 plus 4? Reply with the digit only.";
                await s.SubmitAsync();
                CheckThat(s.Current.Turns.Count==2 && s.Current.Turns.Last().Text.Contains("7") && File.ReadAllText(path)==previous,"Temporary chat inference off disk");
                var side=new ContentPage{Tool="Side chat"};
                var panel=s.ToolContent(side);
                Nodes<System.Windows.Controls.TextBox>(panel).Single().Text="Answer only with the digit that follows eight.";
                Nodes<System.Windows.Controls.Button>(panel).Single(b=>Equals(b.ToolTip,"Send to side chat")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                while(s.running!=null)await Task.Delay(50);
                CheckThat(side.SideMessages.Count==2 && side.SideMessages.Last().Text.Contains("9") && s.Current.Turns.Count==2,"Side chat isolated");
                s.Start(true);
                var picture=Path.Combine(dir.FullName,"red.png");
                var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
                var pixels=Enumerable.Repeat((byte)0,128*128*3).ToArray();
                for(int i=0;i<pixels.Length;i+=3)pixels[i]=255;
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(128,128,96,96,System.Windows.Media.PixelFormats.Rgb24,null,pixels,384)));
                using(var stream=File.Create(picture))encoder.Save(stream);
                s.pending.Add(picture);
                s.Prompt.Text="What colour is this picture? Answer with one English word.";
                await s.SubmitAsync();
                CheckThat(s.Current.Turns.Count==2 && s.Current.Turns.Last().Text.Contains("red",StringComparison.OrdinalIgnoreCase),"General chat vision");
                var adapter=(TestDesktop)s.desktop;
                s.New(dir.FullName);
                await CheckPermissions(s,adapter,dir.FullName,CheckThat);
                foreach(string bad in new[]{"data: {\"error\":{}}\ndata: [DONE]","data: {\"choices\":[]}"})
                {
                    try{await Basalt.ReadReply(new StringReader(bad),1,_=>{},default);throw new Exception("Malformed stream accepted");}
                    catch(Exception ex) when(ex is InvalidDataException or EndOfStreamException){Console.WriteLine("PASS Incomplete or error stream rejected");}
                }
                app.Shutdown(0);
            }
            catch(Exception e){Console.WriteLine(e);app.Shutdown(1);}
        };
        try{return app.Run(s);}
        finally{dir.Delete(true);}
    }
}
#endif
