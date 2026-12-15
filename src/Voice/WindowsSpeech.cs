using System.Speech.Recognition;
using System.IO;
using NAudio.Wave;

namespace LocDex;

internal class WindowsSpeech
{
    internal virtual WindowsSpeech CreateSession(bool conversation)
    {
#if FLOW_TEST
        if(TestWave!=null)return new WhisperInput(conversation){TestWave=TestWave};
#endif
        return WhisperInput.Supported?new WhisperInput(conversation):new WindowsSpeech();
    }
    internal virtual bool Pending=>false;
    Kokoro? engineVoice;
    internal virtual void Release(){engineVoice?.Dispose();engineVoice=null;}
    internal Action<double>? OnAmplitude;
#if FLOW_TEST
    internal System.IO.Stream? TestWave;
#endif
    internal virtual Task<string> Listen(Action<int> level,CancellationToken cancel,CancellationToken finish)=>Task.Run(async ()=>{
        cancel.ThrowIfCancellationRequested();
        var installed=SpeechRecognitionEngine.InstalledRecognizers();
        var language=installed.FirstOrDefault(i=>i.Culture.Equals(System.Globalization.CultureInfo.CurrentCulture))??installed.FirstOrDefault()
            ??throw new InvalidOperationException("Add speech recognition for your language in Windows language settings.");
        using var engine=new SpeechRecognitionEngine(language);
        engine.LoadGrammar(new DictationGrammar());
        engine.InitialSilenceTimeout=TimeSpan.FromSeconds(20);
        engine.EndSilenceTimeout=TimeSpan.FromSeconds(1);
        engine.EndSilenceTimeoutAmbiguous=TimeSpan.FromSeconds(1.4);
        var result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.AudioLevelUpdated+=(_,e)=>level(e.AudioLevel);
        engine.RecognizeCompleted+=(_,e)=>{
            if(e.Error!=null)result.TrySetException(e.Error);
            else if(e.Cancelled)result.TrySetCanceled();
            else result.TrySetResult(e.Result?.Text.Trim()??"");
        };
        cancel.ThrowIfCancellationRequested();
#if FLOW_TEST
        if(TestWave!=null)engine.SetInputToWaveStream(TestWave);
        else
#endif
        engine.SetInputToDefaultAudioDevice();
        engine.RecognizeAsync(RecognizeMode.Single);
        using var stop=cancel.Register(()=>engine.RecognizeAsyncCancel());
        using var done=finish.Register(()=>engine.RecognizeAsyncStop());
        return await result.Task.ConfigureAwait(false);
    },cancel);

    // Only the current clip plays while a single subsequent clip is synthesised.
    Task playback=Task.CompletedTask;
    internal Task Drain()=>playback;
#if FLOW_TEST
    internal Func<float[],CancellationToken,Task>? TestPlay;
#endif
    internal virtual Task Say(string reply,string name,CancellationToken cancel)=>Task.Run(async ()=>{
        cancel.ThrowIfCancellationRequested();
        try{
            engineVoice??=new Kokoro(name);
            foreach(var samples in engineVoice.Render(reply,cancel)){
                cancel.ThrowIfCancellationRequested();
#if FLOW_TEST
                if(TestWave!=null){
                    TestWave.SetLength(0);
                    using(var writer=new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(TestWave),new WaveFormat(24000,16,1)))
                        writer.WriteSamples(samples,0,samples.Length);
                    TestWave.Position=TestWave.Length;
                    continue;
                }
#endif
                await playback.ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
#if FLOW_TEST
                if(TestPlay!=null){playback=TestPlay(samples,cancel);continue;}
#endif
                playback=Play(samples,cancel);
            }
        }catch(Exception) when(cancel.IsCancellationRequested){throw new OperationCanceledException(cancel);}
    },cancel);

    // Pre-rendered mono 24 kHz PCM16 keeps the picker independent of the model and microphone.
    internal async Task Preview(string id,CancellationToken cancel)
    {
        if(!Kokoro.Voices.ContainsKey(id))throw new ArgumentException(nameof(id));
        var bytes=await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Assets","Kokoro","Previews",id+".pcm"),cancel);
        var clip=new float[bytes.Length/2];
        for(int i=0;i<clip.Length;i++)
            clip[i]=System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i*2))/32768f;
        cancel.ThrowIfCancellationRequested();
#if FLOW_TEST
        if(TestPlay!=null){await TestPlay(clip,cancel);return;}
#endif
        await Play(clip,cancel);
    }

    async Task Play(float[] samples,CancellationToken cancel)
    {
        var pcm=new byte[samples.Length*2];
        for(int i=0;i<samples.Length;i++)
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i*2),(short)(Math.Clamp(samples[i],-1f,1f)*32767));
        using var source=new RawSourceWaveStream(new MemoryStream(pcm),new WaveFormat(24000,16,1));
        using var output=new WaveOutEvent{DesiredLatency=90};
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped+=(_,e)=>{
            if(e.Exception!=null)done.TrySetException(e.Exception);
            else done.TrySetResult();
        };
        output.Init(source);
        cancel.ThrowIfCancellationRequested();
        output.Play();
        using var stop=cancel.Register(output.Stop);
        while(!done.Task.IsCompleted){
            int start=(int)(output.GetPosition()/2);
            double power=0;
            for(int i=start;i<Math.Min(start+960,samples.Length);i++)power+=samples[i]*samples[i];
            OnAmplitude?.Invoke(Math.Min(1,Math.Sqrt(power/960)*8));
            await Task.WhenAny(done.Task,Task.Delay(40)).ConfigureAwait(false);
        }
        await done.Task.ConfigureAwait(false);
        OnAmplitude?.Invoke(0);
    }
}
