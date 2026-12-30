using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LocDex;

public partial class Shell
{
    const string KnowledgeConnectionsPage="Project knowledge connections";
    void KnowledgeConnections(){
        Dictionary<string,string> Load(string name){
            string file=AppPaths.Child(AppPaths.Home,name);AppPaths.CheckParents(file);
            if(!File.Exists(file))return [];
            if(new FileInfo(file).Length>16384)throw new InvalidDataException("Connection settings are too large.");
            return JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(file))??[];
        }
        Dictionary<string,string> retrieval,instructions;
        try{retrieval=Load("retrieval.json");instructions=Load("instructions.json");}
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){
            Option("Connection settings unavailable",ex.Message+" Resolve the existing file before saving new settings.");return;
        }
        var fields=new Dictionary<string,TextBox>();
        void Field(string key,string title,string description,Dictionary<string,string> values){
            var field=new TextBox{Text=values.GetValueOrDefault(key,""),MinWidth=220,MaxLength=2048,Margin=new(0,6,0,6)};
            fields[key]=field;
            Option(title,description,"Browse",()=>{
                var picker=new OpenFileDialog{Title=title,CheckFileExists=true,Multiselect=false};
                if(picker.ShowDialog(this)==true)field.Text=picker.FileName;
            },extra:field);
        }
        SettingsHeading("Live source index");
        Field("NodeExecutable","Node executable","Select the installed Node executable used by your existing source index.",retrieval);
        Field("IndexScript","Source index reader","Select Workspace-Index.mjs from your existing index installation. Leave both index fields blank to use LocDex's built-in project source index. Configured external indexes are queried without rebuilding them.",retrieval);
        SettingsHeading("Durable project memory");
        Field("MemoryPython","Memory Python executable","Select the Python executable already used by your durable memory service.",retrieval);
        Field("MemoryScript","Memory reader","Select the compatible state_admin.py with recall support. Existing memory access rules still apply.",retrieval);
        SettingsHeading("Global project instructions");
        Field("GlobalInstructions","Global instructions file","Select your global AGENTS.md. Leaving this blank uses AGENTS.md in the LocDex data folder. Parent and nested project instructions are discovered separately.",instructions);
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,8)};
        PageBody.Children.Add(status);
        Option("Save connections","Selected programs run locally with your Windows account when retrieval is requested. File and project permissions still apply. Changes apply to subsequent requests without restarting LocDex.","Save",()=>{
            try{
                foreach(var item in fields){
                    string value=item.Value.Text.Trim();
                    if(value.Length==0)continue;
                    if(!PcSetup.Local(value) || !Path.IsPathFullyQualified(value) || !File.Exists(value))
                        throw new InvalidDataException("Choose an existing local file for "+item.Key+".");
                    AppPaths.CheckParents(value);
                }
                foreach(var pair in new[]{("NodeExecutable","IndexScript"),("MemoryPython","MemoryScript")})
                    if(string.IsNullOrWhiteSpace(fields[pair.Item1].Text)!=string.IsNullOrWhiteSpace(fields[pair.Item2].Text))
                        throw new InvalidDataException("Set both executable and reader paths for each connection. Clear the index pair to use the built-in index, or clear the memory pair to disconnect external durable memory.");
                foreach(var item in fields){
                    var values=item.Key=="GlobalInstructions"?instructions:retrieval;
                    string value=item.Value.Text.Trim();
                    if(value.Length==0)values.Remove(item.Key);else values[item.Key]=Path.GetFullPath(value);
                }
                void Write(string name,Dictionary<string,string> values){
                    string file=AppPaths.Child(AppPaths.Home,name),temporary=file+".tmp";
                    Directory.CreateDirectory(AppPaths.Home);AppPaths.CheckParents(file);AppPaths.CheckParents(temporary);
                    File.WriteAllText(temporary,JsonSerializer.Serialize(values),new System.Text.UTF8Encoding(false));
                    File.Move(temporary,file,true);
                }
                Write("retrieval.json",retrieval);Write("instructions.json",instructions);
                status.Text="Saved. Connections will be used for subsequent requests.";
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){
                status.Text="Could not finish saving connections. "+ex.Message+" Check the displayed paths and save again.";
            }
        });
    }
}
