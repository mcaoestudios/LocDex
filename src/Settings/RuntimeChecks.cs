using System.Diagnostics;
using System.IO;
using Microsoft.Web.WebView2.Core;

namespace LocDex;

// Only check optional components at setup or when their feature is used.
internal sealed record RuntimeChecks(bool Recognition,bool Playback,bool Browser)
{
    internal const string VoiceHelp="Install or repair Microsoft Visual C++ v14 (x64) in Settings → Help → System status, then reopen LocDex.";
    internal const string BrowserHelp="Install Microsoft Edge WebView2 Runtime in Settings → Help → System status, then reopen LocDex.";
    internal const string VoiceUrl="https://aka.ms/vc14/vc_redist.x64.exe";
    internal const string BrowserUrl="https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download";

    static bool Available(string name)=>File.Exists(Path.Combine(Environment.SystemDirectory,name)) ||
        File.Exists(Path.Combine(AppContext.BaseDirectory,name));

    // Dependencies of the x64 Whisper / RNNoise and ONNX Runtime binaries.
    internal static (bool Recognition,bool Playback) Speech(Func<string,bool> exists){
        bool common=exists("vcruntime140.dll") && exists("vcruntime140_1.dll") && exists("msvcp140.dll");
        return (common && exists("vcomp140.dll"),common && exists("msvcp140_1.dll"));
    }
    internal static bool CanTranscribe=>Speech(Available).Recognition;
    internal static bool CanSpeak=>Speech(Available).Playback;
    internal static bool HasBrowser(){
        try{return !string.IsNullOrWhiteSpace(CoreWebView2Environment.GetAvailableBrowserVersionString());}
        catch(Exception ex) when(ex is not OutOfMemoryException){return false;}
    }
    internal static RuntimeChecks Detect(){
        var speech=Speech(Available);
        return new(speech.Recognition,speech.Playback,HasBrowser());
    }
    internal string Missing(bool whisper){
        var items=new List<string>();
        if(!Playback || (whisper && !Recognition))items.Add("Visual C++ x64 for voice");
        if(!Browser)items.Add("WebView2 for browsing");
        return string.Join(" and ",items);
    }
}

public partial class Shell
{
    void ShowRuntimeOptions(){
        var state=RuntimeChecks.Detect();
        void Open(string url){
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch(Exception){desktop.Notice(this,"Open this Microsoft link in your browser:\n"+url,"Runtime setup");}
        }
        if(!state.Playback || (WhisperInput.PlatformSupported && !state.Recognition))
            Option("Voice runtime","Microsoft Visual C++ v14 x64 files are missing. Download the Microsoft installer, run it, then reopen LocDex. Text chat still works.",
                "Download x64",()=>Open(RuntimeChecks.VoiceUrl));
        else Option("Voice runtime","Microsoft Visual C++ files for speech on this PC.","Detected");
        if(!state.Browser)
            Option("WebView2 Runtime","Web research and web tabs need Microsoft Edge WebView2. Install the Evergreen Runtime, then reopen LocDex.",
                "Get WebView2",()=>Open(RuntimeChecks.BrowserUrl));
        else Option("WebView2 Runtime","Available for web research and web tabs.","Detected");
    }
}
