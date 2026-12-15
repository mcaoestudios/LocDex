using System.Runtime.InteropServices;

namespace LocDex;

// Each capture has its own recurrent state. RNNoise accepts 10 ms blocks of
// 48 kHz mono, with float samples in signed PCM16 units.
internal sealed class SpeechCleaner : IDisposable
{
    const int Block=480;
    [DllImport("rnnoise",CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    static extern IntPtr rnnoise_create(IntPtr model);
    [DllImport("rnnoise",CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    static extern float rnnoise_process_frame(IntPtr state,[Out] float[] output,[In] float[] input);
    [DllImport("rnnoise",CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    static extern void rnnoise_destroy(IntPtr state);

    IntPtr state;
    readonly float[] input=new float[Block],filtered=new float[Block],delay=new float[Block];
    readonly float[] history=new float[Block+36];
    readonly bool enhanced;
    float gain=1;
    float baseline;
    int stableFrames;
    static readonly float[] Kernel=LowPass();

    public SpeechCleaner(string mode)
    {
        enhanced=mode=="Enhanced";
        state=rnnoise_create(IntPtr.Zero);
        if(state==IntPtr.Zero)throw new InvalidOperationException("Could not start microphone noise suppression.");
    }

    // Windowed sinc anti-alias filter for 48 -> 16 kHz decimation.
    static float[] LowPass()
    {
        const double cutoff=7000d/48000;
        var taps=new float[37];
        for(int k=-18;k<=18;k++){
            double sinc=k==0?2*cutoff:Math.Sin(2*Math.PI*cutoff*k)/(Math.PI*k);
            taps[k+18]=(float)(sinc*(.54+.46*Math.Cos(Math.PI*k/18)));
        }
        float sum=taps.Sum();
        for(int k=0;k<taps.Length;k++)taps[k]/=sum;
        return taps;
    }

    internal float[] Process(float[] source,out bool speech)
    {
        ObjectDisposedException.ThrowIf(state==IntPtr.Zero,this);
        speech=false;
        // A steady motor tone can score as voiced. Check the raw level before
        // applying gain and reopen immediately when speech changes the level.
        float raw=0;
        foreach(float value in source)raw+=value*value;
        raw=MathF.Sqrt(raw/Math.Max(1,source.Length));
        if(Math.Abs(raw-baseline)>.09f*baseline){
            baseline=raw;stableFrames=1;
        }
        else stableFrames++;
        bool steady=stableFrames>=4;
        var result=new float[(source.Length+2)/3];
        for(int start=0;start<source.Length;start+=Block)
        {
            int count=Math.Min(Block,source.Length-start);
            for(int i=0;i<Block;i++)input[i]=i<count?source[start+i]*32768:0;
            float probability=rnnoise_process_frame(state,filtered,input);
            bool voiced=!steady && probability>=(enhanced?.55f:.35f);
            speech|=voiced;
            float power=0;
            for(int i=0;i<Block;i++)
            {
                // Standard retains some of the original, aligned to RNNoise's one-frame delay.
                float sample=filtered[i]/32768;
                if(!enhanced)sample=.82f*sample+.18f*delay[i];
                delay[i]=input[i]/32768;
                history[36+i]=sample;
                power+=sample*sample;
            }
            float rms=MathF.Sqrt(power/Block);
            float target=voiced?Math.Clamp(.07f/Math.Max(.001f,rms),.45f,4f):1;
            float next=gain+(target-gain)*(target<gain?.24f:.06f);
            for(int i=0;i<count;i+=3)
            {
                float sample=0;
                for(int j=0;j<Kernel.Length;j++)sample+=Kernel[j]*history[i+j];
                result[(start+i)/3]=Math.Clamp(sample*(gain+(next-gain)*i/Block),-.98f,.98f);
            }
            gain=next;
            Array.Copy(history,Block,history,0,36);
        }
        if(steady){
            gain=1;
            for(int i=0;i<result.Length;i++)result[i]*=enhanced?.025f:.08f;
        }
        return result;
    }

    public void Dispose()
    {
        if(state!=IntPtr.Zero)rnnoise_destroy(state);
        state=IntPtr.Zero;
    }
}
