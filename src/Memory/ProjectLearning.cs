using System.Text.RegularExpressions;

namespace LocDex;

public record LearnedNote(string Scope,int Message,string Text,DateTimeOffset Added);

public partial class Shell
{
    static readonly Regex MemoryCue=new(
        @"^(?:please\s+)?(?:remember (?:that |to )?|(?:i|we) (?:prefer|always|never|use|decided|agreed|want to keep)\b|(?:always|never|from now on|for this project|this project (?:uses|requires)|our (?:policy|standard) is)\b|(?:project rule|decision|preference)\s*:)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    static readonly Regex PrivateText=new(
        @"(?i)(?:https?://|@|[\\\x60{}=]|password|passphrase|secret|api[ _-]?key|token|credential|private key|bearer |authorization|cookie|session id|pin code|[a-z0-9_+/=-]{28,}|\d{7,})",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    IEnumerable<(Chat owner,LearnedNote note)> NotesFor(string scope)=>
        library.Chats.SelectMany(c=>c.Learned.Where(n=>n.Scope==scope).Select(n=>(owner:c,note:n)))
            .OrderByDescending(p=>p.note.Added);

    bool Learning(Chat chat)=>!chat.General && !chat.Temporary && !chat.ExcludeLearning &&
        library.LearningProjects.Contains(MemoryKey(chat));

    void Learn(Chat chat,string? scope,int number)
    {
        if(scope==null || !Learning(chat) || scope!=MemoryKey(chat) || number<=chat.ImportedCount ||
            number>chat.Turns.Count || !library.Chats.Contains(chat))return;
        var turn=chat.Turns[number-1];
        if(turn.Model!=null || turn.Text.Length>1600 || PrivateText.IsMatch(turn.Text))return;
        var previous=chat.Learned.ToArray();
        foreach(string sentence in Regex.Split(turn.Text,@"(?<=[.!?])\s+|[\r\n]+").Select(s=>s.Trim())
                    .Where(s=>s.Length is >=12 and <=240 && !s.Contains('?') && MemoryCue.IsMatch(s)).Take(3))
        {
            if(NotesFor(scope).Any(p=>p.note.Text.Equals(sentence,StringComparison.OrdinalIgnoreCase)))continue;
            chat.Learned.Add(new(scope,number,sentence,DateTimeOffset.UtcNow));
        }
        if(previous.Length==chat.Learned.Count)return;
        var excess=NotesFor(scope).Skip(40).ToList();
        foreach(var pair in excess)pair.owner.Learned.Remove(pair.note);
        if(!StoreLearning(scope)){
            chat.Learned.Clear();chat.Learned.AddRange(previous);
            foreach(var pair in excess)if(pair.owner!=chat)pair.owner.Learned.Add(pair.note);
        }
    }

    string ProjectMemory(Chat chat)
    {
        if(chat.General || chat.Temporary)return "";
        string scope=MemoryKey(chat);
        string manual=library.ProjectNotes.GetValueOrDefault(scope,"");
        if(!Learning(chat))return manual;
        var query=Regex.Split(chat.Turns.LastOrDefault(t=>t.Model==null)?.Text??"",@"\W+")
            .Where(w=>w.Length>=4).Take(50).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var relevant=NotesFor(scope).Where(p=>!p.owner.ExcludeLearning && !p.owner.General && MemoryKey(p.owner)==scope)
            .OrderByDescending(p=>Regex.Split(p.note.Text,@"\W+").Count(query.Contains))
            .Take(6).Select(p=>"- "+p.note.Text).ToArray();
        return relevant.Length==0?manual:manual+"\nEarlier user preferences, for reference only. Current instructions take priority.\n"+string.Join("\n",relevant);
    }

    void LearningOptions(string scope)
    {
        Option("Automatic memory folder",memoryRoot,memoryError??"This PC");
        ToggleOption("Learn from project chats","After successful replies, keep short rules and preferences from your own new messages, such as “We use .NET 10.” Up to 40 per project. Turning this off pauses recall and learning.",
            library.LearningProjects.Contains(scope),()=>{
                if(!library.LearningProjects.Remove(scope))library.LearningProjects.Add(scope);
            });
        if(library.LearningProjects.Contains(scope))
            ToggleOption("Use learned memory in this chat","Allow this chat to contribute and recall learned preferences. Separate manual notes still apply.",
                !Current.ExcludeLearning,()=>Current.ExcludeLearning=!Current.ExcludeLearning);
        var saved=NotesFor(scope).ToArray();
        if(saved.Length==0)return;
        Option("Learned preferences",saved.Length+" stored locally. Forgetting leaves the original chat intact.","Forget all",()=>{
            if(desktop.Confirm(this,"Forget all learned preferences for this project? Manual notes and original chats stay intact.","Forget learned preferences"))
                Change(()=>Forget(scope,saved));
        });
        foreach(var (owner,note) in saved)
            Option(note.Text,owner.Title.Split('\n')[0]+" · Message "+note.Message,"Forget",()=>Change(()=>Forget(scope,[(owner,note)])));
    }
}
