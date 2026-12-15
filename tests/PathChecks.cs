#if FLOW_TEST
using System.IO;

namespace LocDex;

public partial class Shell
{
    static int CheckPaths()
    {
        int checks=0;
        void Require(bool result,string name){
            if(!result)throw new InvalidOperationException(name);
            checks++;
        }
        void Refuse(Action action){
            try{action();}
            catch(IOException){checks++;return;}
            throw new InvalidOperationException("An invalid private path was accepted.");
        }
        var fixture=Directory.CreateTempSubdirectory("LocDex-validation-");
        try{
            string root=fixture.FullName;
            Require(AppPaths.Local==Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Windows local data");
            Require(AppPaths.Windows==Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Windows folder");
            Require(Path.GetDirectoryName(AppPaths.Home)==AppPaths.Local,"Workspace root");
            var id=Guid.NewGuid().ToString("N");
            string attachment=AppPaths.Attachment(root,id,"Résumé photo 1.png");
            Require(attachment==Path.Combine(root,id,"Résumé photo 1.png"),"Unicode name");
            foreach(var name in new[]{"",".","..","invalid/leaf","invalid\\leaf","extra:stream","file. ","a.","NUL.txt","COM1","lpt1.dat"})
                Refuse(()=>AppPaths.Attachment(root,id,name));
            Refuse(()=>AppPaths.Child("relative","data"));
            Refuse(()=>AppPaths.Attachment(root," "+id,"sample.txt"));
            Refuse(()=>AppPaths.Attachment(root,"unknown","sample.txt"));
            Refuse(()=>WorkspaceBackup.Select(root,id));
            Require(WorkspaceBackup.Active(root)==root,"Default workspace");
            string selection=Path.Combine(root,"active-workspace.txt");
            File.WriteAllText(selection,"Invalid selection");
            Refuse(()=>WorkspaceBackup.Active(root));
            string folder=Directory.CreateDirectory(Path.Combine(root,"Workspaces",id)).FullName;
            File.WriteAllText(Path.Combine(folder,"workspace.json"),"{}");
            WorkspaceBackup.Select(root,id);
            Require(WorkspaceBackup.Active(root)==folder,"Restored workspace");
            WorkspaceBackup.Select(root,"original");
            Require(WorkspaceBackup.Active(root)==root,"Original workspace");
            var empty=Path.Combine(root,"git.exe");
            File.WriteAllText(empty,"Non-executable test fixture");
            using var unverified=TrustedGit.Resolve(empty);
            Require(unverified==null,"Unsigned file refused");
            var oldPath=Environment.GetEnvironmentVariable("PATH");
            try{
                Environment.SetEnvironmentVariable("PATH",root+Path.PathSeparator+oldPath);
                using var git=GitClient.OpenVerified();
                Require(git!=null && git.PathName!=empty,"Verified Git selected");
            }finally{Environment.SetEnvironmentVariable("PATH",oldPath);}
            Console.WriteLine($"PASS {checks} local roots, private file names, selection and Git checks");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{fixture.Delete(true);}
    }
}
#endif
