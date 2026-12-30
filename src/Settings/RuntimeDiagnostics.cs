using System.IO;
using System.Text.Json;

namespace LocDex;

internal static class RuntimeDiagnostics
{
    static readonly object gate=new();
    internal static string FilePath=>AppPaths.Child(AppPaths.Home,"runtime-diagnostics.jsonl");
    internal static void Record(string stage,string outcome,string? errorType=null){
        try{lock(gate){
            Directory.CreateDirectory(AppPaths.Home);AppPaths.CheckParents(FilePath);
            if(File.Exists(FilePath) && new FileInfo(FilePath).Length>1048576)File.WriteAllText(FilePath,"",new System.Text.UTF8Encoding(false));
            File.AppendAllText(FilePath,JsonSerializer.Serialize(new{at=DateTime.UtcNow,stage,outcome,errorType})+Environment.NewLine,new System.Text.UTF8Encoding(false));
        }}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
    }
}
