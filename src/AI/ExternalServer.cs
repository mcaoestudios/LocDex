using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace LocDex;

// Only used for an explicit external Stop AI click. Never attach the process to ownedEngine.
internal static class ExternalServer
{
    [DllImport("advapi32.dll",SetLastError=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool OpenProcessToken(SafeProcessHandle process,uint access,out SafeAccessTokenHandle token);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr CommandLineToArgvW(string command,out int count);
    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr LocalFree(IntPtr ptr);

    static string[] Arguments(string command){
        var ptr=CommandLineToArgvW(command,out int count);
        if(ptr==IntPtr.Zero)return [];
        try{
            return Enumerable.Range(0,count).Select(i=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr,i*IntPtr.Size))??"").ToArray();
        }finally{LocalFree(ptr);}
    }

    internal static bool ServerCommand(string engine,string image,string[] args){
        if(args.Length<2)return false;
#if FLOW_TEST
        if(Environment.GetEnvironmentVariable("LOCDEX_ESP_FIXTURE")=="1" &&
            image.Equals(Path.Combine(AppContext.BaseDirectory,"LocDex.exe"),StringComparison.OrdinalIgnoreCase) &&
            args.Contains("--config"))return true;
#endif
        string exe=Path.GetFileName(image).ToLowerInvariant();
        if(exe==engine.ToLowerInvariant()+".exe")return args[1]=="serve";
        if(exe is not ("python.exe" or "pythonw.exe" or "python3.exe"))return false;
        int i=1;
        while(i<args.Length && args[i] is "-B" or "-u" or "-I" or "-E" or "-s")i++;
        if(i>=args.Length)return false;
        if(args[i]=="-m"){
            if(++i>=args.Length || args[i]!="serve.server")return false;
        }else if(!args[i].Replace('/','\\').EndsWith(@"\serve\server.py",StringComparison.OrdinalIgnoreCase) &&
            args[i].Replace('/','\\')!=@"serve\server.py")return false;
        int kind=Array.IndexOf(args,"--engine",i+1);
        if(kind>=0)return kind+1<args.Length && args[kind+1].Equals(engine,StringComparison.OrdinalIgnoreCase);
        int bin=Array.IndexOf(args,"--engine-bin",i+1);
        if(bin>=0)return bin+1<args.Length && Path.GetFileName(args[bin+1]).Equals(engine+".exe",StringComparison.OrdinalIgnoreCase);
        return args.Skip(i+1).Contains("--config");
    }

    // No guesses from the model name, port alone or a PID supplied by an HTTP response.
    internal static int Listener(int port){
        var owners=new List<int>();
        if(!PcSetup.Query("StandardCimv2",$"SELECT LocalAddress,OwningProcess FROM MSFT_NetTCPConnection WHERE State=2 AND LocalPort={port}",row=>{
            string address=(string)row.Properties_.Item("LocalAddress").Value;
            if(address=="127.0.0.1")owners.Add((int)row.Properties_.Item("OwningProcess").Value);
            else if(address is "0.0.0.0" or "::")owners.Add(-1);
        }))throw new InvalidOperationException("Windows could not verify the server port.");
        return owners.Count switch{0=>0,1=>owners[0],_=>-1};
    }

    internal static Process Open(string engine,int port){
        int pid=Listener(port);
        if(pid<=0 || pid==Environment.ProcessId)throw new InvalidOperationException();
        var process=Process.GetProcessById(pid);
        try{
            using var current=Process.GetCurrentProcess();
            if(process.SessionId!=current.SessionId || !OpenProcessToken(process.SafeHandle,8,out var token))
                throw new InvalidOperationException();
            using(token)
            using(var owner=new WindowsIdentity(token.DangerousGetHandle()))
            using(var user=WindowsIdentity.GetCurrent())
                if(user.User==null || user.User!=owner.User)throw new InvalidOperationException();
            string? command=null;
            if(!PcSetup.Query("cimv2",$"SELECT CommandLine FROM Win32_Process WHERE ProcessId={pid}",
                    row=>command=(string?)row.Properties_.Item("CommandLine").Value) ||
                string.IsNullOrWhiteSpace(command) || process.MainModule?.FileName is not {} image ||
                !ServerCommand(engine,image,Arguments(command)) || process.HasExited)
                throw new InvalidOperationException();
            return process;
        }catch{process.Dispose();throw;}
    }
    internal static Process OpenForUpdate(EngineProfile profile){
        var process=Open("Basalt",profile.Port);
        try{
            string? command=null;
            if(!PcSetup.Query("cimv2",$"SELECT CommandLine FROM Win32_Process WHERE ProcessId={process.Id}",
                row=>command=(string?)row.Properties_.Item("CommandLine").Value) || command==null)
                throw new IOException("Could not verify the Basalt startup command.");
            var args=Arguments(command);
            int config=Array.IndexOf(args,"--config");
            if(config<0 || config+1>=args.Length ||
               !Path.GetFullPath(args[config+1]).Equals(Path.GetFullPath(profile.Config),StringComparison.OrdinalIgnoreCase))
                throw new IOException("The running Basalt uses another profile. Stop it in the app that started it.");
            return process;
        }catch{process.Dispose();throw;}
    }}
