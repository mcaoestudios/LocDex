using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace LocDex;

public sealed class HistorySyncOptions
{
    public bool Startup {get;set;}=true;
    public bool OnLibrary {get;set;}=true;
    public bool OnChat {get;set;}=true;
    public int Minutes {get;set;}=5;
    public bool ChangedOnly {get;set;}=true;
}

public sealed class HistoryOrigin
{
    public string Source {get;set;}="";
    public string Id {get;set;}="";
    public int Count {get;set;}
    public string Prefix {get;set;}="";
    public HistoryOrigin Copy()=>(HistoryOrigin)MemberwiseClone();
    internal static string Digest(IEnumerable<ArchiveLine> lines)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(lines)));
    internal static HistoryOrigin From(string source,string id,IEnumerable<ArchiveLine> lines)
    {
        var visible=lines.Where(l=>l.Role!="Progress").ToArray();
        return new(){Source=source,Id=id,Count=visible.Length,Prefix=Digest(visible)};
    }
}

internal sealed partial class ArchiveStore
{
    // Work on a private copy. Unchanged ZIP members stay compressed and readers see only complete versions.
    internal HistoryBatch Delta(string input,Func<string,string?> mode,bool changedOnly,CancellationToken ct)
    {
        var previous=Index();
        var known=previous.Chats.Values.Where(c=>!string.IsNullOrEmpty(c.Revision) &&
            (mode(c.Group)==MigrationPolicy.Live)==IsLive(c.Id)).Select(c=>c.Revision!).ToHashSet();
        var batch=Scan(input,g=>{ct.ThrowIfCancellationRequested();return mode(g)!=null;},
            key=>{ct.ThrowIfCancellationRequested();return changedOnly && known.Contains(key);});
        foreach(var chat in batch.Index.Chats.Values.ToArray()){
            // A writer can be between transactions. Never replace a retained transcript with a shorter read.
            if(previous.Chats.TryGetValue(chat.Id,out var old) && (old.Count>chat.Count || mode(old.Group)==null)){
                batch.Lines.Remove(chat.Id);
                batch.Index.Chats.Remove(chat.Id);
            }
        }
        return batch;
    }

    internal ArchiveIndex ApplyDelta(HistoryBatch batch,Func<string,string?> mode,CancellationToken ct)
    {
        var retained=batch.Index.Chats.Values.Where(c=>mode(c.Group) is MigrationPolicy.Hybrid or MigrationPolicy.Full).ToArray();
        if(retained.Length>0){
            AppPaths.CheckParents(folder);
            Directory.CreateDirectory(folder);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                var index=SavedIndex();
                if(File.Exists(path))File.Copy(path,temp);
                using(var zip=ZipFile.Open(temp,ZipArchiveMode.Update)){
                    foreach(var chat in retained){
                        ct.ThrowIfCancellationRequested();
                        index.Projects[chat.Group]=batch.Index.Projects[chat.Group];
                        index.Chats[chat.Id]=chat;
                        zip.GetEntry(Key(chat.Id))?.Delete();
                        Put(zip,Key(chat.Id),batch.Lines[chat.Id]);
                    }
                    index.LastSync=DateTime.Now;
                    zip.GetEntry("index.json")?.Delete();
                    Put(zip,"index.json",index);
                }
                using(var verify=ZipFile.OpenRead(temp)){
                    var stored=Read<ArchiveIndex>(verify,"index.json");
                    foreach(var entry in retained){
                        ct.ThrowIfCancellationRequested();
                        if(stored.Chats[entry.Id]!=entry || !Read<List<ArchiveLine>>(verify,Key(entry.Id)).SequenceEqual(batch.Lines[entry.Id]))
                            throw new InvalidDataException("Could not verify history update.");
                    }
                }
                ct.ThrowIfCancellationRequested();
                File.Move(temp,path,true);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        var updated=new HistoryBatch();
        foreach(var entry in live.Index.Chats.Values.Where(e=>!batch.Lines.ContainsKey(e.Id))){
            updated.Index.Projects[entry.Group]=live.Index.Projects[entry.Group];
            updated.Add(entry,live.Lines[entry.Id]);
        }
        foreach(var entry in batch.Index.Chats.Values.Where(c=>mode(c.Group)==MigrationPolicy.Live)){
            updated.Index.Projects[entry.Group]=batch.Index.Projects[entry.Group];
            updated.Add(entry,batch.Lines[entry.Id]);
        }
        live=updated;
        return Index();
    }
}
