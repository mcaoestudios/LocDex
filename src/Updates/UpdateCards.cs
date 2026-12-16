using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace LocDex;

public partial class Shell
{
    UpdateCard? gitHubCard,localCard;
    StackPanel? updateStack;

    void ShowUpdate(UpdateOffer offer){
        if(!IsLoaded || closing)return;
        if(updateStack==null){
            updateStack=new StackPanel();
            var host=new ScrollViewer{
                Content=updateStack,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
                Margin=new(12,52,16,14),MaxWidth=452,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
            };
            Grid.SetColumnSpan(host,2);
            Panel.SetZIndex(host,4);
            Root.Children.Add(host);
            Closed+=(_,_)=>{gitHubCard?.Dismiss();localCard?.Dismiss();};
        }
        if(offer.Folder==null){
            if(gitHubCard is {Downloading:true})return;
            gitHubCard?.Dismiss();
            gitHubCard=new UpdateCard(this,offer);
            updateStack.Children.Insert(0,gitHubCard);
        }else{
            localCard?.Dismiss();
            localCard=new UpdateCard(this,offer);
            updateStack.Children.Add(localCard);
        }
    }

    sealed class UpdateCard:Border
    {
        readonly Shell owner;
        readonly UpdateOffer offer;
        readonly DispatcherTimer reminder=new(){Interval=TimeSpan.FromHours(1)};
        readonly TextBlock status=Label("",12,"#BEBEBE");
        readonly Button later=new(){Content="Remind me later",ToolTip="Show this reminder in an hour if LocDex stays open."};
        readonly Button primary=new(){Height=36,Padding=new(16,8,16,0),Background=Paint("#237251"),Foreground=Paint("#FFFFFF")};
        readonly ProgressBar progress=new(){Height=4,Maximum=100,Visibility=Visibility.Collapsed,
            Margin=new(0,12,0,0),Background=Paint("#484848"),Foreground=Paint("#63D69C"),BorderThickness=new(0)};
        CancellationTokenSource? transfer;
        string? folder;
        internal bool Downloading=>transfer!=null;

        static TextBlock Label(string text,double size=13,string color="#F5F5F5")=>new(){
            Text=text,FontSize=size,Foreground=Paint(color),TextWrapping=TextWrapping.Wrap
        };
        static string Number(Version v)=>"v"+v.ToString(v.Revision>0?4:3);

        internal UpdateCard(Shell owner,UpdateOffer offer){
            this.owner=owner;
            this.offer=offer;
            folder=offer.Folder;
            bool online=folder==null;
            Background=Paint("#272727");
            BorderBrush=Paint(owner.library.Contrast?"#EEEEEE":"#383838");
            BorderThickness=new(1);
            CornerRadius=new(22);
            Padding=new(16,14,16,14);
            Margin=new(0,8,0,0);
            var body=new StackPanel();
            Child=body;

            var head=new DockPanel();
            var icon=Label(online?"\uE896":"\uE8B7",18);
            icon.FontFamily=new("Segoe Fluent Icons");
            icon.Margin=new(3,6,14,0);
            head.Children.Add(icon);
            var close=new Button{Style=(Style)owner.FindResource("Icon"),Content="\uE711",ToolTip="Dismiss update",
                FontSize=11,Foreground=Paint("#C6C6C6"),VerticalAlignment=VerticalAlignment.Top,Margin=new(6,-7,-8,0)};
            AutomationProperties.SetName(close,"Dismiss update");
            DockPanel.SetDock(close,Dock.Right);
            close.Click+=(_,_)=>Dismiss();
            head.Children.Add(close);
            var details=new StackPanel();
            var title=Label(online?"New LocDex version":"Local installer available",16);
            title.FontWeight=FontWeights.SemiBold;
            AutomationProperties.SetLiveSetting(title,AutomationLiveSetting.Polite);
            var versions=Label(Number(RunningVersion)+"  →  ",13,"#C1C1C1");
            versions.Inlines.Add(new Run(Number(offer.Version)){Foreground=Paint("#FFFFFF"),FontWeight=FontWeights.SemiBold});
            versions.Margin=new(0,4,0,3);
            status.Text=online?$"GitHub · {offer.Bytes/1048576d:N1} MiB · Unsigned installer\nLocDex verifies the download. You choose when to install."
                :folder+"\nCheck the source and publisher before running setup.";
            details.Children.Add(title);
            details.Children.Add(versions);
            details.Children.Add(status);
            head.Children.Add(details);
            body.Children.Add(head);
            body.Children.Add(progress);

            var actions=new DockPanel{Margin=new(0,14,0,0)};
            var right=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            primary.Content=online?"Update":"Open folder";
            primary.Style=(Style)owner.FindResource("ToolCard");
            primary.Click+=async (_,_)=>await Act();
            later.Click+=(_,_)=>{
                Visibility=Visibility.Collapsed;
                reminder.Start();
            };
            reminder.Tick+=(_,_)=>Remind();
            foreach(var button in new[]{later,primary}){
                button.FontWeight=FontWeights.SemiBold;
                button.FontSize=13;
                button.Margin=new(5,0,0,0);
                right.Children.Add(button);
            }
            if(!string.IsNullOrWhiteSpace(offer.Body))AddNotes(body,actions,offer.Body);
            actions.Children.Add(right);
            body.Children.Add(actions);
        }

        // GitHub markdown is untrusted. Render only inert text, with no HTML, XAML or links.
        static string ReadNotes(string body){
            string plain=body.ReplaceLineEndings("\n").Replace("**","").Replace("\u0060","");
            return Regex.Replace(plain,@"\[([^\]\n]+)\]\([^\)\n]*\)","$1",RegexOptions.NonBacktracking).Trim();
        }

        void AddNotes(StackPanel body,DockPanel actions,string text){
            string notes=ReadNotes(text);
            var lines=notes.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            var bullets=lines.Where(s=>s.StartsWith("- ") || s.StartsWith("* ") || s.StartsWith("+ ")).ToArray();
            var preview=new StackPanel();
            foreach(string item in bullets.Take(4)){
                var row=new DockPanel{Margin=new(0,0,0,4)};
                row.Children.Add(Label("•  ",12,"#ADADAD"));
                row.Children.Add(Label(item.Length>122?item[2..120]+"…":item[2..],12));
                preview.Children.Add(row);
            }
            if(bullets.Length==0)preview.Children.Add(Label(notes.Length>260?notes[..259]+"…":notes,12));
            if(bullets.Length>4)preview.Children.Add(Label("    +"+(bullets.Length-4)+" more",12,"#BCBCBC"));
            var panel=new Border{CornerRadius=new(17),Padding=new(13,11,13,9),Margin=new(0,12,0,0),
                Background=Paint("#343434"),Child=preview};
            body.Children.Add(panel);
            var show=new Button{Content="Show release notes",FontSize=13,FontWeight=FontWeights.SemiBold,Margin=new(-6,0,0,0)};
            show.Click+=(_,_)=>{
                bool expand=panel.Child==preview;
                panel.Child=expand?new ScrollViewer{MaxHeight=200,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=Label(notes,13)}:preview;
                show.Content=expand?"Hide release notes":"Show release notes";
            };
            actions.Children.Add(show);
        }

        internal void Remind(){
            reminder.Stop();
            if(!owner.closing && owner.IsLoaded)Visibility=Visibility.Visible;
        }

        internal void Dismiss(){
            reminder.Stop();
            transfer?.Cancel();
            owner.updateStack?.Children.Remove(this);
            if(owner.gitHubCard==this)owner.gitHubCard=null;
            if(owner.localCard==this)owner.localCard=null;
        }

        internal async Task Act(Func<UpdateOffer,IProgress<int>,CancellationToken,Task<string>>? fetch=null){
            if(transfer!=null){transfer.Cancel();return;}
            if(folder!=null){
                try{
                    if(LocalRelease(folder)!=offer.Version)throw new InvalidDataException();
                    owner.desktop.OpenExplorer(owner,folder);
                    Dismiss();
                }catch(Exception){status.Text="The installer changed or is missing. Check for updates again.";}
                return;
            }
            using var request=new CancellationTokenSource(TimeSpan.FromMinutes(12));
            transfer=request;
            later.Visibility=Visibility.Collapsed;
            primary.Content="Cancel";
            progress.Value=0;
            progress.Visibility=Visibility.Visible;
            status.Text="Downloading from GitHub…";
            var report=new Progress<int>(n=>{
                if(transfer!=request)return;
                progress.Value=n;
                status.Text=n==100?"Verifying SHA-256 and installer version…":$"Downloading from GitHub · {n}%";
            });
            try{
                folder=await (fetch??DownloadUpdate)(offer,report,request.Token);
                status.Text="SHA-256 and version verified. Save your work and exit LocDex before running setup.";
            }catch(OperationCanceledException){
                status.Text=request.IsCancellationRequested?"Download cancelled or timed out.":"Download interrupted.";
            }catch(InvalidDataException){
                status.Text="Installer verification failed. No installer was started.";
            }catch(Exception){
                status.Text="Download failed. Check the connection and available disk space, then retry.";
            }finally{
                transfer=null;
                progress.Visibility=Visibility.Collapsed;
                later.Visibility=Visibility.Visible;
                primary.Content=folder==null?"Retry":"Open folder";
            }
        }
    }
}
