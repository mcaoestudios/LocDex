using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace LocDex;

// Only an in-session receipt from a successful, exact copy can be presented for removal.
internal sealed class MigrationOriginal
{
    internal string PathName {get;}
    internal string CopyPath {get;private set;}="";
    internal long Size {get;}
    readonly byte[] hash;
    readonly long stamp;
    readonly (uint Volume,uint High,uint Low) identity;

    [StructLayout(LayoutKind.Sequential)]
    struct FileIdentity
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
        public uint Volume,SizeHigh,SizeLow,Links,High,Low;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileIdentity info);
    static (uint,uint,uint) Identity(SafeFileHandle handle){
        if(!GetFileInformationByHandle(handle,out var info) || info.Links!=1 ||
            ((FileAttributes)info.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
            throw new IOException("Cannot verify the original file identity.");
        return (info.Volume,info.High,info.Low);
    }
    MigrationOriginal(string file)
    {
        PathName=Path.GetFullPath(file);
        CheckLocation(PathName);
        using var input=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.Read);
        identity=Identity(input.SafeFileHandle);
        Size=input.Length;
        stamp=File.GetLastWriteTimeUtc(input.SafeFileHandle).Ticks;
        hash=SHA256.HashData(input);
    }

    static void CheckLocation(string file)
    {
        if(!Path.IsPathFullyQualified(file) || file.StartsWith('\\') || file.StartsWith('/') || file[2..].Contains(':') ||
            new DriveInfo(Path.GetPathRoot(file)!).DriveType!=DriveType.Fixed)throw new IOException();
        for(string? part=file;part!=null;part=Path.GetDirectoryName(part))
            if(File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))throw new IOException();
        if(file.EndsWith(".sqlite",StringComparison.OrdinalIgnoreCase) &&
            new[]{"-wal","-shm","-journal"}.Any(ext=>File.Exists(file+ext)))throw new IOException("Active database.");
    }

    internal static List<MigrationOriginal> Candidates(string source,string input,HistoryBatch batch,ArchiveEntry[] selected)
    {
        var result=new List<MigrationOriginal>();
        void Include(string file){
            try{result.Add(new(file));}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){ /* Active or linked files stay in place. */ }
        }
        if(source=="Claude Code"){
            foreach(var chat in selected)if(batch.Files.TryGetValue(chat.Id,out var name))Include(name);
        }else if(!batch.Excluded && selected.Length==batch.Index.Chats.Count){
            if(source=="Codex")Include(Path.Combine(input,"thread_history_1.sqlite"));
            else if(source is "ChatGPT" or "Claude" && Path.GetExtension(input).ToLowerInvariant() is ".zip" or ".json")Include(input);
        }
        return result;
    }
    internal static List<MigrationOriginal> Backup(List<MigrationOriginal> files,string location)
    {
        AppPaths.CheckParents(location);
        Directory.CreateDirectory(location);
        int number=0;
        foreach(var item in files){
            CheckLocation(item.PathName);
            var target=AppPaths.Child(location,$"{++number:D5}-"+Path.GetFileName(item.PathName));
            File.Copy(item.PathName,target,false);
            CheckLocation(target);
            using var stream=File.OpenRead(target);
            if(!item.Matches(stream))throw new IOException("Original changed during backup.");
            item.CopyPath=target;
        }
        return files;
    }
    bool Matches(Stream stream)=>stream.Length==Size && SHA256.HashData(stream).AsSpan().SequenceEqual(hash);

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string file,uint access,uint sharing,IntPtr security,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file,int infoClass,ref int info,int length);

    internal void RemoveVerified()
    {
        CheckLocation(PathName);CheckLocation(CopyPath);
        using var backup=new FileStream(CopyPath,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(!Matches(backup))throw new IOException();
        // Open the exact original exclusively, reject links and delete by that same handle after verification.
        using var handle=CreateFileW(PathName,0x80010000,0,IntPtr.Zero,3,0x00200000,IntPtr.Zero);
        if(handle.IsInvalid)throw new Win32Exception();
        using var original=new FileStream(handle,FileAccess.Read);
        if(Identity(handle)!=identity || File.GetLastWriteTimeUtc(handle).Ticks!=stamp || !Matches(original))throw new IOException();
        int delete=1;
        if(!SetFileInformationByHandle(handle,4,ref delete,sizeof(int)))throw new Win32Exception();
    }
}
