#if FLOW_TEST
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace LocDex;

public partial class Shell
{
    private sealed class ConversationServer:HttpMessageHandler
    {
        internal int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
        {
            if(request.RequestUri!.AbsolutePath=="/health")return Response("""{"status":"ok","service":"basalt","model":"Fixture","loaded":true,"max_context":32768}""");
            if(request.RequestUri.AbsolutePath!="/v1/chat/completions")throw new InvalidOperationException("Unexpected task fixture endpoint.");
            string body=await request.Content!.ReadAsStringAsync(cancellation);
            using var json=JsonDocument.Parse(body);
            if(json.RootElement.TryGetProperty("tools",out _))throw new InvalidOperationException("A direct reply or audit exposed unnecessary tools.");
            string answer=++Calls switch
            {
                1=>"Alpha",
                2=>"""{"newTasks":[{"requirement":"Return Alpha","status":"done","evidence":"answer:Alpha"},{"requirement":"Return Beta","status":"open","evidence":"Beta was omitted"}],"checks":[]}""",
                3 when body.Contains("Return Beta",StringComparison.Ordinal)=>"Alpha and Beta",
                4=>"""{"newTasks":[],"checks":[{"id":1,"status":"done","evidence":"answer:Alpha"},{"id":2,"status":"done","evidence":"answer:Beta"}]}""",
                _=>throw new InvalidOperationException("The task fixture lost the repair instruction or repeated it.")
            };
            var data=JsonSerializer.Serialize(new {choices=new[]{new {delta=new {content=answer},finish_reason="stop"}}});
            return Response("data: "+data+"\n\ndata: [DONE]\n\n");
        }

        private static HttpResponseMessage Response(string content)=>new(HttpStatusCode.OK){Content=new StringContent(content)};
    }

    private static async Task<int> CheckConversationTasks()
    {
        var server=new ConversationServer();
        Basalt.FollowFixture(server,stubTaskAudit:false);
        Turn[] request=[new("Return Alpha and also return Beta.",[])];
        var session=new ConversationTaskSession(request);
        var reply=new List<string>();
        await Basalt.Chat("Fixture",request,"",false,reply.Add,CancellationToken.None,taskSession:session);
        if(server.Calls!=4 || reply.Count!=1 || reply[0]!="Alpha and Beta" ||
            session.Tasks.Length!=2 || session.Tasks.Any(task=>task.Status!="done"))
            throw new InvalidOperationException("The first draft escaped before all parts were checked.");

        var saved=new Turn(reply[0],[],Model:"Fixture",Work:new ReplyWork(100," "){Tasks=session.Tasks});
        var reopened=JsonSerializer.Deserialize<Turn>(JsonSerializer.Serialize(saved))!;
        var next=new ConversationTaskSession([request[0],reopened,new("Also return Gamma.",[])]);
        if(!next.Tasks.SequenceEqual(session.Tasks) || next.Requests.Single()!="Also return Gamma.")
            throw new InvalidOperationException("The next utterance lost the reopened task ledger.");

        var bad=new ConversationTaskReview([new("Run tests","done","tool:1"),new("Return Z","done","answer:Z")],[]);
        if(Basalt.ValidateTaskEvidence(bad,next.Requests,reply[0],[null]).NewTasks.Any(task=>task.Status!="open"))
            throw new InvalidOperationException("Missing evidence was accepted as completion.");
        if(ConversationTaskReview.TryParse("""{"newTasks":[],"checks":[{"id":1,"status":"done","evidence":"answer:A"},{"id":1,"status":"done","evidence":"answer:B"}]}""",out _))
            throw new InvalidOperationException("Duplicate task checks were accepted.");
        Console.WriteLine("PASS conversation repair, persisted task state, no unnecessary tools and evidence validation");
        return 0;
    }
}
#endif
