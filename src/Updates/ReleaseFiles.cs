using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace LocDex;

internal static class Releases
{
    internal const string Setup="LocDex-Setup-x64.exe";
    internal static readonly HttpClient Web=new(new SocketsHttpHandler{UseCookies=false,MaxAutomaticRedirections=4}){Timeout=TimeSpan.FromMinutes(12)};
    static Releases(){Web.DefaultRequestHeaders.UserAgent.ParseAdd("LocDex/0.21");}
    internal static async Task Fetch(string url,string dest,string checksum,long bytes,CancellationToken ct){
        if(checksum.Length!=64 || !checksum.All(Uri.IsHexDigit) || !url.StartsWith("https://github.com/",StringComparison.Ordinal))throw new InvalidDataException();
        if(Path.GetFileName(dest)!=Setup)throw new InvalidDataException("Unexpected installer name.");
        AppPaths.CheckParents(dest);
        using var result=await Web.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);
        result.EnsureSuccessStatusCode();
        string pending=dest+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var input=await result.Content.ReadAsStreamAsync(ct);
            await using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                var buffer=new byte[65536];
                long total=0;
                int n;
                while((n=await input.ReadAsync(buffer,ct))>0){
                    if((total+=n)>bytes)throw new InvalidDataException("Unexpected download size.");
                    hash.AppendData(buffer,0,n);
                    await output.WriteAsync(buffer.AsMemory(0,n),ct);
                }
                if(total!=bytes || !Convert.ToHexString(hash.GetHashAndReset()).Equals(checksum,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 verification failed. Download discarded.");
            }
            AppPaths.CheckParents(dest);
            AppPaths.NoLink(pending);
            File.Move(pending,dest,true);
        }finally{if(File.Exists(pending))File.Delete(pending);}
    }
}
