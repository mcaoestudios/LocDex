using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace LocDex;

internal static class CommandRunner
{
    static readonly string PowerShell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
    static async Task<FileStream> OpenSandbox(string path,CancellationToken ct)
    {
        AppPaths.CheckParents(path);
        if(!File.Exists(path))throw new InvalidDataException("LocDex sandbox missing. Run Install-Sandbox.ps1 to repair it.");
        var stream=File.OpenRead(path);
        try{
            var hash=await System.Security.Cryptography.SHA256.HashDataAsync(stream,ct);
            if(Convert.ToHexString(hash)!="A7E945068D6EEE4C2F6FFBAF0E7532FB1F2FBEE787F87C967C0303D81A19B03B")
                throw new InvalidDataException("LocDex sandbox integrity check failed.");
            return stream;
        }catch{stream.Dispose();throw;}
    }

    static ProcessStartInfo ProcessInfo(string exe,string cwd)=>new(exe){
        WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
        RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),
        StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
    };

    static async Task<string> Capture(StreamReader reader,CancellationToken ct)
    {
        char[] chunk=new char[4096];
        var text=new StringBuilder();
        bool truncated=false;
        while(await reader.ReadAsync(chunk.AsMemory(),ct) is int n && n>0)
        {
            int take=Math.Min(n,65536-text.Length);
            text.Append(chunk,0,take);
            truncated|=take<n;
        }
        if(truncated)text.Append("\n[Output truncated]");
        return text.ToString();
    }

    internal record Result(int Code,string Output);
    internal static async Task<(ProcessStartInfo Info,FileStream? Sandbox)> SessionInfo(string cwd,bool unrestricted,string command,CancellationToken ct){
        if(!PcSetup.Local(cwd) || !Directory.Exists(cwd))throw new IOException("Choose a local project folder.");
        cwd=Path.GetFullPath(cwd);
        string executable=unrestricted?PowerShell:AppPaths.Child(AppPaths.Home,"Runtime","0.177.4","codex.exe");
        FileStream? sandbox=unrestricted?null:await OpenSandbox(executable,ct);
        try{
            var info=ProcessInfo(executable,cwd);
            if(!unrestricted){
                info.Environment["CODEX_HOME"]=Directory.CreateDirectory(AppPaths.Child(AppPaths.Home,"Sandbox")).FullName;
                foreach(string arg in new[]{"-c","windows.sandbox=mxc","sandbox","--include-managed-config","--permission-profile",":workspace","-C",cwd,"--",PowerShell})info.ArgumentList.Add(arg);
            }
            string encoded=Convert.ToBase64String(Encoding.UTF8.GetBytes(command));
            foreach(string arg in new[]{"-NoLogo","-NoProfile","-Command",
                "[Console]::InputEncoding=[Text.UTF8Encoding]::new($false);[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false);& ([scriptblock]::Create([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('"+encoded+"'))));$locdexCommandSucceeded=$?;if($null -ne $LASTEXITCODE){exit $LASTEXITCODE};if(!$locdexCommandSucceeded){exit 1}"})info.ArgumentList.Add(arg);
            return(info,sandbox);
        }catch{sandbox?.Dispose();throw;}
    }
    static async Task<Result> Run(ProcessStartInfo info,string input,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process=Process.Start(info)??throw new IOException();
        using var cancel=ct.Register(()=>{try{process.Kill(true);}catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException){}});
        var output=Capture(process.StandardOutput,ct);
        var error=Capture(process.StandardError,ct);
        try{await process.StandardInput.WriteAsync(input.AsMemory(),ct);process.StandardInput.Close();}
        catch(IOException){/* A sandbox startup error can close stdin before reading. */}
        await process.WaitForExitAsync(ct);
        string stdout=await output,stderr=await error;
        return new(process.ExitCode,stdout+(stderr.Length>0?"\n"+stderr:""));
    }

    // Pass user data on stdin. Only run_command treats its input as PowerShell.
    const string Dispatch="""
        $ErrorActionPreference='Stop'
        $ProgressPreference='SilentlyContinue'
        [Console]::InputEncoding=[Text.UTF8Encoding]::new($false)
        [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
        $job=ConvertFrom-Json -InputObject ([Console]::In.ReadToEnd())
        switch($job.kind) {
            'run_command' {
                & ([scriptblock]::Create($job.value))
                if($null -ne $LASTEXITCODE){exit $LASTEXITCODE}
            }
            'list_files' {
                # Look ahead one entry. Never let the generic output cap cut a filename in half.
                $entries=@(Get-ChildItem -LiteralPath $job.path | Select-Object -Skip $job.offset -First 751 -ExpandProperty Name)
                $page=[Text.StringBuilder]::new()
                $count=0
                foreach($name in $entries){
                    if($count -ge 750 -or $page.Length+$name.Length+2 -gt 65000){break}
                    [void]$page.AppendLine($name)
                    $count++
                }
                if($count -lt $entries.Count){
                    $next=[long]$job.offset+$count
                    [void]$page.AppendLine("[More entries. Call list_files with the same directory and offset=$next.]")
                }
                [Console]::Write($page.ToString())
            }
            'search_file' {
                $search=ConvertFrom-Json -InputObject $job.value
                if(!$search.query -or $search.query.Length -gt 200 -or $search.start_line -lt 1){throw 'Invalid text search.'}
                $file=[IO.File]::OpenRead($job.path)
                try {
                    if($file.Length -gt 2097152){throw 'Text search supports files up to 2 MiB.'}
                    $reader=[IO.StreamReader]::new($file,[Text.UTF8Encoding]::new($false,$true))
                    $lineNumber=0;$shown=0;$bytes=0;$more=$false
                    while($null -ne ($line=$reader.ReadLine())){
                        $lineNumber++
                        if($line.Contains([char]0)){throw 'Binary file.'}
                        if($lineNumber -lt $search.start_line){continue}
                        if($line.IndexOf([string]$search.query,[StringComparison]::OrdinalIgnoreCase) -lt 0){continue}
                        if($shown -ge 50){$more=$true;break}
                        $entry="$lineNumber`: $line"
                        $size=[Text.Encoding]::UTF8.GetByteCount($entry)+2
                        if($bytes+$size -gt 12000){
                            if($shown -eq 0){throw 'A matching line exceeds the output limit. Inspect this file in a source editor.'}
                            $more=$true;break
                        }
                        [Console]::WriteLine($entry);$bytes+=$size;$shown++
                    }
                    if($more){[Console]::WriteLine("[More matches. Continue with the same name/query and start_line=$lineNumber.]")}
                    elseif($shown -eq 0){[Console]::WriteLine('[No matches in this range.]')}
                } finally {$file.Dispose()}
            }
            'read_file' {
                $file=[IO.File]::OpenRead($job.path)
                try {
                    $section=if($job.value){ConvertFrom-Json -InputObject $job.value}else{$null}
                    if($section){
                        if($file.Length -gt 2097152){throw 'Section reads support files up to 2 MiB.'}
                        if($section.start_line -lt 1 -or $section.line_count -lt 1 -or $section.line_count -gt 200){throw 'Invalid section range.'}
                    }elseif($file.Length -gt 65536){throw 'File exceeds 64 KiB. Use start_line and line_count to read a section.'}
                    $reader=[IO.StreamReader]::new($file,[Text.UTF8Encoding]::new($false,$true))
                    if($section){
                        $lineNumber=0;$shown=0;$bytes=0;$more=$false
                        while($null -ne ($line=$reader.ReadLine())){
                            $lineNumber++
                            if($lineNumber -lt $section.start_line){continue}
                            if($shown -ge $section.line_count){$more=$true;break}
                            if($line.Contains([char]0)){throw 'Binary file.'}
                            $entry="$lineNumber`: $line"
                            $size=[Text.Encoding]::UTF8.GetByteCount($entry)+2
                            if($bytes+$size -gt 12000){
                                if($shown -eq 0){throw 'This line exceeds the section output budget. Use a source editor to inspect it.'}
                                $more=$true;break
                            }
                            [Console]::WriteLine($entry);$bytes+=$size;$shown++
                        }
                        if($more){[Console]::WriteLine("[More content. Continue with start_line=$lineNumber.]")}
                        elseif($shown -eq 0){[Console]::WriteLine('[No lines in this range.]')}
                        break
                    }
                    $value=$reader.ReadToEnd()
                    if($value.Contains([char]0)){throw 'Binary file.'}
                    [Console]::Write($value)
                } finally {$file.Dispose()}
            }
            'checked_edit' {
                $utf8=[Text.UTF8Encoding]::new($false,$true)
                $file=[IO.File]::Open($job.path,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
                try {
                    if($file.Length -gt 65536){throw 'File too large.'}
                    $reader=[IO.BinaryReader]::new($file)
                    $prior=$reader.ReadBytes([int]$file.Length)
                    $old=$utf8.GetBytes($job.expected)
                    $hasBom=$prior.Length -ge 3 -and $prior[0] -eq 239 -and $prior[1] -eq 187 -and $prior[2] -eq 191
                    $content=if($hasBom){if($prior.Length -eq 3){[byte[]]@()}else{[byte[]]$prior[3..($prior.Length-1)]}}else{$prior}
                    if([Convert]::ToBase64String([byte[]]$content) -cne [Convert]::ToBase64String($old)){throw 'File changed or encoding differs.'}
                    $bytes=$utf8.GetBytes($job.value)
                    if($hasBom){$bytes=[byte[]](@(239,187,191)+$bytes)}
                    $file.Position=0
                    try {
                        $file.Write($bytes,0,$bytes.Length)
                        $file.SetLength($bytes.Length)
                        $file.Flush()
                    } catch {
                        $file.Position=0
                        $file.Write($prior,0,$prior.Length)
                        $file.SetLength($prior.Length)
                        throw
                    }
                } finally {$file.Dispose()}
                'Saved'
            }
            'write_file' {
                $bytes=[Text.UTF8Encoding]::new($false).GetBytes($job.value)
                $mode=if($job.replace){[IO.FileMode]::Create}else{[IO.FileMode]::CreateNew}
                $file=[IO.File]::Open($job.path,$mode,[IO.FileAccess]::Write,[IO.FileShare]::None)
                try {$file.Write($bytes,0,$bytes.Length)} finally {$file.Dispose()}
                'Saved'
            }
            default {throw 'Unknown action.'}
        }
        """;

    internal static async Task<Result> Execute(string cwd,bool unrestricted,string kind,string path,string value,bool replace,CancellationToken ct,string? expected=null,int offset=0)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        if(kind!="run_command")timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var token=timeout.Token;
        if(!PcSetup.Local(cwd) || !Directory.Exists(cwd))throw new IOException("Choose a local project folder.");
        cwd=Path.GetFullPath(cwd);
        // Keep the verified file read-locked through launch, including concurrent commands.
        var executable=unrestricted?PowerShell:AppPaths.Child(AppPaths.Home,"Runtime","0.177.4","codex.exe");
        using var sandbox=unrestricted?null:await OpenSandbox(executable,token);
        var info=ProcessInfo(executable,cwd);
        if(!unrestricted)
        {
            info.Environment["CODEX_HOME"]=Directory.CreateDirectory(AppPaths.Child(AppPaths.Home,"Sandbox")).FullName;
            foreach(var arg in new[]{"-c","windows.sandbox=mxc","sandbox","--include-managed-config","--permission-profile",":workspace","-C",cwd,"--",PowerShell})
                info.ArgumentList.Add(arg);
        }
        foreach(var arg in new[]{"-NoLogo","-NoProfile","-NonInteractive","-Command",Dispatch})info.ArgumentList.Add(arg);
        return await Run(info,JsonSerializer.Serialize(new {kind,path,value,replace,expected,offset}),token);
    }
}
