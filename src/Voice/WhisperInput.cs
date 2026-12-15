using System.IO;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Channels;
using NAudio.Wave;
using Whisper.net;

namespace LocDex;

// One CPU decoder per voice session. Dictation keeps recording between chunks.
// Voice chat closes capture before the request goes to the user's selected model.
internal sealed class WhisperInput(bool conversation) : WindowsSpeech
{
    internal static bool Supported=>PlatformSupported && RuntimeChecks.CanTranscribe;
    internal static bool PlatformSupported=>OperatingSystem.IsWindowsVersionAtLeast(10,0,22000) &&
        Avx2.IsSupported && Fma.IsSupported && (X86Base.CpuId(1,0).Ecx & (1<<29))!=0;
    const int Rate=16000;
    WhisperFactory? factory;
    WhisperProcessor? decoder;
    WaveInEvent? microphone;
    internal string Suppression {get;set;}="Standard";
    SpeechCleaner? cleaner;
    Channel<float[]>? capture;
    CancellationTokenRegistration finishCapture;
    internal override bool Pending=>capture!=null && !capture.Reader.Completion.IsCompleted;

    void Load()
    {
        if(decoder!=null)return;
        string path=Path.Combine(AppContext.BaseDirectory,"Assets","ggml-base.en-q5_1.bin");
        if(!File.Exists(path))throw new FileNotFoundException("Run LocDex setup to repair the bundled Whisper Base model.");
        factory=WhisperFactory.FromPath(path,new WhisperFactoryOptions{UseGpu=false});
        decoder=factory.CreateBuilder().WithLanguage("en").WithNoContext()
            .WithThreads(Math.Clamp(Environment.ProcessorCount/2,1,4))
            .WithTemperature(0).WithTemperatureInc(0).Build();
    }

    void OpenInput(CancellationToken finish)
    {
        if(capture!=null)return;
        if(Suppression!="Off")cleaner=new SpeechCleaner(Suppression);
        int rate=cleaner==null?Rate:48000;
        var pipe=capture=Channel.CreateBounded<float[]>(1500);
#if FLOW_TEST
        if(TestWave!=null){
            if(TestWave.Position==TestWave.Length){pipe.Writer.TryComplete();return;}
            using var reader=new WaveFileReader(TestWave);
            var samples=new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(reader.ToSampleProvider(),rate);
            var data=new float[rate/25];
            while(samples.Read(data,0,data.Length)>0){pipe.Writer.TryWrite(data);data=new float[rate/25];}
            pipe.Writer.TryComplete();
            return;
        }
#endif
        microphone=new WaveInEvent{DeviceNumber=-1,WaveFormat=new WaveFormat(rate,16,1),BufferMilliseconds=40,NumberOfBuffers=4};
        microphone.DataAvailable+=(_,e)=>{
            var frame=new float[e.BytesRecorded/2];
            for(int i=0;i<frame.Length;i++)frame[i]=BitConverter.ToInt16(e.Buffer,i*2)/32768f;
            if(!pipe.Writer.TryWrite(frame))pipe.Writer.TryComplete(new IOException("Dictation could not keep up. Try a shorter passage."));
        };
        microphone.RecordingStopped+=(_,e)=>pipe.Writer.TryComplete(e.Exception);
        microphone.StartRecording();
        var mic=microphone;
        finishCapture=finish.Register(()=>{
            try{mic.StopRecording();}
            catch(Exception e){pipe.Writer.TryComplete(e);}
        });
    }

    void CloseInput()
    {
        finishCapture.Dispose();
        var mic=microphone;
        microphone=null;capture=null;
        cleaner?.Dispose();cleaner=null;
        mic?.Dispose();
    }

    internal override Task<string> Listen(Action<int> level,CancellationToken cancel,CancellationToken finish)=>Task.Run(async ()=>{
        cancel.ThrowIfCancellationRequested();
        OpenInput(finish);
        try
        {
            Load();
            var result=new StringBuilder();
            while(true)
            {
                var slice=new SpeechSlice(conversation);
                var reader=capture!.Reader;
                while(await reader.WaitToReadAsync(cancel).ConfigureAwait(false))
                {
                    cancel.ThrowIfCancellationRequested();
                    if(!reader.TryRead(out var input))continue;
                    bool voiced=true;
                    if(cleaner!=null)input=cleaner.Process(input,out voiced);
                    if(slice.Push(input,level,voiced))break;
                }
                if(conversation && !slice.Split)CloseInput();
                var samples=slice.Samples;
                if(samples.Length!=0){
                    var chunk=new StringBuilder();
                    await foreach(var segment in decoder!.ProcessAsync(samples,cancel).ConfigureAwait(false))
                        chunk.Append(segment.Text);
                    cancel.ThrowIfCancellationRequested();
                    string text=chunk.ToString().Trim();
                    if(text.Length!=0){
                        if(result.Length!=0)result.Append(' ');
                        result.Append(text);
                    }
                }
                if(!(slice.Split && conversation) && !(finish.IsCancellationRequested && Pending))break;
            }
            return result.ToString();
        }
        finally{if(conversation || cancel.IsCancellationRequested)CloseInput();}
    },cancel);

    internal override void Release()
    {
        try{CloseInput();}
        finally{base.Release();decoder?.Dispose();factory?.Dispose();}
    }

    // Retain a short lead-in so a clipped consonant doesn't change the first word.
    internal sealed class SpeechSlice(bool conversation)
    {
        readonly Queue<float[]> lead=[];
        readonly List<float> audio=[];
        int elapsed,speech,quiet;
        double floor=.0015;
        internal bool Split {get;private set;}
        internal float[] Samples=>speech<Rate/8?[]:audio.ToArray();
        internal bool Push(float[] samples,Action<int> level,bool voiced=true)
        {
            double sum=0;
            foreach(var value in samples)sum+=value*value;
            double rms=Math.Sqrt(sum/Math.Max(1,samples.Length));
            level(Math.Min(100,(int)(rms*950)));
            elapsed+=samples.Length;
            bool audible=voiced && rms>Math.Max(.006,floor*3);
            if(!audible)floor=.95*floor+.05*Math.Min(.006,rms);
            if(speech==0 && !audible)
            {
                lead.Enqueue(samples);
                if(lead.Count>8)lead.Dequeue();
                return elapsed>=Rate*20;
            }
            while(lead.TryDequeue(out var frame))audio.AddRange(frame);
            audio.AddRange(samples);
            if(audible){speech+=samples.Length;quiet=0;}
            else quiet+=samples.Length;
            if(quiet>=Rate*(conversation?.72:.48)){
                if(speech>=Rate/8)return true;
                audio.Clear();speech=quiet=0;
            }
            Split=audio.Count>=Rate*(conversation?24:6);
            return Split;
        }
    }
}
