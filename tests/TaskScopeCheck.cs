#if FLOW_TEST
namespace LocDex;

public partial class Shell
{
    static int CheckTaskScope(){
        void Assert(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
        try{
            var session=new ConversationTaskSession([new Turn("1. Fix total. 2. Add count. 3. Read the source. Do not run tests.",[])]);
            Assert(session.Tasks.Length==3 && session.Tasks[2].Requirement=="Read the source.","Numbered outcomes split and constraints retained separately");
            var review=new ConversationTaskReview([new("Fix total","done","tool:1")],[new(2,"done","tool:2")]);
            session.Tasks=session.Evaluate(review);
            Assert(session.Tasks.Length==3 && session.Tasks[0].Status=="done" && session.Tasks[1].Status=="done","Repeated outcome updates existing task IDs");
            Assert(session.Unchecked().Length==3,"Fallback does not add the whole numbered request again");
            Assert(Basalt.ResponseFailure(401)!.Contains("access") && Basalt.ResponseFailure(403)!.Contains("access") &&
                Basalt.ResponseFailure(429)!.Contains("limit") && Basalt.ResponseFailure(503)!.Contains("log") &&
                Basalt.ResponseFailure(200)==null,"Backend errors give actionable guidance");
            string root=System.IO.Path.GetFullPath(System.IO.Path.GetTempPath());
            ProjectCommandScope.Check(root,"python -m unittest test_inventory");
            foreach(string command in new[]{"cd C:\\Other; python -m unittest","Set-Location ..","python C:\\Other\\test.py"}){
                bool denied=false;try{ProjectCommandScope.Check(root,command);}catch(System.IO.InvalidDataException){denied=true;}
                Assert(denied,"Reject external command scope: "+command);
            }
            Task.Run(async ()=>{
                var fixture=System.IO.Directory.CreateTempSubdirectory("LocDex-instructions-");
                try{
                    string bin=System.IO.Directory.CreateDirectory(System.IO.Path.Combine(fixture.FullName,"tools")).FullName;
                    System.IO.File.WriteAllText(System.IO.Path.Combine(bin,"git.exe"),"fixture only");
                    System.IO.File.WriteAllText(System.IO.Path.Combine(fixture.FullName,".git"),"worktree marker");
                    System.IO.File.WriteAllText(System.IO.Path.Combine(fixture.FullName,"project.csproj"),"fixture");
                    using(var capabilities=System.Text.Json.JsonDocument.Parse(ProjectCapabilities.Inspect(fixture.FullName,bin))){
                        var data=capabilities.RootElement;
                        Assert(data.GetProperty("gitRepository").GetBoolean() && data.GetProperty("tools").GetProperty("git").GetBoolean() &&
                            !data.GetProperty("tools").GetProperty("python").GetBoolean() && data.GetProperty("manifests").GetRawText().Contains(".NET project"),
                            "Capability discovery handles worktrees and missing tools without execution");
                    }
                    var deniedTools=new ProjectTools(fixture.FullName,"",_=>Task.FromResult(ProjectTools.Grant.Denied));
                    Assert((await deniedTools.Execute("project_capabilities","{}",default)).Contains("denied",StringComparison.OrdinalIgnoreCase),
                        "Capability discovery respects permission denial");
                    string nested=System.IO.Directory.CreateDirectory(System.IO.Path.Combine(fixture.FullName,"nested")).FullName;
                    System.IO.File.WriteAllText(System.IO.Path.Combine(fixture.FullName,"AGENTS.md"),"root-rule-fixture");
                    System.IO.File.WriteAllText(System.IO.Path.Combine(nested,"AGENTS.md"),"ordinary-rule-fixture");
                    string preferred=System.IO.Path.Combine(nested,"AGENTS.override.md");
                    System.IO.File.WriteAllText(preferred,"override-rule-fixture");
                    var rules=new ProjectInstructions();
                    string target=System.IO.Path.Combine(nested,"source.cs");
                    string first=await rules.Read(fixture.FullName,target,_=>Task.FromResult(true),default);
                    Assert(first.Contains("root-rule-fixture") && first.Contains("override-rule-fixture") && !first.Contains("ordinary-rule-fixture"),"Scoped instruction override and parent precedence");
                    Assert((await rules.Read(fixture.FullName,target,_=>Task.FromResult(true),default)).Length==0,"Unchanged instructions are not repeated");
                    System.IO.File.WriteAllText(preferred,"changed-rule-fixture");
                    Assert((await rules.Read(fixture.FullName,target,_=>Task.FromResult(true),default)).Contains("changed-rule-fixture"),"Changed instructions are refreshed");
                    System.IO.File.Delete(preferred);
                    string fallback=await rules.Read(fixture.FullName,target,_=>Task.FromResult(true),default);
                    Assert(fallback.Contains("superseded") && fallback.Contains("ordinary-rule-fixture"),"Removed override restores scoped instructions");
                    rules.Reset();
                    Assert((await rules.Read(fixture.FullName,target,_=>Task.FromResult(true),default)).Contains("root-rule-fixture"),"Recovery reloads instructions");
                    string source=System.IO.Path.Combine(nested,"source.cs");
                    System.IO.File.WriteAllText(source,"uniquealphamarker");
                    System.IO.Directory.CreateDirectory(System.IO.Path.Combine(fixture.FullName,"secrets"));
                    string secret=System.IO.Path.Combine(fixture.FullName,"secrets","hidden.cs");
                    System.IO.File.WriteAllText(secret,"uniqueprivatemarker");
                    var fingerprints=ProjectChangeSet.Capture(fixture.FullName,default);
                    Assert(fingerprints[secret].StartsWith("private-metadata:"),"Change tracking does not hash private content");
                    string external=System.Text.Json.JsonSerializer.Serialize(new{status="ok",indexDir="private-index-location",nextOffset=8,
                        results=new[]{new{path=source,line=3,name="validSymbol"},new{path=secret,line=1,name="privateSymbol"},
                            new{path=System.IO.Path.Combine(fixture.Parent!.FullName,"outside.cs"),line=1,name="outsideSymbol"}}});
                    string filtered=LiveProjectIndex.FormatSearch(fixture.FullName,external,0);
                    Assert(filtered.Contains("validSymbol") && !filtered.Contains("privateSymbol") && !filtered.Contains("outsideSymbol") &&
                        !filtered.Contains("private-index-location"),"External index results respect project exclusions and scope");
                    async Task<bool> Found(string query,string expected){
                        for(int attempt=0;attempt<100;attempt++){
                            string result=await LocalSourceIndex.Search(fixture.FullName,query,0,default);
                            if(result.Contains(expected,StringComparison.OrdinalIgnoreCase))return true;
                            await Task.Delay(50);
                        }
                        return false;
                    }
                    Assert(await Found("uniquealphamarker","source.cs"),"Initial index finds source");
                    Assert(!(await LocalSourceIndex.Search(fixture.FullName,"uniqueprivatemarker",0,default)).Contains("hidden.cs"),"Index excludes private directories");
                    System.IO.File.WriteAllText(source,"uniquebetamarker");
                    Assert(await Found("uniquebetamarker","source.cs"),"Index observes edits");
                    string renamed=System.IO.Path.Combine(nested,"renamed.cs");
                    System.IO.File.Move(source,renamed);
                    Assert(await Found("uniquebetamarker","renamed.cs"),"Index observes renames");
                    System.IO.File.Delete(renamed);
                    bool removed=false;
                    for(int attempt=0;attempt<100;attempt++){
                        if(!(await LocalSourceIndex.Search(fixture.FullName,"uniquebetamarker",0,default)).Contains("renamed.cs")){removed=true;break;}
                        await Task.Delay(50);
                    }
                    Assert(removed,"Index removes deleted files");
                    LocalSourceIndex.Release(fixture.FullName);
                    System.IO.File.WriteAllText(source,"uniquedowntimemarker");
                    Assert(await Found("uniquedowntimemarker","source.cs"),"Index catches changes made while stopped");
                }finally{LocalSourceIndex.Release(fixture.FullName);System.IO.Directory.Delete(fixture.FullName,true);}
            }).GetAwaiter().GetResult();
            return 0;
        }catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);return 1;}
    }
}
#endif
