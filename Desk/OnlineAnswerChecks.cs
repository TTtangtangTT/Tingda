#if VERIFICATION
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using static EchoDesk.OnlineAnswer;

namespace EchoDesk;

// All requests terminate in this in-memory handler, including those with an
// official-looking URL. Never log payloads, exception text, or credentials.
internal static class OnlineAnswerChecks
{
    private const string Marker = "synthetic-not-for-display";
    private const string Valid = """{"choices":[{"message":{"content":"已连接"},"finish_reason":"stop"}]}""";
    private sealed class Stub(Func<HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        public List<JsonElement> Bodies { get; } = [];
        public List<string> Accept { get; } = [];
        public string Url = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method != HttpMethod.Post || Bodies.Count >= responses.Length)
                throw new Exception("Unexpected extra model request.");
            Url = request.RequestUri!.AbsoluteUri;
            Accept.Add(request.Headers.Accept.Single().MediaType!);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Bodies.Add(json.RootElement.Clone());
            return responses[Bodies.Count-1]();
        }
    }

    private sealed record Result(Stub Stub, string Answer, string Error, bool UsedShorter)
    {
        public JsonElement First => Stub.Bodies[0];
        public JsonElement Last => Stub.Bodies[^1];
        public int Count => Stub.Bodies.Count;
        public bool Ok => Error.Length==0;
    }

    private static Func<HttpResponseMessage> Return(string body = Valid,int status = 200,string mime="application/json") =>
        () => new((HttpStatusCode)status){ Content=new StringContent(body,Encoding.UTF8,mime), ReasonPhrase=Marker };

    private static async Task<Result> Send(Options cfg, Func<HttpResponseMessage>[] responses,
        bool probe=false, bool summary=false, CancellationToken ct=default, Prompt? prompt=null, Prompt? shorter=null)
    {
        var stub = new Stub(responses);
        using var client = new HttpClient(stub);
        var answer = new StringBuilder();
        string error = "";
        bool usedShorter=false;
        try
        {
            var input=probe ? null : prompt ?? new Prompt("模拟系统","模拟资料");
            if (shorter==null)
                await OnlineAnswer.RunAsync(client,cfg,input,s=>answer.Append(s),ct,summary:summary);
            else
                usedShorter=await OnlineAnswer.RunAsync(client,cfg,input,shorter,s=>answer.Append(s),ct,summary:summary);
        }
        catch (InvalidOperationException ex) { error=ex.Message; }
        if (error.Contains(Marker) || error.Contains("模拟资料") || answer.ToString().Contains(Marker))
            throw new Exception("Private model data reached display.");
        return new(stub,answer.ToString(),error,usedShorter);
    }

    internal static async Task RunAsync(Action<string> log)
    {
        int checks = 0;
        void Check(bool valid,string label)
        {
            if(!valid) throw new Exception("Online protocol regression: "+label);
            checks++;
        }
        const string ds = "https://api.deepseek.com", gateway = "https://gateway.invalid";
        var official = new Options(Remote:true,Endpoint:ds,Model:DeepSeekFlash,Key:Marker);
        var custom = official with {Endpoint=gateway+"/v1/", Model="user-selected"};
        Check(IsDeepSeek(ds) && IsDeepSeek("https://API.DEEPSEEK.COM:443/v1/"),"official identity");
        foreach (string host in new[]{"http://api.deepseek.com",ds+":8443",ds+".invalid","https://alias@api.deepseek.com",ds+"?x=1",ds+"#frag",gateway})
            Check(!IsDeepSeek(host),"untrusted or custom endpoint");
        Check(NormalizeEndpoint(ds+"/")==DeepSeekEndpoint && NormalizeEndpoint(" "+DeepSeekEndpoint+"/// ")==DeepSeekEndpoint,"root and slash");
        Check(NormalizeEndpoint(ds+"/v1/")==ds+"/v1/chat/completions" && NormalizeEndpoint(gateway+"/proxy/v1")==gateway+"/proxy/v1/chat/completions","v1 compatibility");
        Check(NormalizeEndpoint(gateway+"/custom/")==gateway+"/custom/" && NormalizeEndpoint(ds+"/custom/")==ds+"/custom/","preserve custom route");
        Check(NormalizeEndpoint("https://api.openai.com/")=="https://api.openai.com/v1/chat/completions","OpenAI root");
        var invalid = await Send(official with {Model="DeepSeek"},[],probe:true);
        Check(invalid.Count==0 && invalid.Error.Contains(DeepSeekFlash) && invalid.Error.Contains(DeepSeekPro),"bare provider name");
        Check(Validate(custom with {Model="deepseek"})==null && Validate(official with {Model="future-version"})==null,"custom IDs");
        foreach (string model in new[]{DeepSeekFlash,DeepSeekPro,"deepseek-v4-flash","deepseek-v4-flash-vision-exp"})
        {
            var v = await Send(official with {Model=model},[Return()],probe:true);
            Check(v.Ok && v.Stub.Url==DeepSeekEndpoint && v.First.GetProperty("model").GetString()==model &&
                v.First.GetProperty("thinking").GetProperty("type").GetString()=="disabled" &&
                v.First.GetProperty("max_tokens").GetInt32()>80,"low latency official probe");
        }
        foreach (var cfg in new[]{custom with {Model=DeepSeekFlash},official with {Endpoint=ds+"/custom"},
            official with {Model="future-version"},official with {Endpoint=ds+":8443/chat/completions"}})
        {
            var v=await Send(cfg,[Return()]);
            Check(v.Ok && !v.First.TryGetProperty("thinking",out _) && v.First.GetProperty("model").GetString()==cfg.Model,"do not change unrelated requests");
        }
        var project=ProjectLibrary.Create([],"模拟资料",default)!;
        var blocked=official with {Project=project};
        foreach(var cfg in new[]{blocked,blocked with {Project=project with {Strict=true},AllowProjectApi=true}})
        {
            var v=await Send(cfg,[],summary:true);
            Check(!v.Ok && v.Count==0,"project permission gate");
            var probe=await Send(cfg,[Return()],probe:true);
            Check(probe.Ok && probe.First.GetProperty("messages")[1].GetProperty("content").GetString()=="请只回复已连接。","probe omits project");
        }
        var summary=await Send(blocked with {AllowProjectApi=true,Stream=false},[Return()],summary:true);
        Check(summary.Ok && !summary.First.GetProperty("stream").GetBoolean() && summary.Stub.Accept.Single()=="application/json" &&
            summary.First.GetProperty("max_tokens").GetInt32()>=2048 && summary.First.TryGetProperty("thinking",out _),"non-stream summary");
        var normal=await Send(custom,[Return()]);
        Check(normal.Ok && normal.First.GetProperty("stream").GetBoolean() && normal.First.GetProperty("max_tokens").GetInt32()==540 &&
            normal.First.GetProperty("temperature").GetDouble()==0.35 && normal.Answer=="已连接","generic Chat Completions");
        foreach (string id in new[]{"gpt-5","gpt-5.4","gpt-6.1-terra","o3-mini"})
        {
            var v=await Send(custom with {Endpoint="https://api.openai.com/v1",Model=id},[Return()],summary:true);
            Check(v.Ok && v.First.GetProperty("messages")[0].GetProperty("role").GetString()=="developer" &&
                v.First.GetProperty("max_completion_tokens").GetInt32()>=2048 && !v.First.TryGetProperty("temperature",out _),"official reasoning parameters");
        }
        var proxy=await Send(custom with {Model="gpt-5"},[Return()]);
        Check(proxy.First.TryGetProperty("max_tokens",out _) && !proxy.First.TryGetProperty("max_completion_tokens",out _),"OpenAI-like gateway");

        string content = """
            {
              "choices":[{"message":{"reasoning_content":"synthetic-not-for-display","content":[
                {"type":"reasoning","text":"synthetic-not-for-display"},
                {"type":"text","text":"第一段"},{"type":"output_text","text":{"value":"和第二段"}}]}}]
            }
            """;
        var blocks=await Send(custom,[Return(content,mime:"text/plain")]);
        Check(blocks.Ok && blocks.Answer=="第一段和第二段","JSON array fragments");
        string stream = """
            : heartbeat
            data: {"choices":[{"delta":{"reasoning_content":"synthetic-not-for-display"}}]}

            data: {"choices":[{"delta":{"content":"<thi"}}]}
            data: {"choices":[{"delta":{"content":"nk>synthetic-not-for-display</thi"}}]}
            data: {"choices":[{"delta":{"content":"nk>正文"}}]}
            data: {"choices":[{"delta":{"content":[{"type":"text","text":"回答"}]}}]}
            data: {"choices":[]}
            data: [DONE]
            """;
        var streamed=await Send(custom,[Return(stream,mime:"text/event-stream")]);
        Check(streamed.Ok && streamed.Answer=="正文回答","SSE text with split private reasoning");
        var multiLine=await Send(custom,[Return("event: message\r\ndata: {\r\ndata: \"choices\":[{\"delta\":{\"content\":\"分行\"}}]\r\ndata: }\r\n\r\ndata: [DONE]\r\n")]);
        Check(multiLine.Ok && multiLine.Answer=="分行","multiline SSE fields and CRLF");
        var comparison=await Send(custom,[Return("""{"choices":[{"message":{"content":"a < b，c <think>隐藏</think>< d，synthe"}}]}""")]);
        Check(comparison.Ok && comparison.Answer=="a < b，c < d，synthe","literal less-than and partial key prefix");
        var reflected=await Send(custom,[Return("""
            data: {"choices":[{"delta":{"content":"synthetic-"}}]}
            data: {"choices":[{"delta":{"content":"not-for-display"}}]}
            data: [DONE]
            """)]);
        Check(!reflected.Ok && reflected.Count==1 && reflected.Answer.Length==0 && reflected.Error.Contains("认证"),"split key echo");
        var eventError=await Send(custom,[Return("event: error\ndata: "+Valid+"\n\n",mime:"text/event-stream")]);
        Check(!eventError.Ok && eventError.Count==1 && eventError.Answer.Length==0,"error event overrides choices");
        var byLength=await Send(custom,[Return("""
            data: {"choices":[{"delta":{"reasoning_content":"synthetic-not-for-display"}}]}
            data: {"choices":[{"delta":{},"finish_reason":"length"}]}
            data: [DONE]
            """)]);
        Check(!byLength.Ok && byLength.Count==1 && byLength.Answer.Length==0 && byLength.Error.Contains("长度"),"empty exhausted stream");
        foreach (var (reason,hint) in new[]{("length","长度"),("content_filter","过滤"),("tool_calls","工具"),("stop","推理")})
        {
            var empty=await Send(official,[Return(JsonSerializer.Serialize(new {choices=new[]{new {
                message=new {content="   ",reasoning_content=Marker},finish_reason=reason }}}))]);
            Check(empty.Count==1 && empty.Answer.Length==0 && empty.Error.Contains(hint),"no visible answer: "+reason);
        }
        var none=await Send(custom,[Return("""{"choices":[]}""")]);
        Check(!none.Ok && none.Count==1 && none.Error.Contains("正文"),"no choices");

        const string unsupportedStream = """{"error":{"code":"unsupported_parameter","param":"stream","message":"synthetic-not-for-display"}}""";
        const string tooLong = """{"error":{"code":"context_length_exceeded","message":"synthetic-not-for-display 模拟资料"}}""";
        const string question="目标跟踪用的是什么算法？", material="目标跟踪采用 ByteTrack，检测采用 YOLOX。";
        var permitted=custom with { Project=ProjectLibrary.Create([],material,default), AllowProjectApi=true };
        var shorter=Questions.Build(permitted,question,"",null);
        var longer=shorter with { User="上轮问答："+new string('旧',1500)+"\n"+shorter.User };
        Task<Result> Ask(Func<HttpResponseMessage>[] replies,CancellationToken ct=default) =>
            Send(permitted,replies,ct:ct,prompt:longer,shorter:shorter);
        static string User(JsonElement payload)=>payload.GetProperty("messages")[1].GetProperty("content").GetString()!;
        var compact=await Ask([Return(tooLong,400),Return()]);
        Check(compact.Ok && compact.UsedShorter && compact.Count==2 && compact.Answer=="已连接","context retry succeeds");
        Check(User(compact.First)==longer.User && User(compact.Last)==shorter.User &&
            User(compact.Last).Length<User(compact.First).Length && User(compact.Last).Contains(question) &&
            User(compact.Last).Contains(material),"compact request retains project evidence and current question");
        Check(compact.First.EnumerateObject().Where(p=>p.Name!="messages").All(p=>
            p.Value.GetRawText()==compact.Last.GetProperty(p.Name).GetRawText()) &&
            compact.Last.GetProperty("messages")[0].GetProperty("content").GetString()==shorter.System,
            "compact retry preserves provider settings and instructions");
        var direct=await Ask([Return()]);
        Check(direct.Ok && !direct.UsedShorter && direct.Count==1 && User(direct.First)==longer.User,"no eager shortening");
        var compatible=await Ask([Return(unsupportedStream,422),Return()]);
        Check(compatible.Ok && !compatible.UsedShorter && compatible.Count==2 && User(compatible.Last)==longer.User,
            "parameter retry keeps full context");
        foreach(var (status,body) in new[]{
            (413,"""{"error":{"type":"prompt_too_long"}}"""),
            (422,"""{"detail":[{"type":"input_too_long"}]}"""),
            (400,"""{"error":{"message":"Maximum context length exceeded","param":"messages"}}"""),
            (400,"""{"error":{"message":"输入长度超过模型限制"}}"""),
            (400,"""{"error":{"message":"This model's maximum context length is 4096 tokens. However, you requested 5,100 input tokens."}}"""),
            (400,"""{"error":{"message":"This model's maximum context length is 4096 tokens. However, you requested 5400 tokens (4900 in the messages, 500 in the completion)."}}"""),
            (400,"""{"error":{"message":"This model's maximum context length is 4096 tokens. However, your messages resulted in 5689 tokens."}}""")})
        {
            var v=await Ask([Return(body,status),Return(stream,mime:"text/event-stream")]);
            Check(v.Ok && v.UsedShorter && v.Count==2 && v.Answer=="正文回答","context rejection "+status);
        }
        var reasoning=await Send(permitted with { Endpoint="https://api.openai.com/v1",Model="o3-mini",Stream=false },
            [Return(tooLong,400),Return()],prompt:longer,shorter:shorter);
        Check(reasoning.Ok && reasoning.UsedShorter && reasoning.Count==2 &&
            reasoning.Last.GetProperty("messages")[0].GetProperty("role").GetString()=="developer" &&
            reasoning.Last.GetProperty("max_completion_tokens").GetInt32()==2048 &&
            reasoning.Stub.Accept.All(s=>s=="application/json"),"compact non-stream reasoning model");
        foreach(var (first,second) in new[]{(tooLong,tooLong),(tooLong,unsupportedStream),(unsupportedStream,tooLong)})
        {
            var v=await Ask([Return(first,400),Return(second,422)]);
            Check(!v.Ok && !v.UsedShorter && v.Count==2 && v.Error.Contains("422"),"single shared retry limit");
        }
        foreach(var (status,body) in new[]{
            (401,tooLong),(429,tooLong),(500,tooLong),(200,tooLong),(413,"Request entity too large"),
            (422,"""{"error":{"code":"invalid_parameter","message":"max_tokens is too large"}}"""),
            (400,"""{"error":{"code":"invalid_api_key","message":"context_length_exceeded"}}"""),
            (400,"""{"error":{"message":"Maximum context length is 4096 tokens."}}"""),
            (400,"""{"error":{"message":"This model's maximum context length is 8192 tokens. However, you requested 9000 tokens in your completion. Please reduce the completion length."}}"""),
            (400,"""{"error":{"code":"invalid_value","param":"messages","message":"This model's maximum context length is 4096 tokens. Your messages contain an unsupported image type."}}"""),
            (400,"""{"error":{"code":"context_length_exceeded","message":"You requested 10000 output tokens."}}"""),
            (400,"""{"error":{"message":"Unsupported parameter: input_too_long","param":"input_too_long"}}"""),
            (400,"""{"error":{"code":"input_too_long"},"choices":[{"delta":{"content":"前文"}}]}"""),
            (400,"""{"error":{"message":"max_tokens exceeds the maximum context length","param":"max_tokens"}}""")})
        {
            var v=await Ask([Return(body,status)]);
            Check(!v.Ok && !v.UsedShorter && v.Count==1,"no retry without explicit input rejection "+status);
        }
        var plainError=await Ask([Return("input is too long",400,"text/plain")]);
        Check(!plainError.Ok && plainError.Count==1,"unstructured error cannot authorize a replay");
        var interrupted=await Ask([Return("data: {\"choices\":[{\"delta\":{\"content\":\"前文\"}}]}\n\ndata: "+tooLong+"\n\n",mime:"text/event-stream")]);
        Check(!interrupted.Ok && interrupted.Count==1 && interrupted.Answer=="前文","no shortening after streamed output");
        foreach(var (probeMode,summaryMode,alternative) in new[]{
            (true,false,shorter),(false,true,shorter),(false,false,null),(false,false,longer)})
        {
            var v=await Send(permitted,[Return(tooLong,400)],probeMode,summaryMode,prompt:longer,shorter:alternative);
            Check(!v.Ok && v.Count==1 && v.Error.Contains("上下文"),"only shorten answers with a smaller alternative");
        }
        var denied=await Send(blocked,[],prompt:longer,shorter:shorter);
        Check(!denied.Ok && denied.Count==0,"compact request requires project permission");
        using(var cancelled=new CancellationTokenSource())
        {
            try
            {
                await Ask([()=>{ cancelled.Cancel(); return Return(tooLong,400)(); }],cancelled.Token);
                Check(false,"context retry cancellation");
            }
            catch(OperationCanceledException) { Check(true,"cancelled before context retry"); }
        }
        var fallback=await Send(custom,[Return(unsupportedStream,400),Return()]);
        Check(fallback.Ok && fallback.Count==2 && !fallback.Last.GetProperty("stream").GetBoolean() &&
            fallback.Stub.Accept.Last()=="application/json" && fallback.Last.TryGetProperty("temperature",out _),"stream fallback only");
        var temp=await Send(custom,[Return("""{"detail":[{"type":"extra_forbidden","loc":["body","temperature"]}]}""",422),Return()]);
        Check(temp.Ok && temp.Count==2 && temp.Last.GetProperty("stream").GetBoolean() && !temp.Last.TryGetProperty("temperature",out _),"remove temperature");
        var plain=await Send(custom,[Return("Streaming is not supported",400,"text/plain"),Return()]);
        Check(plain.Ok && plain.Count==2 && !plain.Last.GetProperty("stream").GetBoolean(),"plain HTTP parameter rejection");
        var nonStream=await Send(custom with {Stream=false},[Return("""{"error":{"message":"temperature is not supported"}}""",400),Return()]);
        Check(nonStream.Ok && nonStream.Count==2 && !nonStream.Last.GetProperty("stream").GetBoolean() &&
            !nonStream.Last.TryGetProperty("temperature",out _),"preserve explicit non-stream mode");
        foreach (string problem in new[]{"Streaming is not supported","此模型不支持参数 stream","stream=true not allowed"})
        {
            var fallbackByText=await Send(custom,[Return(JsonSerializer.Serialize(new {error=new {message=problem}}),422),Return()]);
            Check(fallbackByText.Ok && fallbackByText.Count==2 && !fallbackByText.Last.GetProperty("stream").GetBoolean(),"named stream incompatibility");
        }
        var limit=await Send(custom with {Stream=false},[Return("""{"error":{"message":"Unsupported parameter: 'max_tokens'. Use 'max_completion_tokens' instead."}}""",400),Return()]);
        Check(limit.Ok && limit.Count==2 && !limit.Last.GetProperty("stream").GetBoolean() &&
            limit.Last.GetProperty("max_completion_tokens").GetInt32()==540 && !limit.Last.TryGetProperty("max_tokens",out _),"rename token budget");
        var explicitJson=await Send(custom with {Stream=false},[Return(unsupportedStream,400)]);
        Check(explicitJson.Count==1 && !explicitJson.Ok,"never retry as streaming");
        var twice=await Send(custom,[Return(unsupportedStream,400),Return(unsupportedStream,422)]);
        Check(twice.Count==2 && twice.Error.Contains("422"),"single compatibility retry");
        foreach (var (status,hint) in new[]{(400,"参数"),(401,"密钥"),(402,"余额"),(403,"权限"),(404,"地址"),
            (408,"超时"),(422,"参数"),(429,"频繁"),(500,"暂时"),(503,"暂时")})
        {
            string body=status is 400 or 422 ? """{"error":{"message":"synthetic-not-for-display 模拟资料"}}""" : unsupportedStream;
            var v=await Send(custom,[Return(body,status)]);
            Check(v.Count==1 && v.Error.Contains(status.ToString()) && v.Error.Contains(hint),"HTTP "+status);
        }
        var quota=await Send(custom,[Return("""{"error":{"code":"insufficient_quota","message":"unsupported stream"}}""",400)]);
        Check(quota.Count==1 && quota.Error.Contains("额度"),"no quota retry");
        foreach (string problem in new[]{"Tool calls are not supported; stream is available.",
            "Please set max_tokens lower. This input is unsupported.","Unknown parameter: stream_options",
            "Permission denied: unsupported stream","Rate limit: unsupported stream","Unsupported stream: request timeout",
            "Unsupported stream: balance too low","unsupported stream due to invalid API key"})
        {
            var rejected=await Send(custom,[Return(JsonSerializer.Serialize(new {error=new {message=problem}}),400)]);
            Check(!rejected.Ok && rejected.Count==1,"avoid ambiguous or unrelated retries");
        }
        var badJson=await Send(custom,[Return("{invalid:"+Marker)]);
        Check(!badJson.Ok && badJson.Count==1 && badJson.Error.Contains("格式"),"malformed successful response");
        var error200=await Send(custom,[Return(unsupportedStream)]);
        Check(error200.Count==1 && !error200.Ok,"no successful HTTP retry");
        var inBand=await Send(custom,[Return("data: {\"choices\":[{\"delta\":{\"content\":\"前文\"}}]}\r\n\r\ndata: "+unsupportedStream+"\r\n",mime:"text/event-stream")]);
        Check(!inBand.Ok && inBand.Count==1 && inBand.Answer=="前文","stream error after visible output");
        var oversized=await Send(custom,[Return(unsupportedStream+new string(' ',9000),400)]);
        Check(oversized.Count==1 && oversized.Error.Contains("400"),"bounded error decoding");
        var timeout=await Send(custom,[()=>throw new TaskCanceledException(Marker)]);
        Check(timeout.Count==1 && timeout.Error.Contains("超时"),"no timeout replay");
        var disconnected=await Send(custom,[()=>throw new HttpRequestException(Marker)]);
        Check(disconnected.Count==1 && disconnected.Error.Contains("网络"),"no transport replay");
        try
        {
            await Send(custom,[],ct:new CancellationToken(true));
            Check(false,"pre-cancelled request");
        }
        catch (OperationCanceledException) { Check(true,"cancel propagated"); }
        log($"PASS {checks} offline Chat Completions checks: permissions, request format, stream, retry limits and redaction");
    }
}
#endif
