using System.Text.Json;

namespace LocDex;

internal sealed record BasaltBenchmarkRequest(string Id,
    double? PromptTokens,double? Reused,double? OutputTokens,
    double? PromptMs,double? TtftS,double? DurationS,double? DecodeTokS,
    double? DraftsOffered,double? DraftsAccepted);

internal static class BasaltBenchmarkMetrics
{
    internal static BasaltBenchmarkRequest? Find(JsonElement metrics,string requestId)
    {
        if(requestId is null||!metrics.TryGetProperty("requests",out var requests)||requests.ValueKind!=JsonValueKind.Array)return null;
        BasaltBenchmarkRequest? match=null;
        foreach(var request in requests.EnumerateArray())
        {
            if(!string.Equals(Text(request,"id"),requestId,StringComparison.Ordinal))continue;
            if(match!=null)return null;
            match=new BasaltBenchmarkRequest(requestId,
                Number(request,"prompt_tokens"),Number(request,"reused"),Number(request,"output_tokens"),
                Number(request,"prompt_ms"),Number(request,"ttft_s"),Number(request,"duration_s"),
                Number(request,"decode_tok_s"),Number(request,"drafts_offered"),Number(request,"drafts_accepted"));
        }
        return match;
    }

    static JsonElement Field(JsonElement obj,string name)=>obj.ValueKind==JsonValueKind.Object&&obj.TryGetProperty(name,out var field)?field:default;
    static string? Text(JsonElement obj,string name)=>Field(obj,name) is {ValueKind:JsonValueKind.String} field?field.GetString():null;
    static double? Number(JsonElement obj,string name)=>Field(obj,name) is {ValueKind:JsonValueKind.Number} f && f.TryGetDouble(out var n) && double.IsFinite(n) && n>=0?n:null;
}
