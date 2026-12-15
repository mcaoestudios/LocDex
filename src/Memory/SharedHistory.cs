using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace LocDex;

public partial class Shell
{
    bool exporting;
    string SharedFolder=>Path.Combine(memoryRoot,library.MemoryStore.ToString("N"),"Shared transcripts");

    IEnumerable<ArchiveEntry> OrderedHistory(string id)=>archiveIndex.Chats.Values.Where(c=>c.Group==id)
        .OrderByDescending(c=>c.Pinned).ThenBy(c=>ArchivePositionOf(id,c.Id)).ThenBy(c=>c.Archived).ThenByDescending(c=>c.Updated);

    void AddArchiveRow(Button label,string id,ArchiveEntry? entry)
    {
        var row=new DockPanel();
        string tip=entry==null?"Export project to shared memory":"Export chat to shared memory";
        var save=QuickAction("\uE896",tip,()=>ExportHistory(id,entry));
        System.Windows.Automation.AutomationProperties.SetName(save,tip);
        DockPanel.SetDock(save,Dock.Right);
        row.Children.Add(save);
        row.Children.Add(label);
        WireReorder(row,id,null,entry?.Id);
        History.Children.Add(row);
    }

    async void ExportHistory(string id,ArchiveEntry? entry)
    {
        if(archiveSource is not {} source || exporting || syncing)return;
        if(autoSyncRun!=null)await autoSyncRun;
        if(archiveSource!=source || exporting || syncing || !archiveIndex.Projects.ContainsKey(id) || !AllowArchiveRead(source,id))return;
        var project=archiveIndex.Projects[id].Name;
        var chats=OrderedHistory(id).Select((c,i)=>(Chat:c,Number:i+1)).Where(p=>entry==null || p.Chat.Id==entry.Id).ToArray();
        if(chats.Length==0)return;
        var store=ArchiveFor(source);
        var folder=SharedFolder;
        if(!desktop.Confirm(this,$"Export {entry?.Title??project}?\n\n{chats.Length:N0} chats · {chats.Sum(p=>(long)p.Chat.Count):N0} messages\n\nSave complete retained transcripts as plain text in a dated folder under\n{folder}\n\nRegular LocDex Chat and Code conversations across projects can recall matching excerpts. Manage recall in Settings → Memory.","Export to shared memory"))return;
        if(!Save())return; // Persist the workspace's memory ID before the first export.
        exporting=true;
        SyncHistory.IsEnabled=false;
        ArchiveStatus.Text="Exporting full transcripts…";
        try
        {
            string destination=await Task.Run(()=>store.ExportText(folder,source,project,chats));
            if(archiveSource==source)ArchiveStatus.Text=$"Exported {chats.Length:N0} transcripts · "+Path.GetFileName(destination);
            desktop.OpenExplorer(this,destination);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or ArgumentException)
        {
            if(archiveSource==source)ArchiveStatus.Text="Transcript export failed.";
            desktop.Notice(this,e.Message,"Export to shared memory");
        }
        finally{exporting=false;SyncHistory.IsEnabled=!syncing;}
    }
}

internal sealed partial class ArchiveStore
{
    static string SafeLabel(string label)
    {
        string text=string.Join(" ",label.Split(Path.GetInvalidFileNameChars(),StringSplitOptions.RemoveEmptyEntries)).Trim();
        var safe=string.Concat(text.EnumerateRunes().Take(65)).TrimEnd(' ','.');
        return safe.Length==0?"Untitled":safe;
    }

    internal string ExportText(string root,string origin,string project,(ArchiveEntry Chat,int Number)[] chats)
    {
        AppPaths.CheckParents(root);
        Directory.CreateDirectory(root);

        var work=Path.Combine(root,".pending-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var created=new List<string>();
        try
        {
            using var zip=File.Exists(path)?ZipFile.OpenRead(path):null;
            var now=DateTimeOffset.Now;
            foreach(var (chat,number) in chats)
            {
                var messages=live.Lines.GetValueOrDefault(chat.Id)??Read<List<ArchiveLine>>(zip!,Key(chat.Id));
                if(messages.Count!=chat.Count)throw new InvalidDataException("History changed. Refresh and try again.");
                var file=Path.Combine(work,$"{number:D4} - {SafeLabel(chat.Title)}.txt");
                using var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write);
                created.Add(file);
                using var output=new StreamWriter(stream,new UTF8Encoding(false));
                output.WriteLine($"{origin} · {project.ReplaceLineEndings(" ")} · {chat.Title.ReplaceLineEndings(" ")}");
                output.WriteLine($"LocDex shared transcript | {origin} | {Key(chat.Id)[..32]} | {now.UtcTicks}");
                output.WriteLine($"Exported {now:yyyy-MM-dd HH:mm:ss zzz} · {messages.Count} messages");
                for(int i=0;i<messages.Count;i++)
                {
                    output.WriteLine();
                    output.WriteLine($"[{i+1:D4}] {messages[i].Role}");
                    output.WriteLine(messages[i].Text);
                }
            }
            string name=$"{SafeLabel(project)} - {now:yyyy-MM-dd} - {origin} {now:HH-mm-ss}";
            string dest=Path.Combine(root,name);
            for(int i=2;Directory.Exists(dest);i++)dest=Path.Combine(root,name+" ("+i+")");
            Directory.Move(work,dest);
            return dest;
        }
        catch
        {
            foreach(string file in created)File.Delete(file);
            Directory.Delete(work);
            throw;
        }
    }
}

internal static class SharedHistory
{
    static readonly HashSet<string> Stop=new(("the and how was were can could would about from when where have has had what why did does " +
        "our with this that these those into for your you are tell previously please remind remember previous last chat chats said say " +
        "any which there earlier conversation history codex chatgpt claude locdex shared project").Split(' '),StringComparer.OrdinalIgnoreCase);
    static readonly Regex Marker=new(@"^\[\d{4,}\] (You|ChatGPT|Codex|Claude|Progress)$",RegexOptions.NonBacktracking);
    static readonly Regex Word=new(@"[\p{L}\p{N}_]+",RegexOptions.NonBacktracking);
    static readonly EnumerationOptions Options=new(){AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true};
    record Transcript(string File,string Title,long Ticks);
    static bool Unavailable(Exception e)=>e is IOException or UnauthorizedAccessException;

    internal static string[] Terms(string question)=>Word.Matches(question).Select(m=>m.Value).Where(w=>w.Length is >=3 and <=60 && !Stop.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
    internal static string Search(string root,string question,CancellationToken ct,string[]? related=null)
    {
        var terms=Terms(question);
        var keys=terms.Concat(related??[]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(keys.Length==0 || !Directory.Exists(root))return "";
        var newest=new Dictionary<string,Transcript>();
        try
        {
            AppPaths.CheckParents(root);
            foreach(var dir in Directory.EnumerateDirectories(root,"*",Options))
            {
                if(Path.GetFileName(dir).StartsWith(".pending-",StringComparison.Ordinal))continue;
                foreach(var file in Directory.EnumerateFiles(dir,"*.txt",Options))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        using var input=File.OpenText(file);
                        string title=input.ReadLine()??"";
                        var header=input.ReadLine()?.Split(" | ");
                        if(header is not ["LocDex shared transcript","Codex" or "ChatGPT" or "Claude" or "Claude Code",var key,var stamp] ||
                            !long.TryParse(stamp,out long ticks))continue;
                        string id=header[1]+key;
                        if(!newest.TryGetValue(id,out var old) || old.Ticks<ticks)newest[id]=new(file,title,ticks);
                    }
                    catch(Exception e) when(Unavailable(e)){}
                }
            }
        }
        catch(Exception e) when(Unavailable(e)){return "";}
        var hits=new PriorityQueue<string,(int Score,long Export,int Position)>();
        foreach(var doc in newest.Values)
        {
            try
            {
                AppPaths.CheckParents(doc.File);
                using var input=File.OpenText(doc.File);
                input.ReadLine();input.ReadLine();input.ReadLine();
                int titleScore=keys.Count(t=>doc.Title.Contains(t,StringComparison.OrdinalIgnoreCase));
                string marker="",previous="",pending="";
                int position=0;
                void Consider(string passage,string following)
                {
                    if(passage.Length==0)return;
                    int score=0,first=int.MaxValue;
                    foreach(var term in keys)
                    {
                        int at=MatchWord(passage,term);
                        if(at<0)continue;
                        first=Math.Min(first,at);
                        score+=terms.Contains(term,StringComparer.OrdinalIgnoreCase)?3:1;
                    }
                    if(score==0 && titleScore==0)return;
                    var rank=(score*4+titleScore,doc.Ticks,++position);
                    if(hits.Count>=5 && hits.TryPeek(out _,out var lowest) && rank.CompareTo(lowest)<=0)return;
                    string text=passage;
                    if(text.Length>680){
                        int start=first==int.MaxValue?0:Math.Clamp(first-200,0,text.Length-680);
                        text=(start==0?"":passage.Split('\n',2)[0]+" … ")+passage.Substring(start,680);
                    }
                    string excerpt=doc.Title+"\n"+(previous.Length is >0 and <160?previous+"\n":"")+text+"\n"+following[..Math.Min(320,following.Length)];
                    hits.Enqueue(excerpt.Trim(),rank);
                    if(hits.Count>5)hits.Dequeue();
                }
                var buffer=new StringBuilder();
                void Flush()
                {
                    if(buffer.Length==0)return;
                    string current=marker+"\n"+buffer.ToString().Trim();
                    Consider(pending,current);
                    previous=pending;
                    pending=current;
                    buffer.Clear();
                }
                while(input.ReadLine() is {} line)
                {
                    ct.ThrowIfCancellationRequested();
                    if(Marker.IsMatch(line)){Flush();marker=line;continue;}
                    if(marker=="" || line=="")continue;
                    for(int i=0;i<line.Length;i+=2000)
                    {
                        if(buffer.Length>=2000)Flush();
                        buffer.AppendLine(line.Substring(i,Math.Min(2000,line.Length-i)));
                    }
                }
                Flush();
                Consider(pending,"");
            }
            catch(Exception e) when(Unavailable(e)){}
        }
        var results=new Stack<string>();
        while(hits.Count>0)results.Push(hits.Dequeue());
        return string.Join("\n\n",results);
    }

    static int MatchWord(string passage,string word)
    {
        int at=0;
        while((at=passage.IndexOf(word,at,StringComparison.OrdinalIgnoreCase))>=0)
        {
            int end=at+word.Length;
            if((at==0 || !char.IsLetterOrDigit(passage[at-1])) && (end==passage.Length || !char.IsLetterOrDigit(passage[end])))return at;
            at=end;
        }
        return -1;
    }
}
