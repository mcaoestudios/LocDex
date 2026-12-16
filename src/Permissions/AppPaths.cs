using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LocDex;

// Resolve Windows-owned roots independently of inherited environment strings.
// A missing folder must never turn an application path into a relative path.
internal static class AppPaths
{
    [DllImport("shell32.dll",ExactSpelling=true,PreserveSig=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int SHGetKnownFolderPath(in Guid id,uint flags,IntPtr token,out IntPtr path);

    static string Known(Guid id)
    {
        var result=SHGetKnownFolderPath(in id,0,IntPtr.Zero,out var ptr);
        try{
            string? folder=result==0?Marshal.PtrToStringUni(ptr):null;
            if(folder==null || !PcSetup.Local(folder) || !Directory.Exists(folder))
                throw new IOException("Windows could not resolve a local application folder.");
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        }finally{Marshal.FreeCoTaskMem(ptr);}
    }

    static readonly Lazy<string> local=new(()=>Known(new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091")));
    internal static string Local=>local.Value;
    internal static string Home=>Child(Local,"LocDex");
    internal static string Windows=>Known(new("F38BF404-1D43-42F2-9305-67DE0B28FC23"));

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle,StringBuilder name,uint size,uint flags);

    // Use the path reported by Windows for the open file. Reject redirection.
    internal static string OpenedPath(SafeFileHandle handle,string expected)
    {
        var buffer=new StringBuilder(512);
        var length=GetFinalPathNameByHandleW(handle,buffer,(uint)buffer.Capacity,0);
        if(length>=buffer.Capacity && length<=32768){
            buffer.EnsureCapacity((int)length);
            length=GetFinalPathNameByHandleW(handle,buffer,(uint)buffer.Capacity,0);
        }
        if(length<=4 || length>=buffer.Capacity || !buffer.ToString().StartsWith(@"\\?\",StringComparison.Ordinal))
            throw new IOException("Windows could not verify the selected file.");
        var actual=buffer.ToString(4,(int)length-4);
        if(!actual.Equals(Path.GetFullPath(expected),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose the file at its actual location.");
        return actual;
    }

    internal static void NoLink(string path)
    {
        try{
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Linked files and folders cannot be used for private LocDex data.");
        }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
    }

    // Accept only individual Windows names, never an absolute or relative path.
    internal static string Child(string root,params string[] names)
    {
        if(!Path.IsPathFullyQualified(root) || root.StartsWith('\\'))throw new IOException("A local folder is required.");
        var path=Path.GetFullPath(root);
        NoLink(path);
        foreach(var name in names){
            if(string.IsNullOrWhiteSpace(name) || name.EndsWith('.') || name.EndsWith(' ') ||
                name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || Path.GetFileName(name)!=name)
                throw new IOException("Invalid file or folder name.");
            var stem=name.Split('.')[0].TrimEnd().ToUpperInvariant();
            if(stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                (stem.Length==4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && "0123456789¹²³".Contains(stem[3])))
                throw new IOException("Reserved Windows filename.");
            path=Path.Combine(path,name);
            NoLink(path);
        }
        return path;
    }

    internal static void CheckParents(string path)
    {
        if(!Path.IsPathFullyQualified(path) || path.StartsWith('\\'))throw new IOException("A local path is required.");
        for(string? part=Path.GetFullPath(path);part!=null;part=Path.GetDirectoryName(part))NoLink(part);
    }

    internal static string Attachment(string root,string? id,string name)
    {
        if(!Guid.TryParseExact(id,"N",out var key) || !string.Equals(id,key.ToString("N"),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Invalid attachment folder.");
        return Child(root,key.ToString("N"),name);
    }
}
