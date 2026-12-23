namespace LocDex;

public record ConversationTask(int Id,string Requirement,string Status="open",string? Evidence=null);

public record ConversationTaskCheck(int Id,string Status,string Evidence);

internal static class ConversationTasks
{
    static readonly string[] Statuses={"done","open","blocked","superseded"};

    static bool Allowed(string status)
    {
        foreach(string allowed in Statuses)if(string.Equals(status,allowed,StringComparison.Ordinal))return true;
        return false;
    }

    // Fresh array: earlier tasks keep their identity, status and evidence. New
    // requirements are trimmed, matched ordinal-ignore-case against everything
    // already on the ledger, and given positive increasing IDs.
    public static ConversationTask[] Add(ConversationTask[]? existing,IEnumerable<string>? requirements)
    {
        var previous=existing ?? Array.Empty<ConversationTask>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next=new List<ConversationTask>(previous.Length);
        int highest=0;
        foreach(ConversationTask? task in previous)
        {
            if(task is null)continue;
            next.Add(task);
            if(task.Id>highest)highest=task.Id;
            if(!string.IsNullOrWhiteSpace(task.Requirement))seen.Add(task.Requirement.Trim());
        }
        foreach(string? raw in requirements ?? Array.Empty<string>())
        {
            if(string.IsNullOrWhiteSpace(raw))continue;
            string requirement=raw.Trim();
            if(!seen.Add(requirement))continue;
            next.Add(new ConversationTask(++highest,requirement));
        }
        return next.ToArray();
    }

    // Fresh array: a task changes only when exactly one well-formed assessment
    // names its known ID. Repeated IDs, unknown IDs, unknown statuses and blank
    // evidence are all rejected, so no bad or duplicate assessment can close a
    // task. Omitted tasks keep their status and evidence verbatim.
    public static ConversationTask[] Check(ConversationTask[]? tasks,IEnumerable<ConversationTaskCheck>? assessments)
    {
        var ledger=tasks ?? Array.Empty<ConversationTask>();
        var counts=new Dictionary<int,int>();
        var first=new Dictionary<int,ConversationTaskCheck>();
        foreach(ConversationTaskCheck? assessment in assessments ?? Array.Empty<ConversationTaskCheck>())
        {
            if(assessment is null)continue;
            counts[assessment.Id]=counts.GetValueOrDefault(assessment.Id)+1;
            first.TryAdd(assessment.Id,assessment);
        }
        var next=new List<ConversationTask>(ledger.Length);
        foreach(ConversationTask? task in ledger)
        {
            if(task is null)continue;
            ConversationTaskCheck? assessment=counts.GetValueOrDefault(task.Id)==1 &&
                first.TryGetValue(task.Id,out ConversationTaskCheck? found) ? found : null;
            bool usable=assessment is not null && Allowed(assessment.Status) &&
                !string.IsNullOrWhiteSpace(assessment.Evidence);
            next.Add(usable ? task with {Status=assessment!.Status,Evidence=assessment.Evidence} : task);
        }
        return next.ToArray();
    }
}
