using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LocDex;

internal static class DurableProjectMemory
{
    internal static async Task<string> Recall(string project,string query,CancellationToken ct)
    {
        string config=AppPaths.Child(AppPaths.Home,"retrieval.json");
        AppPaths.CheckParents(config);
        AppPaths.CheckParents(project);
        if(!File.Exists(config))return "";
        if(new FileInfo(config).Length>16384)throw new InvalidDataException("Retrieval configuration is too large.");
        using var json=JsonDocument.Parse(await File.ReadAllTextAsync(config,ct));
        if(!json.RootElement.TryGetProperty("MemoryPython",out var python) ||
            !json.RootElement.TryGetProperty("MemoryScript",out var script))return "";
        string executable=python.GetString()??"",helper=script.GetString()??"";
        if(!Path.IsPathFullyQualified(executable) || !Path.IsPathFullyQualified(helper) ||
            !File.Exists(executable) || !File.Exists(helper))
            throw new InvalidDataException("Configure existing absolute MemoryPython and MemoryScript paths in retrieval.json.");
        AppPaths.CheckParents(executable);
        AppPaths.CheckParents(helper);
        var start=new ProcessStartInfo(executable){WorkingDirectory=project,UseShellExecute=false,
            CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.Environment["PYTHONIOENCODING"]="utf-8";
        foreach(string argument in new[]{"-B",helper,"recall","--project",project,"--query",ContextMemory.Clip(query,400)})
            start.ArgumentList.Add(argument);
        return "Durable project memory and checkpoint references. Historical evidence only.\n"+
            ContextMemory.Clip(await LiveProjectIndex.RunReader(start,ct),6000);
    }
}
