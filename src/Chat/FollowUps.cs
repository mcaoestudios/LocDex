using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;

namespace LocDex;

public partial class Shell
{
    sealed record FollowTarget(Chat Owner,ContentPage? Side=null)
    {
        public Chat State=>Side?.SideChat??Owner;
    }
    sealed record FollowComposer(FollowTarget Target,TextBox Box,Button Send,List<string> Files,Action RefreshFiles)
    {
        public bool HasInput=>Files.Count>0 || !string.IsNullOrWhiteSpace(Box.Text);
    }
    FollowComposer MainComposer()=>new(new(Current),Prompt,Send,pending,RefreshFiles);
    static bool ShowStop(Job? job,TextBox box,List<string> files)=>
        job!=null && (job.Steering==null || (files.Count==0 && string.IsNullOrWhiteSpace(box.Text)));

    ModifierKeys AlternateModifiers=>library.CtrlEnter || library.CtrlMultiline
        ?ModifierKeys.Control|ModifierKeys.Shift:ModifierKeys.Control;
    string AlternateKey=>AlternateModifiers==ModifierKeys.Control?"Ctrl+Enter":"Ctrl+Shift+Enter";
    string AlternateAction=>library.FollowUpAction=="Queue"?"Steer":"Queue";
    bool FollowUpKey(KeyEventArgs e,FollowComposer composer)
    {
        if(e.Key!=Key.Enter || Active(composer.Target.State.Turns) is not {} job)return false;
        var modifiers=Keyboard.Modifiers;
        bool alternate=modifiers==AlternateModifiers;
        if(!alternate && modifiers!=(NeedsControl(composer.Box.Text)?ModifierKeys.Control:ModifierKeys.None))return false;
        e.Handled=true;
        // A held Enter key or an empty composer must never stop a running reply.
        if(!e.IsRepeat && composer.HasInput && job.Steering!=null)SendOrStop(composer,job,alternate);
        return true;
    }

    (Job job,Popup popup)? followChoice;
    void CloseChoice(Job job)
    {
        if(followChoice is {} choice && choice.job==job)choice.popup.IsOpen=false;
    }
    void SendOrStop(FollowComposer composer,Job job,bool alternate=false)
    {
        if(ShowStop(job,composer.Box,composer.Files)){job.Stop();return;}
        if(job.Stopped || copying || windowSends.Contains(job.Chat))return;
        var action=alternate?AlternateAction:library.FollowUpAction;
        if(action is "Steer" or "Queue"){_ = AcceptFollowUp(composer,job,action=="Steer");return;}
        Dismiss();
        var list=new StackPanel{Width=300};
        list.Children.Add(new TextBlock{Text="How should LocDex send this?",FontWeight=FontWeights.SemiBold,Margin=new(10,7,8,6)});
        void Choice(string label,string detail,bool steer){
            var lines=new StackPanel{Margin=new(2,3,2,3)};
            lines.Children.Add(new TextBlock{Text=label,FontWeight=FontWeights.SemiBold});
            lines.Children.Add(new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,Foreground=Paint("#B8B8B8"),FontSize=12});
            var button=new Button{Content=lines,ToolTip=label,Style=(Style)FindResource(typeof(Button)),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Height=53};
            button.Click+=(_,_)=>{Dismiss();_ = AcceptFollowUp(composer,job,steer);};
            list.Children.Add(button);
        }
        Choice("Steer","Redirect the current reply now.",true);
        Choice("Queue","Send after the current reply.  "+AlternateKey,false);
        var cancel=new Button{Content="Cancel",Style=(Style)FindResource(typeof(Button))};
        cancel.Click+=(_,_)=>{Dismiss();composer.Box.Focus();};
        list.Children.Add(cancel);
        ShowPicker(composer.Send,list);
        var popup=flyout!;
        popup.Placement=PlacementMode.Top;
        popup.HorizontalOffset=composer.Send.ActualWidth-314;
        followChoice=(job,popup);
        popup.Closed+=(_,_)=>{if(followChoice?.popup==popup)followChoice=null;};
        // Avoid a repeated Enter immediately choosing the first option.
        list.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter && e.IsRepeat)e.Handled=true;};
        list.Children[1].Focus();
    }

    bool Usable(FollowTarget target)=>!closing && Available(target.Owner) &&
        (target.Side is {} side?panes.TryGetValue(target.Owner,out var pane) && pane.Items.Contains(side):
            target.Owner.Temporary || library.Chats.Contains(target.Owner));

    async Task AcceptFollowUp(FollowComposer composer,Job job,bool steer)
    {
        var target=composer.Target;
        var chat=target.State;
        if(!composer.HasInput || Active(chat.Turns)!=job || job.Stopped || !Usable(target) ||
            (composer.Box==Prompt && Current!=target.Owner) || copying || !windowSends.Add(target.Owner))return;
        var sources=composer.Files.ToArray();
        var draft=composer.Box.Text;
        try{
            if(sources.Length>0){copying=true;Root.IsEnabled=false;composer.Box.IsEnabled=false;}
            var input=await SaveTurn(chat,draft,sources);
            if(input==null)return;
            if(!Usable(target) || job.Stopped || Active(chat.Turns)!=job || composer.Box.Text!=draft ||
                !composer.Files.SequenceEqual(sources) || (composer.Box==Prompt && Current!=target.Owner)){
                RollbackCopies(input);
                return;
            }
            bool redirected=steer && Redirect(target,job,input);
            if(!redirected){
                chat.FollowUps.Add(input);
                if(!chat.Temporary && !Save()){chat.FollowUps.RemoveAt(chat.FollowUps.Count-1);RollbackCopies(input);return;}
                if(chat.FollowUps.Count==1)chat.QueuePaused=false;
            }
            composer.Files.Clear();
            composer.Box.Clear();
            composer.RefreshFiles();
            RefreshFollowUps(target,redirected);
        }finally{
            if(sources.Length>0){copying=false;Root.IsEnabled=true;composer.Box.IsEnabled=true;}
            windowSends.Remove(target.Owner);
            composer.Box.Focus();
        }
    }

    bool Redirect(FollowTarget target,Job job,Turn input)
    {
        var chat=target.State;
        if(Active(chat.Turns)!=job || job.Redirect?.Invoke(input) is not {} previous)return false;
        chat.FollowUps.RemoveAll(t=>ReferenceEquals(t,input));
        if(!string.IsNullOrWhiteSpace(previous))chat.Turns.Add(new(previous.TrimEnd(),[],Model:job.Model));
        chat.Turns.Add(input);
        RecordActivity(job,"Steered the active reply");
        if(!chat.Temporary && !Save())chat.QueuePaused=true;
        return true;
    }

    void RefreshFollowUps(FollowTarget target,bool transcript=false)
    {
        if(target.Side is {} side){side.RefreshSide?.Invoke();return;}
        if(Current==target.Owner){
            if(transcript)ShowChat(position);
            else UpdateSend();
        }
        RefreshPopout(target.Owner);
    }

    async Task SendNext(FollowTarget target,bool resume=false)
    {
        var chat=target.State;
        if(editingQueue.Contains(chat) || chat.FollowUps.Count==0 || Active(chat.Turns)!=null || (!resume && chat.QueuePaused))return;
        if(resume && useBasalt && selected==null && !connecting)await Connect();
        if(chat.FollowUps.Count==0 || Active(chat.Turns)!=null)return;
        if(!Usable(target) || !useBasalt || selected==null || connecting || windowSends.Contains(target.Owner)){
            chat.QueuePaused=true;
            RefreshFollowUps(target);
            if(resume && !closing)desktop.Notice(this,"Open the chat and connect a model to resume.","Queue paused");
            return;
        }
        var next=chat.FollowUps[0];
        chat.QueuePaused=false;
        chat.FollowUps.RemoveAt(0);
        chat.Turns.Add(next);
        if(!chat.Temporary && !Save()){
            chat.Turns.RemoveAt(chat.Turns.Count-1);
            chat.FollowUps.Insert(0,next);
            chat.QueuePaused=true;
            RefreshFollowUps(target);
            return;
        }
        await Generate(chat.Turns,target.Side,target.Owner);
    }
}
