namespace LocDex;

// Task state for one reply: the ledger that was last saved plus the user requests
// that still need answering. Every mutation hands back a fresh array, so the
// in-flight reply can be compared with what was already on disk.
public sealed class ConversationTaskSession
{
    ConversationTask[] tasks=Array.Empty<ConversationTask>();
    readonly List<string> requests=[];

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
        AddRequests(turns.Skip((ledger>=0?ledger:latest)+1));
    }

    // Newest user text only; blank turns carry no request.
    public void AddRequests(IEnumerable<Turn> turns)
    {
        foreach(Turn? turn in turns ?? Array.Empty<Turn>())
            if(turn is {Model:null}&&turn.Text is {} text&&!string.IsNullOrWhiteSpace(text))
                requests.Add(text.Trim());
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
        var ledger=ConversationTasks.Add(before,proposals.Keys);
        var assessments=(review?.Checks ?? Array.Empty<ConversationTaskCheck>())
            .Where(check=>check is not null&&known.Contains(check.Id));
        var next=ConversationTasks.Check(ledger,assessments);

        var updated=new List<ConversationTask>(next.Length);
        foreach(ConversationTask task in next)
        {
            if(!known.Contains(task.Id)&&proposals.TryGetValue(task.Requirement,out var proposal))
                updated.Add(task with {Status=proposal.Status,Evidence=proposal.Evidence});
            else updated.Add(task);
        }
        return updated.ToArray();
    }

    // No usable review: every request stays open on the ledger.
    public ConversationTask[] Unchecked()=>ConversationTasks.Add(tasks,requests);

    static Dictionary<string,ConversationTaskProposal> Distinct(ConversationTaskProposal[]? rows)
    {
        var map=new Dictionary<string,ConversationTaskProposal>(StringComparer.OrdinalIgnoreCase);
        foreach(var group in (rows ?? []).Where(row=>row!=null&&!string.IsNullOrWhiteSpace(row.Requirement))
                    .GroupBy(row=>row.Requirement.Trim(),StringComparer.OrdinalIgnoreCase))
            if(group.Count()==1)map.Add(group.Key,group.Single());
        return map;
    }
}
