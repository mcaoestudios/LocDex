#if FLOW_TEST
using System.IO;
using System.Text.Json;
namespace LocDex;
public partial class Shell
{
    static async Task<int> CheckBasaltSwap(){
        var temp=Directory.CreateTempSubdirectory("LocDex-swap-test-");
        try{
            var parent=Path.Combine(temp.FullName,"Basalt");
            var root=Directory.CreateDirectory(Path.Combine(parent,"1.0.0")).FullName;
            var staged=Path.Combine(parent,"2.0.0");
            var backup=Path.Combine(parent,".locdex-rollback");
            var previous=new EngineProfile{Program=Path.Combine(root,"bin","basalt.exe"),Config=Path.Combine(root,"profile.json"),
                Auto=false,Restart=true,EspModels=["model"],ModelFolders=["custom"]};
            void Write(string folder,string path,string text){
                string file=Path.Combine(folder,path);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file,text);
            }
            void Require(bool ok,string label){
                if(!ok)throw new Exception(label);
                Console.WriteLine("PASS "+label);
            }
            Write(root,"bin/basalt.exe","old");
            Write(root,"profile.json","original profile");
            Write(root,"models/model.pack","pack");
            Write(root,"data/custom.gguf","vector");
            Write(root,".venv/Scripts/python.exe","old python");
            Write(staged,"bin/basalt.exe","new");
            Write(staged,"profile.json","migrated profile");
            var swap=new BasaltSwap(root,staged,backup,previous,true);
            var journal=JsonSerializer.Serialize(swap);
            Directory.Move(root,backup);
            Directory.Move(staged,root);
            PreserveBasaltFiles(backup,root);
            Require(File.ReadAllText(Path.Combine(root,"bin/basalt.exe"))=="new" &&
                File.ReadAllText(Path.Combine(root,"profile.json"))=="migrated profile","replace active engine and profile at same path");
            Require(File.ReadAllText(Path.Combine(root,"data/custom.gguf"))=="vector" &&
                File.ReadAllText(Path.Combine(root,"models/model.pack"))=="pack","preserve model packs and vector files");
            var interrupted=JsonSerializer.Deserialize<BasaltSwap>(journal)!;
            RestoreBasaltFiles(interrupted);
            Require(File.ReadAllText(Path.Combine(root,"bin/basalt.exe"))=="old" &&
                File.ReadAllText(Path.Combine(root,"profile.json"))=="original profile" &&
                File.ReadAllText(Path.Combine(root,".venv/Scripts/python.exe"))=="old python","recover interrupted replacement and Python environment");
            Require(interrupted.Previous.Restart && !interrupted.Previous.Auto &&
                interrupted.Previous.EspModels.Single()=="model" &&
                interrupted.Previous.ModelFolders.Single()=="custom","recover startup and user preferences from durable record");
            // Crash before the rename leaves the current engine in place.
            RestoreBasaltFiles(swap);
            Require(File.ReadAllText(Path.Combine(root,"bin/basalt.exe"))=="old","recovery before rename keeps active engine");
            for(int version=2;version<=3;version++){
                if(Directory.Exists(backup))RemoveUpdateDirectory(backup);
                Directory.Move(root,backup);
                Write(root,"bin/basalt.exe","v"+version);
                Write(backup,".locdex-rollback-marker","LocDex rollback");
            }
            Require(Directory.EnumerateDirectories(parent).Count()==2 &&
                File.ReadAllText(Path.Combine(backup,"bin/basalt.exe"))=="v2","second update replaces previous rollback with exactly one copy");
            var marker=Directory.CreateDirectory(Path.Combine(temp.FullName,"unrelated")).FullName;
            try{
                RestoreBasaltFiles(swap with{Backup=marker});
                throw new Exception("Unexpected recovery accepted.");
            }catch(IOException){Console.WriteLine("PASS recovery refuses unrelated backup paths");}
            await Task.CompletedTask;
            return 0;
        }catch(Exception ex){Console.WriteLine(ex);return 1;}
        finally{temp.Delete(true);}
    }
}
#endif
