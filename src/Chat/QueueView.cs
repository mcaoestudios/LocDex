using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LocDex;

public partial class Shell
{
    sealed record QueueView(Chat Chat,bool Paused,bool CanSteer,Turn[] Rows);
    readonly HashSet<Chat> editingQueue=new(ReferenceEqualityComparer.Instance);

    void ShowQueue(FollowTarget target,StackPanel panel)
    {
        var chat=target.State;
        var queue=chat.FollowUps;
        var job=Active(chat.Turns);
        bool paused=chat.QueuePaused && job==null;
        bool canSteer=job?.Steering!=null && !job.Stopped;
        if(panel.Tag is QueueView old && ReferenceEquals(old.Chat,chat) && paused==old.Paused &&
            canSteer==old.CanSteer && old.Rows.SequenceEqual(queue,ReferenceEqualityComparer.Instance))return;
        panel.Children.Clear();
        panel.Tag=new QueueView(chat,paused,canSteer,queue.ToArray());
        if(queue.Count==0)return;
        Button ActionButton(DockPanel row,string label,string tip,Action? action=null,Dock dock=Dock.Right){
            var button=new Button{Content=label,ToolTip=tip,Height=30,Padding=new(7,0,7,0)};
            DockPanel.SetDock(button,dock);
            if(action!=null)button.Click+=(_,_)=>action();
            row.Children.Add(button);
            return button;
        }
        var header=new DockPanel{Margin=new(8,0,2,0)};
        if(paused)ActionButton(header,"Resume","Resume queue",()=>_ = SendNext(target,true));
        header.Children.Add(new TextBlock{Text=paused?"Queue paused":$"Queued · {queue.Count}",Foreground=Paint("#B4B4B4"),
            VerticalAlignment=VerticalAlignment.Center,FontSize=12,Margin=new(0,5,0,5)});
        panel.Children.Add(header);
        foreach(var input in queue){
            int Index()=>queue.FindIndex(t=>ReferenceEquals(t,input));
            void Move(int to){
                int from=Index();
                if(from<0 || to==from || to<0 || to>=queue.Count)return;
                ChangeQueue(target,()=>{queue.RemoveAt(from);queue.Insert(to,input);});
            }
            var row=new DockPanel();
            var handle=ActionButton(row,"⠿","Reorder queued message",dock:Dock.Left);
            handle.Cursor=Cursors.SizeNS;
            handle.PreviewMouseLeftButtonDown+=(_,e)=>{handle.CaptureMouse();e.Handled=true;};
            handle.PreviewMouseLeftButtonUp+=(_,e)=>{
                if(!handle.IsMouseCaptured)return;
                handle.ReleaseMouseCapture();
                e.Handled=true;
                for(int i=1;i<panel.Children.Count;i++){
                    var other=(DockPanel)panel.Children[i];
                    double y=e.GetPosition(other).Y;
                    if(y>=0 && y<other.ActualHeight){Move(i-1);break;}
                }
            };
            var menu=ActionButton(row,"…","Queued message options");
            menu.Click+=(_,_)=>Popup(menu,[
                ("Edit message",()=>EditQueued(target,input,Window.GetWindow(panel))),
                ("Move up",Index()>0?()=>Move(Index()-1):null),
                ("Move down",Index()<queue.Count-1?()=>Move(Index()+1):null),
                ("Delete message",()=>{
                    if(Index()>=0 && ChangeQueue(target,()=>queue.RemoveAt(Index())) && input.AttachmentId!=null)
                        RemoveChatCopies(new("",[input]));
                })
            ]);
            if(canSteer)ActionButton(row,"Steer","Steer the current reply",()=>{
                if(Index()>=0 && Active(chat.Turns) is {} active && Redirect(target,active,input))
                    RefreshFollowUps(target,true);
            });
            string text=input.Text;
            if(input.Files.Length!=0)text+="  ·  "+string.Join(", ",input.Files);
            row.Children.Add(new TextBlock{Text=text.Trim().ReplaceLineEndings(" "),ToolTip=text,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new(4,0,8,0)});
            panel.Children.Add(row);
        }
    }

    bool ChangeQueue(FollowTarget target,Action change)
    {
        var chat=target.State;
        var before=chat.FollowUps.ToArray();
        change();
        if(!chat.Temporary && !Save()){
            chat.FollowUps.Clear();
            chat.FollowUps.AddRange(before);
            return false;
        }
        RefreshFollowUps(target);
        return true;
    }

    void EditQueued(FollowTarget target,Turn input,Window owner)
    {
        var chat=target.State;
        if(!editingQueue.Add(chat))return;
        try{
            var body=new StackPanel{Margin=new(16)};
            var box=new TextBox{Text=input.Text,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Padding=new(10),
                MinHeight=90,MaxHeight=300,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Paint("#303030")};
            var dialog=new Window{Owner=owner,Title="Edit queued message",Width=440,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=body,Background=Paint("#202020")};
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,10,0,0)};
            var save=new Button{Content="Save",Background=Paint("#383838")};
            save.Click+=(_,_)=>{if(input.Files.Length>0 || !string.IsNullOrWhiteSpace(box.Text))dialog.DialogResult=true;};
            buttons.Children.Add(new Button{Content="Cancel",IsCancel=true});
            buttons.Children.Add(save);
            body.Children.Add(box);
            body.Children.Add(buttons);
            StyleDialog(dialog,body);
            dialog.Loaded+=(_,_)=>box.Focus();
            if(dialog.ShowDialog()==true && chat.FollowUps.FindIndex(t=>ReferenceEquals(t,input)) is int index && index>=0)
                ChangeQueue(target,()=>chat.FollowUps[index]=input with{Text=box.Text.Trim()});
        }finally{
            editingQueue.Remove(chat);
            _=SendNext(target);
        }
    }
}
