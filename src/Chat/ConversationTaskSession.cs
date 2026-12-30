namespace LocDex;

// Task state for one reply: the ledger that was last saved plus the user requests
// that still need answering. Every mutation hands back a fresh array, so the
// in-flight reply can be compared with what was already on disk.
public sealed class ConversationTaskSession
{
    ConversationTask[] tasks=Array.Empty<ConversationTask>();
    readonly List<string> requests=[];
    readonly HashSet<string> reviewedRequests=new(StringComparer.OrdinalIgnoreCase);

    static string[] NumberedTasks(string text){
        var matches=System.Text.RegularExpressions.Regex.Matches(text,@"(?<!\S)(\d{1,2})[.)]\s+");
        if(matches.Count<2 || matches[0].Groups[1].Value!="1")return [];
        for(int i=0;i<matches.Count;i++)if(matches[i].Groups[1].Value!=(i+1).ToString())return [];
        var result=new List<string>();
        for(int i=0;i<matches.Count;i++){
            int start=matches[i].Index+matches[i].Length;
            int end=i+1<matches.Count?matches[i+1].Index:text.Length;
            string item=text[start..end].Trim();
            if(i==matches.Count-1){
                var constraint=System.Text.RegularExpressions.Regex.Match(item,@"(?i)(?<=[.!?])\s+(?:Do not|Don't|Only|Leave|Keep|Never)\b");
                if(constraint.Success)item=item[..constraint.Index].Trim();
            }
            if(item.Length==0)return [];
            result.Add(item);
        }
        return result.ToArray();
    }

    public ConversationTask[] Tasks
    {
        get=>tasks;
        set=>tasks=value ?? Array.Empty<ConversationTask>();
    }

    public IReadOnlyList<string> Requests=>requests;

    // Rebuild from the conversation: take the newest assistant turn that carries a
    // saved ledger, then the user text that follows it. Without any saved ledger
    // fall back to the user text after the newest assistant turn, which is the
    // whole pending request thread for a fresh chat.
    public ConversationTaskSession(Turn[] turns)
    {
        if(turns is null)return;
        int ledger=-1,latest=-1;
        for(int index=0;index<turns.Length;index++)
        {
            if(turns[index] is not {} turn||turn.Model is null)continue;
            latest=index;
            if(turn.Work?.Tasks is {} saved&&saved.Length>0)ledger=index;
        }
        if(ledger>=0&&turns[ledger]!.Work!.Tasks is {} copy)tasks=copy.ToArray();
        AddRequests(turns.Skip(latest+1));
    }

    // Newest user text only; blank turns carry no request.
    public void AddRequests(IEnumerable<Turn> turns)
    {
        foreach(Turn? turn in turns ?? Array.Empty<Turn>())
            if(turn is {Model:null}&&turn.Text is {} text&&!string.IsNullOrWhiteSpace(text))
            {
                string request=text.Trim();
                requests.Add(request);
                tasks=ConversationTasks.Add(tasks,NumberedTasks(request));
            }
    }

    // Apply one review and return the resulting ledger. Assessments may only move
    // tasks that were already on the ledger, so a review can never close a row it
    // invented. New requirements go through Add first to get their real IDs, then
    // each distinct proposal paints its status and evidence onto the row it created.
    public ConversationTask[] Evaluate(ConversationTaskReview review)
    {
        var before=tasks;
        var known=new HashSet<int>();
        foreach(ConversationTask? task in before)if(task is not null)known.Add(task.Id);

        var proposals=Distinct(review?.NewTasks);
        foreach(string key in proposals.Keys.ToArray())
            if(System.Text.RegularExpressions.Regex.IsMatch(key,@"(?i)^(?:do not|don't|never)\s+(?:change|modify|edit|create|run|use|access|install|delete|remove)\b") &&
               requests.Any(request=>request.Contains(key,StringComparison.OrdinalIgnoreCase)))proposals.Remove(key);
        var matched=new List<ConversationTaskCheck>();
        foreach(string key in proposals.Keys.ToArray()){
            var candidates=before.Where(task=>SameRequirement(task.Requirement,key)).ToArray();
            if(candidates.Length!=1)continue;
            var proposal=proposals[key];
            matched.Add(new(candidates[0].Id,proposal.Status,proposal.Evidence));
            proposals.Remove(key);
        }
        var ledger=ConversationTasks.Add(before,proposals.Keys);
        var assessments=(review?.Checks ?? Array.Empty<ConversationTaskCheck>())
            .Where(check=>check is not null&&known.Contains(check.Id)).ToList();
        foreach(var check in matched)if(!assessments.Any(existing=>existing.Id==check.Id))assessments.Add(check);
        var next=ConversationTasks.Check(ledger,assessments);

        var updated=new List<ConversationTask>(next.Length);
        foreach(ConversationTask task in next)
        {
            if(!known.Contains(task.Id)&&proposals.TryGetValue(task.Requirement,out var proposal))
                updated.Add(task with {Status=proposal.Status,Evidence=proposal.Evidence});
            else updated.Add(task);
        }
        if(review!=null && (review.NewTasks.Length>0 || review.Checks.Length>0))
            foreach(string request in requests)reviewedRequests.Add(request);
        return updated.ToArray();
    }

    // No usable review: every request stays open on the ledger.
    public ConversationTask[] Unchecked()=>ConversationTasks.Add(tasks,requests.Where(request=>
        !reviewedRequests.Contains(request) && NumberedTasks(request).Length==0));

    static bool SameRequirement(string a,string b){
        static string[] Words(string s)=>System.Text.RegularExpressions.Regex.Matches(s.ToLowerInvariant(),@"[\p{L}\p{N}_]+")
            .Select(m=>m.Value).ToArray();
        var aWords=Words(a);var bWords=Words(b);
        if(aWords.SequenceEqual(bWords))return true;
        var x=aWords.ToHashSet();var y=bWords.ToHashSet();
        int shared=x.Intersect(y).Count(),union=x.Union(y).Count();
        return shared>=4 && union>0 && (double)shared/union>=0.75;
    }

    static Dictionary<string,ConversationTaskProposal> Distinct(ConversationTaskProposal[]? rows)
    {
        var map=new Dictionary<string,ConversationTaskProposal>(StringComparer.OrdinalIgnoreCase);
        foreach(var group in (rows ?? []).Where(row=>row!=null&&!string.IsNullOrWhiteSpace(row.Requirement))
                    .GroupBy(row=>row.Requirement.Trim(),StringComparer.OrdinalIgnoreCase))
            if(group.Count()==1)map.Add(group.Key,group.Single());
        return map;
    }
}
