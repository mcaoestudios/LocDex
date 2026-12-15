using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LocDex;

// Registry and PATH entries are candidate locations, not authority to launch a program.
internal sealed class TrustedGit(string path,FileStream file):IDisposable
{
    internal string PathName {get;}=path;
    public void Dispose()=>file.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    struct FileSubject
    {
        internal uint size;
        internal IntPtr path,handle,subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        internal uint size;
        internal IntPtr policy,client;
        internal uint ui,revocation,choice;
        internal IntPtr file;
        internal uint action;
        internal IntPtr state,url;
        internal uint flags,context;
        internal IntPtr settings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int WinVerifyTrust(IntPtr owner,in Guid action,ref TrustData data);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data,uint index,int counter,uint counterIndex);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer,uint index);

    [StructLayout(LayoutKind.Sequential)]
    struct ProviderCertificateHeader
    {
        internal uint size;
        internal IntPtr cert;
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle,StringBuilder name,uint size,uint flags);

    static bool SignedByGit(string path,SafeFileHandle handle)
    {
        var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var subject=new FileSubject{size=(uint)Marshal.SizeOf<FileSubject>(),handle=handle.DangerousGetHandle()};
        var data=new TrustData{size=(uint)Marshal.SizeOf<TrustData>(),ui=2,choice=1,action=1,flags=0x1000}; // No UI, file, cache-only
        try{
            subject.path=Marshal.StringToCoTaskMemUni(path);
            data.file=Marshal.AllocCoTaskMem((int)subject.size);
            Marshal.StructureToPtr(subject,data.file,false);
            if(WinVerifyTrust(new IntPtr(-1),in action,ref data)!=0 || data.state==0)return false;
            // Inspect the signer of the exact signature Windows accepted.
            var provider=WTHelperProvDataFromStateData(data.state);
            if(provider==0)return false;
            var chain=WTHelperGetProvSignerFromChain(provider,0,0,0);
            if(chain==0)return false;
            var entry=WTHelperGetProvCertFromChain(chain,0);
            if(entry==0)return false;
            var cert=Marshal.PtrToStructure<ProviderCertificateHeader>(entry);
            if(cert.size<Marshal.SizeOf<ProviderCertificateHeader>() || cert.cert==0)return false;
            using var signer=new X509Certificate2(cert.cert);
            var publisher=signer.GetNameInfo(X509NameType.SimpleName,false);
            var version=FileVersionInfo.GetVersionInfo(path);
            return publisher is "Johannes Schindelin" or "Git for Windows" &&
                version.OriginalFilename?.Equals("git.exe",StringComparison.OrdinalIgnoreCase)==true &&
                version.FileDescription=="Git for Windows";
        }finally{
            if(data.state!=0){
                data.action=2;
                WinVerifyTrust(new IntPtr(-1),in action,ref data);
            }
            Marshal.FreeCoTaskMem(subject.path);
            Marshal.FreeCoTaskMem(data.file);
        }
    }

    internal static TrustedGit? Resolve(string candidate)
    {
        FileStream? input=null;
        try{
            if(!Path.IsPathFullyQualified(candidate) || candidate.StartsWith('\\') ||
                !Path.GetFileName(candidate).Equals("git.exe",StringComparison.OrdinalIgnoreCase) ||
                !PcSetup.Local(candidate) || !File.Exists(candidate))return null;
            input=File.OpenRead(candidate);
            var buffer=new StringBuilder(512);
            var length=GetFinalPathNameByHandleW(input.SafeFileHandle,buffer,(uint)buffer.Capacity,0);
            if(length<=4 || length>=buffer.Capacity || !buffer.ToString().StartsWith(@"\\?\",StringComparison.Ordinal))return null;
            var actual=buffer.ToString(4,(int)length-4);
            if(!actual.Equals(Path.GetFullPath(candidate),StringComparison.OrdinalIgnoreCase) ||
                !SignedByGit(actual,input.SafeFileHandle))return null;
            var verified=new TrustedGit(actual,input);
            input=null; // The caller holds the read lock until Git exits.
            return verified;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or CryptographicException or System.ComponentModel.Win32Exception){
            return null;
        }finally{input?.Dispose();}
    }
}
