using System.Text;
using System.Text.RegularExpressions;

namespace LocDex;

// A reply can split punctuation, words and Markdown fences across network deltas.
internal sealed class SpeechSentences
{
    readonly StringBuilder pending=new();
    int ticks;
    bool fenced;
    static readonly Regex Abbreviation=new(@"\b(?:Mr|Mrs|Ms|Dr|Prof|St|e\.g|i\.e)\.$",RegexOptions.IgnoreCase);
    internal IEnumerable<string> Push(string delta,bool final=false)
    {
        foreach(char c in delta){
            if(c=='\x60'){
                if(++ticks==3){
                    ticks=0;
                    fenced=!fenced;
                    if(fenced){
                        var prefix=pending.ToString().Trim();
                        pending.Clear();
                        if(prefix.Any(char.IsLetterOrDigit))yield return prefix;
                        yield return "Code is shown in the chat.";
                    }
                }
                continue;
            }
            ticks=0;
            if(fenced)continue;
            if(char.IsWhiteSpace(c) && pending.Length>0 &&
                (c=='\n' || pending.Length>=230 || pending[^1] is '!' or '?' or '…' ||
                 pending[^1]=='.' && !Abbreviation.IsMatch(pending.ToString()))){
                var sentence=pending.ToString().Trim();
                pending.Clear();
                if(sentence.Any(char.IsLetterOrDigit))yield return sentence;
            }
            if(pending.Length>0 || !char.IsWhiteSpace(c))pending.Append(c);
        }
        if(final && pending.Length>0){
            var tail=pending.ToString().Trim();
            pending.Clear();
            if(tail.Any(char.IsLetterOrDigit))yield return tail;
        }
    }
    internal bool AtBoundary=>pending.Length>0 && pending[^1] is '.' or '?' or '!' && !Abbreviation.IsMatch(pending.ToString());
}
