using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace LocDex;

internal sealed class CommandSessions
{
    internal record Record(string Id,string Conversation,string Root,string Command,bool Unrestricted,int TimeoutMinutes,string Token){
        public int HostPid {get;set;}
        public long HostStart {get;set;}
        public int ProcessPid {get;set;}
        public long ProcessStart {get;set;}
        public string State {get;set;}="Starting";
        public int? ExitCode {get;set;}
        public string Output {get;set;}="";
        public bool Truncated {get;set;}
    }
    internal record Control(string Token,string Action,string? Text=null);
    readonly string conversation,root;
    readonly int timeoutMinutes;
    static string Folder=>AppPaths.Child(AppPaths.Home,"CommandSessions");
    static string Filename(string id){
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("Invalid command session ID.");
        string file=AppPaths.Child(Folder,id+".json");AppPaths.CheckParents(file);return file;
    }
    static Record Load(string id){
        string file=Filename(id);
        if(new FileInfo(file).Length>524288)throw new InvalidDataException("Command record exceeds its limit.");
        var value=JsonSerializer.Deserialize<Record>(File.ReadAllText(file))??throw new InvalidDataException("Invalid command record.");
        if(value.Id!=id || !Guid.TryParseExact(value.Conversation,"N",out _) || string.IsNullOrWhiteSpace(value.Root) || !Path.IsPathFullyQualified(value.Root) || value.Token?.Length!=64)
            throw new InvalidDataException("Command record identity is invalid.");
        return value;
    }
    static void Save(Record value){
        Directory.CreateDirectory(Folder);string file=Filename(value.Id),temporary=file+".tmp";
        AppPaths.CheckParents(temporary);
        File.WriteAllText(temporary,JsonSerializer.Serialize(value),new UTF8Encoding(false));
        File.Move(temporary,file,true);
    }
    internal CommandSessions(string? project=null,string? owner=null,int timeout=15){root=project??"";conversation=owner??Guid.NewGuid().ToString("N");timeoutMinutes=timeout;}
    Record Owned(string id){var value=Load(id);if(value.Conversation!=conversation || !string.Equals(value.Root,root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Command belongs to another conversation or project.");return value;}
    static bool Alive(int pid,long ticks){
        if(pid<=0 || ticks<=0)return false;
        try{using var process=Process.GetProcessById(pid);return !process.HasExited && process.StartTime.ToUniversalTime().Ticks==ticks;}
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){return false;}
    }
    internal bool RequiresExternalAccess(string id)=>Owned(id).Unrestricted;
    internal async Task<(string State,string Text)> Start(string command,bool unrestricted,CancellationToken ct){
        if(!unrestricted)command=ProjectCommandScope.Check(root,command);
        var existing=Records().ToArray();
        if(existing.Count(value=>Alive(value.HostPid,value.HostStart))>=4)return("Failed","Four command hosts are active. Poll or stop an existing session first.");
        var value=new Record(Guid.NewGuid().ToString("N"),conversation,root,command,unrestricted,timeoutMinutes,Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        Save(value);
        string executable=Environment.ProcessPath??throw new IOException("Cannot locate LocDex executable.");
        var start=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=AppContext.BaseDirectory};
        if(Path.GetFileNameWithoutExtension(executable).Equals("dotnet",StringComparison.OrdinalIgnoreCase))start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--command-host");start.ArgumentList.Add(value.Id);
        using var process=Process.Start(start)??throw new IOException("Could not start command host.");
        for(int attempt=0;attempt<15;attempt++){
            ct.ThrowIfCancellationRequested();await Task.Delay(100,ct);
            if(Load(value.Id).HostPid>0)break;
            if(process.HasExited)break;
        }
        return await Poll(value.Id,ct);
    }
    IEnumerable<Record> Records(){
        if(!Directory.Exists(Folder))yield break;
        AppPaths.CheckParents(Folder);
        foreach(string file in Directory.EnumerateFiles(Folder,"*.json")){
            Record? value=null;
            try{value=Load(Path.GetFileNameWithoutExtension(file));}catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException){}
            if(value?.Conversation==conversation && string.Equals(value.Root,root,StringComparison.OrdinalIgnoreCase))yield return value;
        }
    }
    internal string Describe(){var records=Records().Take(30).ToArray();return records.Length==0?"No saved command sessions in this conversation.":string.Join("\n",records.Select(value=>Format(value)));}
    internal string[] Ids()=>Records().Select(value=>value.Id).ToArray();
    static string Format(Record value){
        string state=value.State;
        if(state is "Starting" or "Running"){
            if(!Alive(value.HostPid,value.HostStart))state=Alive(value.ProcessPid,value.ProcessStart)?"Process still running; command host unavailable. Input/stop cannot reconnect safely.":"Interrupted or exited while disconnected; exit status unknown.";
        }
        return "Command session "+value.Id+" · "+state+(value.ExitCode.HasValue?" · Exit "+value.ExitCode:"")+"\n"+value.Output+(value.Truncated?"\n[Earlier output discarded at the 64 KiB capture limit.]":"");
    }
    internal Task<(string State,string Text)> Poll(string id,CancellationToken ct)=>ControlSession(id,"poll",null,ct);
    internal async Task<(string State,string Text)> ControlSession(string id,string action,string? text,CancellationToken ct){
        var value=Owned(id);
        if(action=="input" && !value.Unrestricted)ProjectCommandScope.Check(value.Root,text??"");
        if(value.State is "Completed" or "Stopped" or "Failed")return(value.State=="Completed" && value.ExitCode!=0?"Failed":value.State,Format(value));
        if(!Alive(value.HostPid,value.HostStart))return("Unavailable",Format(value));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try{
            using var pipe=new NamedPipeClientStream(".","LocDex-command-"+id,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(deadline.Token);
            using var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,true){AutoFlush=true};
            using var reader=new StreamReader(pipe,Encoding.UTF8,false,4096,true);
            await writer.WriteLineAsync(JsonSerializer.Serialize(new Control(value.Token,action,text)).AsMemory(),deadline.Token);
            var response=await reader.ReadLineAsync(deadline.Token)??throw new IOException("Command host disconnected.");
            if(response.Length>524288)throw new InvalidDataException("Command response exceeds its limit.");
            var current=JsonSerializer.Deserialize<Record>(response)??throw new InvalidDataException("Invalid command response.");
            if(current.Id!=id || current.Token!=value.Token)throw new InvalidDataException("Command identity mismatch.");
            return(action=="input"?"Input sent":current.State=="Completed" && current.ExitCode!=0?"Failed":current.State,Format(current));
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested){return("Unavailable","Command host did not respond. Do not rerun the command. Poll its recorded session again.");}
    }
    internal static int RunHost(string id){
        try{return Host(id).GetAwaiter().GetResult();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException){
            try{var value=Load(id);value.State="Failed";value.Output="Command host failed ("+ex.GetType().Name+"). Check the configured executable, sandbox and project access. The command was not automatically replayed.";Save(value);}catch(IOException){}
            return 1;
        }
    }
    static async Task<int> Host(string id){
        var value=Load(id);
        if(value.HostPid!=0)throw new InvalidDataException("Command host already registered. Refusing duplicate execution.");
        using var self=Process.GetCurrentProcess();value.HostPid=self.Id;value.HostStart=self.StartTime.ToUniversalTime().Ticks;Save(value);
        using var deadline=new CancellationTokenSource();if(value.TimeoutMinutes>0)deadline.CancelAfter(TimeSpan.FromMinutes(Math.Clamp(value.TimeoutMinutes,1,1440)));
        var setup=await CommandRunner.SessionInfo(value.Root,value.Unrestricted,value.Command,deadline.Token);
        using var sandbox=setup.Sandbox;
        using var process=Process.Start(setup.Info)??throw new IOException("Could not start command.");
        value.ProcessPid=process.Id;value.ProcessStart=process.StartTime.ToUniversalTime().Ticks;value.State="Running";Save(value);
        using var cancel=deadline.Token.Register(()=>{try{process.Kill(true);}catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){}});
        var gate=new object();
        async Task Capture(StreamReader reader){
            char[] buffer=new char[2048];int count;
            while((count=await reader.ReadAsync(buffer))>0)lock(gate){
                value.Output+=new string(buffer,0,count);
                if(value.Output.Length>65536){value.Output=value.Output[^65536..];value.Truncated=true;}
            }
        }
        var stdout=Capture(process.StandardOutput);var stderr=Capture(process.StandardError);
        var finished=Task.Run(async()=>{
            await process.WaitForExitAsync();await Task.WhenAll(stdout,stderr);
            lock(gate){value.ExitCode=process.ExitCode;value.State=deadline.IsCancellationRequested?"Stopped":"Completed";Save(value);}
        });
        while(!finished.IsCompleted){
            using var pipe=new NamedPipeServerStream("LocDex-command-"+id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var wait=new CancellationTokenSource();
            var connected=pipe.WaitForConnectionAsync(wait.Token);
            if(await Task.WhenAny(connected,finished)!=connected){wait.Cancel();break;}
            await connected;
            try{
                using var reader=new StreamReader(pipe,Encoding.UTF8,false,4096,true);
                using var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,true){AutoFlush=true};
                var line=await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
                if(line==null || line.Length>32768)continue;
                var request=JsonSerializer.Deserialize<Control>(line);
                if(request?.Token!=value.Token)continue;
                if(request.Action=="stop"){
                    deadline.Cancel();
                    await finished.WaitAsync(TimeSpan.FromSeconds(5));
                }
                else if(request.Action=="input"){
                    if(request.Text?.Length>16000)continue;
                    await process.StandardInput.WriteAsync(request.Text??"");await process.StandardInput.FlushAsync();
                }else if(request.Action!="poll")continue;
                string response;lock(gate){Save(value);response=JsonSerializer.Serialize(value);}
                await writer.WriteLineAsync(response);
            }catch(Exception ex) when(ex is IOException or TimeoutException or JsonException or InvalidOperationException){}
        }
        await finished;return 0;
    }
}
