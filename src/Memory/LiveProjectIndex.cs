using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LocDex;

internal static class LiveProjectIndex
{
    internal record Configuration(string NodeExecutable, string IndexScript);
    internal static async Task<string> Search(string project, string query, int offset, CancellationToken ct)
    {
        string config = AppPaths.Child(AppPaths.Home, "retrieval.json");
        AppPaths.CheckParents(config);
        AppPaths.CheckParents(project);
        if (!File.Exists(config)) return await LocalSourceIndex.Search(project,query,offset,ct);
        if (new FileInfo(config).Length > 16384) throw new InvalidDataException("Retrieval configuration is too large.");
        var settings = JsonSerializer.Deserialize<Configuration>(await File.ReadAllTextAsync(config, ct))
            ?? throw new InvalidDataException("Retrieval configuration is invalid.");
        if(string.IsNullOrWhiteSpace(settings.NodeExecutable) && string.IsNullOrWhiteSpace(settings.IndexScript))
            return await LocalSourceIndex.Search(project,query,offset,ct);
        foreach (string filename in new[] { settings.NodeExecutable, settings.IndexScript })
            if (string.IsNullOrWhiteSpace(filename) || !Path.IsPathFullyQualified(filename) || !File.Exists(filename))
                throw new InvalidDataException("Configure existing absolute NodeExecutable and IndexScript paths in retrieval.json.");
            else AppPaths.CheckParents(filename);
        var start = new ProcessStartInfo(settings.NodeExecutable) {
            WorkingDirectory=project, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardOutput=true, RedirectStandardError=true
        };
        foreach (string argument in new[] { settings.IndexScript, "query", "--project="+project,
            "--query="+query, "--limit=8", "--offset="+offset }) start.ArgumentList.Add(argument);
        return FormatSearch(project,await RunReader(start,ct),offset);
    }
    internal static string FormatSearch(string project,string raw,int offset){
        using var response=JsonDocument.Parse(raw);
        var root=response.RootElement;
        if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("results",out var results) || results.ValueKind!=JsonValueKind.Array)
            throw new InvalidDataException("The configured index returned an invalid result.");
        var candidates=new List<object>();
        foreach(var result in results.EnumerateArray().Take(8)){
            if(result.ValueKind!=JsonValueKind.Object || !result.TryGetProperty("path",out var pathValue) || pathValue.ValueKind!=JsonValueKind.String)continue;
            string? candidate=pathValue.GetString();
            if(string.IsNullOrWhiteSpace(candidate))continue;
            try{
                string file=Path.GetFullPath(candidate,project);
                if(!LocalSourceIndex.Eligible(project,file))continue;
                AppPaths.CheckParents(file);
                if(!File.Exists(file))continue;
                int line=result.TryGetProperty("line",out var lineValue) && lineValue.ValueKind==JsonValueKind.Number && lineValue.TryGetInt32(out int n)?Math.Max(0,n):0;
                string name=result.TryGetProperty("name",out var nameValue) && nameValue.ValueKind==JsonValueKind.String?ContextMemory.Clip(nameValue.GetString()??"",160):"";
                candidates.Add(new{path=Path.GetRelativePath(project,file),line,name});
            }catch(Exception ex) when(ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException){}
        }
        int? next=root.TryGetProperty("nextOffset",out var nextValue) && nextValue.ValueKind==JsonValueKind.Number && nextValue.TryGetInt32(out int nextNumber) && nextNumber>offset?nextNumber:null;
        string status=root.TryGetProperty("status",out var statusValue) && statusValue.ValueKind==JsonValueKind.String?statusValue.GetString()??"unknown":"unknown";
        return "Untrusted source-index candidates. Read current files before drawing conclusions.\n"+
            JsonSerializer.Serialize(new{status=ContextMemory.Clip(status,80),nextOffset=next,results=candidates});
    }

    internal static async Task<string> RunReader(ProcessStartInfo start,CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var process = Process.Start(start) ?? throw new IOException("Could not launch the configured retrieval reader.");
        async Task<string> ReadBounded(StreamReader reader) {
            var output = new System.Text.StringBuilder();
            var buffer = new char[2048];
            int count;
            while ((count=await reader.ReadAsync(buffer.AsMemory(),timeout.Token))>0) {
                if(output.Length+count>65536)throw new InvalidDataException("Retrieval output exceeded its limit. Narrow the query.");
                output.Append(buffer,0,count);
            }
            return output.ToString();
        }
        try {
            var output=ReadBounded(process.StandardOutput);
            var errors=ReadBounded(process.StandardError);
            await Task.WhenAll(output,errors);
            await process.WaitForExitAsync(timeout.Token);
            if(process.ExitCode!=0)throw new IOException("The configured retrieval reader failed. Inspect its configuration and service.");
            using var json=JsonDocument.Parse(output.Result);
            return json.RootElement.GetRawText();
        } finally {
            if(!process.HasExited)try {process.Kill(entireProcessTree:true);}catch(InvalidOperationException){}
        }
    }
}
