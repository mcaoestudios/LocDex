using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LocDex;

public partial class Shell
{
    readonly string memoryRoot;
    string? memoryError;
    readonly HashSet<string> damagedMemory=[];
    record LearnedEntry(Guid Source,LearnedNote Note);
    string NotePath(string scope)=>AppPaths.Child(memoryRoot,library.MemoryStore.ToString("N"),
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)))+".json");

    void RestoreLearning(Library target)
    {
        var chats=target.Chats.ToLookup(c=>c.MemoryId);
        foreach(string scope in target.MemoryScopes)
        {
            try
            {
                var path=NotePath(scope);
                if(new FileInfo(path).Length>1024*1024)throw new JsonException();
                var entries=JsonSerializer.Deserialize<LearnedEntry[]>(File.ReadAllText(path))??throw new JsonException();
                if(entries.Length>40 || entries.Any(x=>x?.Note?.Scope!=scope || x.Note.Text is not {Length:>=12 and <=240}))
                    throw new JsonException();
                foreach(var entry in entries)
                {
                    var n=entry.Note;
                    var chat=chats[entry.Source].FirstOrDefault();
                    if(chat==null || n.Message<=chat.ImportedCount || n.Message>chat.Turns.Count)continue;
                    var turn=chat.Turns[n.Message-1];
                    if(turn.Model==null && turn.Text.Contains(n.Text,StringComparison.Ordinal) && MemoryCue.IsMatch(n.Text) && !PrivateText.IsMatch(turn.Text))
                        chat.Learned.Add(n);
                }
            }
            catch(FileNotFoundException){}
            catch(DirectoryNotFoundException){}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
            {
                damagedMemory.Add(scope);
                memoryError="Memory could not be read";
            }
        }
    }

    bool StoreLearning(string scope)
    {
        if(damagedMemory.Contains(scope))return false;
        try
        {
            var path=NotePath(scope);
            var entries=NotesFor(scope).Select(p=>new LearnedEntry(p.owner.MemoryId,p.note)).ToArray();
            if(entries.Length==0){
                File.Delete(path);
                library.MemoryScopes.Remove(scope);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp=path+"."+Guid.NewGuid().ToString("N");
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
                    JsonSerializer.Serialize(stream,entries);
                File.Move(temp,path,true);
                library.MemoryScopes.Add(scope);
            }
            if(damagedMemory.Count==0)memoryError=null;
            return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            memoryError="Memory folder unavailable";
            return false;
        }
    }

    void Forget(string scope,(Chat owner,LearnedNote note)[] items)
    {
        foreach(var p in items)p.owner.Learned.Remove(p.note);
        if(StoreLearning(scope))return;
        foreach(var p in items)p.owner.Learned.Add(p.note);
        desktop.Notice(this,"Could not update "+memoryRoot,"Project memory");
    }
}
