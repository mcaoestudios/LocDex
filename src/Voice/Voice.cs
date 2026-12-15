using System.Windows;
using System.Windows.Controls;

namespace LocDex;

public partial class Shell
{
    sealed class VoiceSession(Chat chat,bool conversation)
    {
        internal readonly Chat Owner=chat;
        internal readonly bool Conversation=conversation;
        internal readonly CancellationTokenSource Finish=new();
        internal CancellationTokenSource? Input,Output;
        internal TaskCompletionSource? Resume;
        internal Action<string>? Receive;
        internal bool Muted,Quiet,Generating;
        internal string Draft="";
        internal int Start,Length;
    }
    VoiceSession? voice;
    Chat? voiceChat=>voice?.Owner;
    WindowsSpeech speech=new();
    bool explainedVoice;
    void VoiceStageChanged(object sender,DependencyPropertyChangedEventArgs e)
    {
        if(!VoiceStage.IsVisible && voice?.Conversation==true)StopVoice();
    }

    void VoiceMenu(Button anchor)
    {
        Dismiss();
        var list=new StackPanel{MinWidth=258};
        list.Children.Add(new TextBlock{Text="Kokoro voices",Margin=new(10,6,10,8),Foreground=Paint("#ACACAC")});
        Button? active=null,selected=null;
        CancellationTokenSource? playing=null;
        void State(Button button,string label,bool on)
        {
            button.Content=on?"\uE71A":"\uE768";
            button.ToolTip=(on?"Stop ":"Preview ")+label;
            System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);
        }
        void Stop()
        {
            playing?.Cancel();
            if(active!=null)State(active,(string)active.Tag,false);
            active=null;
            playing=null;
        }
        foreach(var (id,label) in Kokoro.Voices){
            var row=new DockPanel();
            var preview=new Button{FontFamily=new("Segoe Fluent Icons"),Width=34,Tag=label};
            State(preview,label,false);
            preview.Click+=async (_,_)=>{
                bool same=active==preview;
                Stop();
                if(same)return;
                using var source=playing=new CancellationTokenSource();
                active=preview;
                State(preview,label,true);
                try{await speech.Preview(id,source.Token);}
                catch(Exception) when(source.IsCancellationRequested){}
                catch(Exception e){desktop.Notice(this,e.Message,"Voice preview unavailable");}
                finally{
                    if(playing==source){
                        playing=null;
                        active=null;
                        State(preview,label,false);
                    }
                }
            };
            DockPanel.SetDock(preview,Dock.Right);
            row.Children.Add(preview);
            var pick=new Button{Content=label,HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new(0,0,4,0)};
            if(Kokoro.Label(library.SpeechVoice)==label){
                selected=pick;
                pick.Background=Paint("#414141");
                System.Windows.Automation.AutomationProperties.SetName(pick,label+", selected");
            }
            pick.Click+=(_,_)=>{Stop();Dismiss();Change(()=>library.SpeechVoice=id);};
            row.Children.Add(pick);
            list.Children.Add(row);
        }
        ShowPicker(anchor,list);
        flyout!.Closed+=(_,_)=>Stop();
        selected?.Focus();
    }

    void DictateClick(object sender,RoutedEventArgs e)
    {
        if(voice==null){_ = RunVoice(false);return;}
        if(!voice.Conversation){EndVoice(sender,e);return;}
        voice.Muted=!voice.Muted;
        DictateButton.Content=voice.Muted?"\uE74F":"\uE720";
        DictateButton.ToolTip=voice.Muted?"Unmute microphone":"Mute microphone";
        if(voice.Muted)voice.Input?.Cancel();
        else voice.Resume?.TrySetResult();
    }
    void TalkClick(object sender,RoutedEventArgs e)
    {
        if(voice!=null){StopVoice(true);return;}
        _=RunVoice(true);
    }
    void SkipSpeech(object sender,RoutedEventArgs e)=>voice?.Output?.Cancel();
    void MuteOutput(object sender,RoutedEventArgs e)
    {
        if(voice is not {} v)return;
        v.Quiet=!v.Quiet;
        VoiceAudio.Content=v.Quiet?"\uE74F":"\uE767";
        VoiceAudio.ToolTip=v.Quiet?"Unmute voice audio":"Mute voice audio";
        if(v.Quiet)v.Output?.Cancel();
    }
    void EndVoice(object sender,RoutedEventArgs e)
    {
        if(voice is {Conversation:false} v){
            VoiceStatus.Text="Finishing dictation…";
            v.Finish.Cancel();
        }
        else StopVoice();
    }
    void CancelVoice(object sender,RoutedEventArgs e)=>StopVoice(true);

    void StopVoice(bool discard=false)
    {
        if(voice is not {} v)return;
        voice=null;
        v.Input?.Cancel();v.Output?.Cancel();v.Resume?.TrySetResult();
        if(v.Generating)Active(v.Owner.Turns)?.Stop();
        if(discard && !v.Conversation && ReferenceEquals(Current,v.Owner)){
            Prompt.Text=v.Draft;Prompt.Select(v.Start,v.Length);
        }
        Prompt.IsReadOnly=false;
        VoiceStage.Visibility=Visibility.Collapsed;
        Home.Visibility=Visibility.Visible;
        VoiceBar.Visibility=Visibility.Collapsed;
        DictateButton.Content="\uE720";DictateButton.ToolTip="Dictate (Ctrl+Shift+D)";
        TalkButton.ToolTip="Start voice conversation";
        AddButton.IsEnabled=ModelButton.IsEnabled=true;
        Send.Visibility=Visibility.Visible;
        UpdateSend();
    }

    async Task RunVoice(bool conversation)
    {
        if(voice!=null || archiveSource!=null || inSettings || copying || connecting || BusyChat(Current) || windowSends.Contains(Current))return;
        if(conversation)
        {
            if(!useBasalt || selected==null){desktop.Notice(this,"Choose a connected local model first.","Voice chat");return;}
            if(!RuntimeChecks.CanSpeak){desktop.Notice(this,RuntimeChecks.VoiceHelp,"Spoken replies unavailable");return;}
            if(Prompt.Text.Length>0 || pending.Count>0){desktop.Notice(this,"Send or clear the existing draft and attachments before starting voice chat.","Voice chat");return;}
            if(!explainedVoice && !desktop.Confirm(this,"LocDex will listen on your default microphone, send each spoken turn to the local model and read replies aloud. Transcripts follow this chat’s history settings. No audio files are saved. Tools are off for voice turns. Press Esc to end.","Start voice chat?"))return;
            explainedVoice=true;
        }
        var chat=Current;
        var device=speech.CreateSession(conversation);
        if(device is WhisperInput whisper)whisper.Suppression=library.NoiseSuppression;
        var v=voice=new VoiceSession(chat,conversation){Draft=Prompt.Text,Start=Prompt.SelectionStart,Length=Prompt.SelectionLength};
        VoiceEnd.Content=conversation?"End":"Finish";
        VoiceEnd.ToolTip=conversation?"End voice chat (Esc)":"Finish dictation (Ctrl+Shift+D)";
        VoiceCancel.Visibility=conversation?Visibility.Collapsed:Visibility.Visible;
        VoiceAudio.Visibility=conversation?Visibility.Visible:Visibility.Collapsed;
        VoiceAudio.Content="\uE767";VoiceAudio.ToolTip="Mute voice audio";
        DictateButton.ToolTip=conversation?"Mute microphone":"Finish dictation";
        TalkButton.ToolTip=conversation?"End voice chat":"Cancel dictation";
        VoiceBar.Visibility=Visibility.Visible;
        VoiceSkip.Visibility=Send.Visibility=Visibility.Collapsed;
        AddButton.IsEnabled=ModelButton.IsEnabled=false;
        Prompt.IsReadOnly=true;
        if(conversation)
        {
            VoiceStage.Visibility=Visibility.Visible;
            Home.Visibility=Visibility.Collapsed;
            OrbMic.Focus();
            device.OnAmplitude=level=>Dispatcher.InvokeAsync(()=>{
                if(voice==v && v.Output!=null)Orb.Pulse(level);
            });
        }
        int caret=v.Start,length=v.Length;
        try
        {
            while(voice==v && (!v.Finish.IsCancellationRequested || device.Pending))
            {
                if(v.Muted)
                {
                    VoiceStatus.Text="Microphone muted";
                    Orb.SetPhase(VoiceOrb.Phase.Muted);
                    v.Resume=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    await v.Resume.Task;
                    continue;
                }
                VoiceStatus.Text=conversation?"Listening…":"Dictating…";
                if(conversation)Orb.SetPhase(VoiceOrb.Phase.Listening);
                string text;
                using(var input=v.Input=new())
                {
                    try
                    {
                        text=await device.Listen(level=>Dispatcher.InvokeAsync(()=>{
                            if(voice!=v || v.Input!=input)return;
                            if(conversation)Orb.Pulse(level/55d);
                            else MicLevel.Value=level;
                        }),input.Token,v.Finish.Token);
                    }
                    catch(OperationCanceledException) when(input.IsCancellationRequested){continue;}
                    finally{v.Input=null;if(voice==v)MicLevel.Value=0;}
                }
                if(voice!=v || !ReferenceEquals(chat,Current))return;
                if(v.Muted)continue;
                if(string.IsNullOrWhiteSpace(text))break;
                if(!conversation)
                {
                    string prefix=caret>0 && !char.IsWhiteSpace(Prompt.Text[caret-1])?" ":"";
                    string suffix=caret+length<Prompt.Text.Length && !char.IsWhiteSpace(Prompt.Text[caret+length])?" ":"";
                    Prompt.Select(caret,length);
                    Prompt.SelectedText=prefix+text+suffix;
                    caret+=prefix.Length+text.Length;length=0;
                    Prompt.CaretIndex=caret;
                    continue;
                }
                if(Prompt.Text.Length>0 || pending.Count>0 || Active(chat.Turns)!=null || selected==null || connecting)break;
                int before=chat.Turns.Count;
                Prompt.Text=text;
                VoiceStatus.Text="Thinking…";
                Orb.SetPhase(VoiceOrb.Phase.Thinking);
                await SpeakTurn(v,device,before);
                if(voice!=v || chat.Turns.Count!=before+2 || chat.Turns[^1].Model==null)break;
                // Let the speaker tail decay before reopening the microphone.
                if(voice==v && device is WhisperInput {Suppression:not "Off"})await Task.Delay(180);
            }
        }
        catch(Exception ex)
        {
            if(voice==v){
                StopVoice();
                desktop.Notice(this,ex.Message+"\n\nCheck Windows microphone access, audio devices and Settings → Help → System status.","Voice unavailable");
            }
        }
        finally
        {
            if(voice==v){StopVoice();Prompt.Focus();}
            v.Finish.Dispose();
            await Task.Run(device.Release);
        }
    }

    async Task SpeakTurn(VoiceSession v,WindowsSpeech device,int before)
    {
        using var output=v.Output=new CancellationTokenSource();
        var stream=System.Threading.Channels.Channel.CreateUnbounded<string>();
        string name=library.SpeechVoice;
        if(!v.Quiet)v.Receive=piece=>{if(!output.IsCancellationRequested)stream.Writer.TryWrite(piece);};
        else output.Cancel();
        var token=output.Token;
        async Task Speak(string sentence)
        {
            token.ThrowIfCancellationRequested();
            VoiceStatus.Text="Speaking…";
            Orb.SetPhase(VoiceOrb.Phase.Speaking);
            VoiceSkip.Visibility=Visibility.Visible;
            await device.Say(sentence,name,token);
        }
        async Task ReadReply()
        {
            var segments=new SpeechSentences();
            try{
                while(true){
                    var available=stream.Reader.WaitToReadAsync(token).AsTask();
                    // Give decimals and URLs a brief chance to continue after a period.
                    if(segments.AtBoundary && await Task.WhenAny(available,Task.Delay(140,token))!=available)
                        foreach(var sentence in segments.Push("",true))await Speak(sentence);
                    if(!await available)break;
                    while(stream.Reader.TryRead(out var delta)){
                        token.ThrowIfCancellationRequested();
                        foreach(var sentence in segments.Push(delta))await Speak(sentence);
                    }
                }
                foreach(var sentence in segments.Push("",true))await Speak(sentence);
            }catch(OperationCanceledException) when(token.IsCancellationRequested){}
            finally{
                try{await device.Drain();}
                catch(OperationCanceledException) when(token.IsCancellationRequested){}
                if(voice==v){
                    VoiceSkip.Visibility=Visibility.Collapsed;
                    if(v.Generating){
                        VoiceStatus.Text="Thinking…";
                        Orb.SetPhase(VoiceOrb.Phase.Thinking);
                    }
                }
            }
        }
        v.Generating=true;
        var playback=ReadReply();
        try{await SubmitAsync(true);}
        finally{
            v.Generating=false;
            v.Receive=null;
            stream.Writer.TryComplete();
            var turns=v.Owner.Turns;
            if(voice!=v || turns.Count!=before+2 || turns[^1].Model==null)output.Cancel();
            try{await playback;}
            finally{v.Output=null;}
        }
    }
}
