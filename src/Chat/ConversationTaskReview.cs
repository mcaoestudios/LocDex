using System.Text.Json;

namespace LocDex;

// One suggested ledger row from a review response. No ID here on purpose:
// ConversationTasks.Add mints IDs for requirements that are genuinely new.
public record ConversationTaskProposal(string Requirement,string Status,string Evidence);

// Parsed review response: rows to add and assessments to apply. An empty review is
// a valid answer ("nothing to change"); a malformed answer is not a review at all.
public record ConversationTaskReview(ConversationTaskProposal[] NewTasks,ConversationTaskCheck[] Checks)
{
    const int MaxInput=24000;
    const int MaxRows=32;
    static readonly string[] Statuses={"done","open","blocked","superseded"};

    static bool Allowed(string status)
    {
        foreach(string allowed in Statuses)if(string.Equals(status,allowed,StringComparison.Ordinal))return true;
        return false;
    }

    // Strict response contract: at most 24,000 characters, an optional enclosing
    // markdown fence, then a camelCase object holding exactly newTasks and checks.
    // Any malformed, unknown or oversized content fails closed with review=null.
    public static bool TryParse(string response,out ConversationTaskReview? review)
    {
        review=null;
        if(string.IsNullOrWhiteSpace(response)||response.Length>MaxInput)return false;
        if(!Unfence(response,out string body))return false;
        JsonDocument document;
        try{document=JsonDocument.Parse(body);}
        catch(JsonException){return false;}
        using(document)
        {
            if(document.RootElement.ValueKind!=JsonValueKind.Object)return false;
            if(!KnownMembers(document.RootElement,"newTasks","checks"))return false;
            if(!TryArray(document.RootElement,"newTasks",out JsonElement proposals))return false;
            if(!TryArray(document.RootElement,"checks",out JsonElement assessments))return false;
            if(!ReadProposals(proposals,out ConversationTaskProposal[] added))return false;
            if(!ReadChecks(assessments,out ConversationTaskCheck[] checked_))return false;
            review=new ConversationTaskReview(added,checked_);
            return true;
        }
    }

    // A single enclosing ``` or ```json fence is tolerated; an unterminated fence,
    // a bare fence or a broken info string is not, so it reaches the parser and fails.
    static bool Unfence(string response,out string body)
    {
        body=string.Empty;
        string text=response.Trim();
        if(!text.StartsWith("```",StringComparison.Ordinal)){body=text;return true;}
        if(text.Length<"```".Length*2||!text.EndsWith("```",StringComparison.Ordinal))return false;
        string inner=text.Substring(3,text.Length-6).Trim();
        if(inner.StartsWith("json",StringComparison.OrdinalIgnoreCase))
        {
            inner=inner.Substring(4);
            if(inner.Length>0&&!char.IsWhiteSpace(inner[0]))return false;
            inner=inner.Trim();
        }
        if(inner.Length==0)return false;
        body=inner;
        return true;
    }

    // Exact member set: unknown keys, repeated keys and missing newTasks/checks all fail.
    static bool KnownMembers(JsonElement obj,params string[] names)
    {
        int count=0;
        foreach(JsonProperty property in obj.EnumerateObject())
        {
            bool known=false;
            foreach(string name in names)if(string.Equals(property.Name,name,StringComparison.Ordinal)){known=true;break;}
            if(!known)return false;
            count++;
        }
        return count==names.Length;
    }

    // Models sometimes add an explanatory note to a row. Ignore only these
    // descriptive fields; required members and duplicate keys remain strict.
    static bool RowMembers(JsonElement obj,params string[] required){
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var property in obj.EnumerateObject()){
            if(!seen.Add(property.Name))return false;
            if(required.Contains(property.Name,StringComparer.Ordinal))continue;
            if(property.Name is not ("explanation" or "note") || property.Value.ValueKind!=JsonValueKind.String)return false;
        }
        return required.All(seen.Contains);
    }

    static bool TryArray(JsonElement obj,string name,out JsonElement array)
    {
        array=default;
        if(!obj.TryGetProperty(name,out JsonElement value))return false;
        if(value.ValueKind!=JsonValueKind.Array)return false;
        if(value.GetArrayLength()>MaxRows)return false;
        array=value;
        return true;
    }

    static bool Text(JsonElement obj,string name,out string text)
    {
        text=string.Empty;
        if(!obj.TryGetProperty(name,out JsonElement value))return false;
        if(value.ValueKind!=JsonValueKind.String)return false;
        string? raw=value.GetString();
        if(string.IsNullOrWhiteSpace(raw))return false;
        text=raw!.Trim();
        return true;
    }

    static bool ReadProposals(JsonElement array,out ConversationTaskProposal[] rows)
    {
        rows=[];
        var parsed=new List<ConversationTaskProposal>();
        foreach(JsonElement item in array.EnumerateArray())
        {
            if(item.ValueKind!=JsonValueKind.Object)return false;
            if(!RowMembers(item,"requirement","status","evidence"))return false;
            if(!Text(item,"requirement",out string requirement))return false;
            if(!Text(item,"status",out string status)||!Allowed(status))return false;
            if(!Text(item,"evidence",out string evidence))return false;
            parsed.Add(new ConversationTaskProposal(requirement,status,evidence));
        }
        rows=parsed.ToArray();
        return true;
    }

    // Check rows carry the ledger ID they assess: positive integers only, and every
    // ID must be unique so one task can never receive two competing assessments.
    static bool ReadChecks(JsonElement array,out ConversationTaskCheck[] rows)
    {
        rows=[];
        var parsed=new List<ConversationTaskCheck>();
        var seen=new HashSet<int>();
        foreach(JsonElement item in array.EnumerateArray())
        {
            if(item.ValueKind!=JsonValueKind.Object)return false;
            if(!RowMembers(item,"id","status","evidence"))return false;
            if(!item.TryGetProperty("id",out JsonElement idElement))return false;
            if(idElement.ValueKind!=JsonValueKind.Number)return false;
            if(!idElement.TryGetInt32(out int id)||id<=0)return false;
            if(!seen.Add(id))return false;
            if(!Text(item,"status",out string status)||!Allowed(status))return false;
            if(!Text(item,"evidence",out string evidence))return false;
            parsed.Add(new ConversationTaskCheck(id,status,evidence));
        }
        rows=parsed.ToArray();
        return true;
    }
}
