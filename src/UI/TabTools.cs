using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{
    FrameworkElement ToolContent(ContentPage page)
    {
        var body=new DockPanel {Margin=new(14)};
        var bar=new StackPanel {Orientation=Orientation.Horizontal,Margin=new(0,0,0,12)};
        DockPanel.SetDock(bar,Dock.Top);body.Children.Add(bar);
        void Command(string text,Action click)
        {
            var b=new Button {Content=text,Background=Paint("#303030"),Margin=new(0,0,6,0)};
            b.Click+=(_,_)=>click();
            bar.Children.Add(b);
        }
        var box=new TextBox {AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Text=page.Draft,Padding=new(10),
            Background=Paint("#242424"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        box.TextChanged+=(_,_)=>page.Draft=box.Text;
        if(page.Tool=="Page")
        {
            var note=new TextBlock {Text="Draft in this tab",TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,0),Foreground=Paint("#AAAAAA")};
            DockPanel.SetDock(note,Dock.Bottom);body.Children.Add(note);
            Command("Save as…",()=>{
                var target=desktop.SaveAs(this,new SaveFileDialog {Title="Save page",Filter="Markdown|*.md|Text|*.txt",FileName="Page"});
                if(target==null)return;
                try{File.WriteAllText(target,page.Draft);note.Text="Saved "+Path.GetFileName(target);}
                catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){desktop.Notice(this,ex.Message,"Save page");}
            });
            Command("Copy",()=>{if(page.Draft.Length>0)desktop.Copy(page.Draft);});
            box.TextChanged+=(_,_)=>note.Text="Draft in this tab";
            body.Children.Add(box);
        }
        else if(page.Tool=="Side chat")
        {
            var log=new StackPanel();
            var scroll=new ScrollViewer {Content=log,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            EnablePan(scroll);
            var send=new Button {Content="↑",ToolTip="Send to side chat",Width=34,Background=Paint("#393939")};
            var queued=new StackPanel();
            var composer=new FollowComposer(new(Current,page),box,send,[],()=>{});
            void UpdateButton(){
                bool stop=ShowStop(Active(page.SideMessages),box,composer.Files);
                send.Content=stop?"■":"↑";
                send.ToolTip=stop?"Stop generation":"Send to side chat";
            }
            box.TextChanged+=(_,_)=>UpdateButton();
            void Render()
            {
                UpdateButton();
                ShowQueue(composer.Target,queued);
                log.Children.Clear();
                log.Children.Add(new TextBlock {Text="Local side chat · "+(selected??"Offline"),Foreground=Paint("#AAAAAA"),TextWrapping=TextWrapping.Wrap,Margin=new(4,6,4,16)});
                foreach(var message in page.SideMessages)
                    log.Children.Add(new TextBlock {Text=(message.Model??"You")+"\n"+message.Text,TextWrapping=TextWrapping.Wrap,Margin=new(6,6,6,14)});
                if(Active(page.SideMessages) is {} job)log.Children.Add(new TextBlock{Text=job.Reply.Text,TextWrapping=TextWrapping.Wrap});
                if(failures.TryGetValue(page.SideMessages,out var error))log.Children.Add(new TextBlock{Text=error,TextWrapping=TextWrapping.Wrap});
                scroll.ScrollToEnd();
            }
            page.RefreshSide=Render;
            box.Loaded+=(_,_)=>{page.RefreshSide=Render;Render();};
            box.Unloaded+=(_,_)=>{if(page.RefreshSide==Render)page.RefreshSide=null;};
            send.Click+=async(_,_)=>{
                if(Active(page.SideMessages) is {} active){SendOrStop(composer,active);return;}
                if(string.IsNullOrWhiteSpace(box.Text) || connecting)return;
                if(useBasalt && selected==null){await Connect();if(selected==null){Model(send,new());return;}}
                page.SideMessages.Add(new(box.Text.Trim(),[]));
                box.Clear();Render();
                await Generate(page.SideMessages,page,composer.Target.Owner);
            };
            box.PreviewKeyDown+=(_,e)=>{if(FollowUpKey(e,composer))return;
                if(e.Key==Key.Enter && Keyboard.Modifiers==(NeedsControl(box.Text)?ModifierKeys.Control:ModifierKeys.None))
                {e.Handled=true;send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
            var bottom=new DockPanel();
            DockPanel.SetDock(bottom,Dock.Bottom);DockPanel.SetDock(send,Dock.Right);
            var queueView=new ScrollViewer{Content=queued,MaxHeight=124,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            DockPanel.SetDock(queueView,Dock.Top);
            bottom.Children.Add(queueView);
            bottom.Children.Add(send);
            box.MinHeight=66;box.MaxHeight=160;bottom.Children.Add(box);
            body.Children.Add(bottom);body.Children.Add(scroll);
            Command("Copy chat",()=>{if(page.SideMessages.Count>0)desktop.Copy(Transcript(new("",page.SideMessages)));});
            Command("Add to composer",()=>{
                if(page.SideMessages.Count==0)return;
                RevealComposer();
                Prompt.AppendText((Prompt.Text.Length==0?"":"\n")+Transcript(new("",page.SideMessages)));
            });
            Render();
        }
        else if(page.Tool=="Terminal")
        {
            var folder=Current.General?Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments):Primary(Current.Folder);
            body.Children.Add(new TextBlock {Text="Windows Terminal opens in a separate window.\n\n"+folder,
                TextWrapping=TextWrapping.Wrap,Foreground=Paint("#BEBEBE")});
            Command("Open Windows Terminal",()=>desktop.OpenTerminal(this,folder));
        }
        else if(page.Tool=="Files")
        {
            if(!library.AllowFiles)return Row("\uE774","Enable attachments",()=>Page("Permissions"));
            var list=new StackPanel();
            body.Children.Add(new ScrollViewer {Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            Command("Open file…",()=>Launch(page,"Open file…"));
            if(!Current.General)
            {
                var roots=library.Details.GetValueOrDefault(Current.Folder)?.Folders??[Current.Folder];
                foreach(string root in roots)
                {
                    list.Children.Add(new TextBlock {Text=root,TextWrapping=TextWrapping.Wrap,Margin=new(6,10,6,8),Foreground=Paint("#AAAAAA")});
                    foreach(string path in ProjectFiles(root,""))
                        list.Children.Add(Row("\uE8A5",Path.GetFileName(path),()=>PreviewFile(path),path));
                }
            }
            else list.Children.Add(new TextBlock {Text="Choose a local file to preview.",TextWrapping=TextWrapping.Wrap});
        }
        return body;
    }
}
