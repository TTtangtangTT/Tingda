using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EchoDesk;

internal static class OnlineAnswer
{
    internal const string DeepSeekEndpoint = "https://api.deepseek.com/chat/completions";
    internal const string DeepSeekFlash = "deepseek-flash";
    internal const string DeepSeekPro = "deepseek-v4-pro";
    private const int ErrorLimit = 8192, FrameLimit = 256 * 1024;
    private static readonly HttpClient Client = new(new SocketsHttpHandler {
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(12),
        PooledConnectionLifetime = TimeSpan.FromMinutes(3)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private static bool Official(string endpoint, string host) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Port == 443 &&
        uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && !endpoint.Contains('@') &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0;

    internal static bool IsDeepSeek(string endpoint) => Official(endpoint, "api.deepseek.com");

    internal static string NormalizeEndpoint(string text)
    {
        string endpoint = text.Trim();
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 || uri.UserInfo.Length != 0) return endpoint;
        string clean = endpoint.TrimEnd('/');
        if (uri.AbsolutePath.TrimEnd('/').EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            return clean + "/chat/completions";
        bool deepSeek = IsDeepSeek(endpoint);
        if (!deepSeek && !Official(endpoint, "api.openai.com")) return endpoint;
        return uri.AbsolutePath.TrimEnd('/') switch
        {
            "" => deepSeek ? DeepSeekEndpoint : "https://api.openai.com/v1/chat/completions",
            "/chat/completions" or "/v1/chat/completions" => clean,
            _ => endpoint
        };
    }

    public static string? Validate(Options o)
    {
        if (!o.Remote) return null;
        if (!Uri.TryCreate(o.Endpoint, UriKind.Absolute, out var uri)
            || !(uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback))
            || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return "请填写完整 HTTPS 地址。本机服务可用 http://127.0.0.1，地址不能包含密钥、参数或账号。";
        if (string.IsNullOrWhiteSpace(o.Model)) return "请填写模型名称。";
        if (IsDeepSeek(o.Endpoint) && o.Model.Trim().Equals("deepseek",StringComparison.OrdinalIgnoreCase))
            return $"请把模型名 deepseek 改为 {DeepSeekFlash} 或 {DeepSeekPro}，然后重新测试。";
        if (!uri.IsLoopback && o.Key.Length == 0) return "请填写服务商提供的 API 密钥。";
        if (o.Key.Any(c => c <= 32 || c > 126)) return "密钥中不能有空格、换行或非英文字符。";
        return null;
    }

    public static Task ProbeAsync(Options o, CancellationToken ct) =>
        RunAsync(Client, o, null, static _=>{}, ct);

    internal static Task SummarizeAsync(Options cfg, Prompt prompt, Action<string> delta, CancellationToken ct) =>
        RunAsync(Client, cfg, prompt, delta, ct, summary:true);

    // The opt-in promises no more than one extraction POST. Parameter
    // negotiation and shorter-prompt retries remain available for answers.
    internal static Task SelectTermsAsync(Options cfg,Prompt prompt,Action<string> delta,CancellationToken ct) =>
        RunAsync(Client,cfg,prompt,null,delta,ct,256,singleAttempt:true);

    public static Task AnswerAsync(Options o, Prompt prompt, Action<string> delta, CancellationToken ct, int? maxTokens=null) =>
        RunAsync(Client, o, prompt, delta, ct, maxTokens);

    internal static Task<bool> AnswerWithFallbackAsync(Options o, Prompt prompt, Prompt shorter, Action<string> delta, CancellationToken ct) =>
        RunAsync(Client, o, prompt, shorter, delta, ct);

    // Passing a client keeps the protocol tests fully offline. A null prompt is
    // always a fixed probe, never a project question or an excerpt.
    internal static Task RunAsync(HttpClient client, Options o, Prompt? prompt, Action<string> delta,
        CancellationToken ct, int? maxTokens=null, bool summary=false) =>
        RunAsync(client, o, prompt, null, delta, ct, maxTokens, summary);

    internal static async Task<bool> RunAsync(HttpClient client, Options o, Prompt? prompt, Prompt? shorter, Action<string> delta,
        CancellationToken ct, int? maxTokens=null, bool summary=false, bool singleAttempt=false)
    {
        if (!o.Remote) throw new InvalidOperationException("外部接口未开启。");
        if (prompt == null) o = o with { Project=null };
        if (o.Project != null && (!o.AllowProjectApi || o.Project.Strict))
            throw new InvalidOperationException("当前项目资料仅限本机使用，未向外部接口发送请求。");
        if (Validate(o) is string m) throw new InvalidOperationException(m);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lifetime.CancelAfter(TimeSpan.FromSeconds(100));
        var token = lifetime.Token;
        string endpoint = NormalizeEndpoint(o.Endpoint);
        var uri = new Uri(endpoint);
        bool deepSeek = IsDeepSeek(endpoint) && uri.AbsolutePath is "/chat/completions" or "/v1/chat/completions";
        bool reasoningModel = Official(endpoint, "api.openai.com") && uri.AbsolutePath == "/v1/chat/completions"
            && Regex.IsMatch(o.Model, @"^(?:o[134]|gpt-[56])(?:[.\-]|$)", RegexOptions.CultureInvariant);
        int budget = prompt == null ? (reasoningModel ? 1024 : 256) :
            summary ? (reasoningModel ? 4096 : 2048) :
            reasoningModel ? (o.Detailed ? 3072 : 2048) : (o.Detailed ? 900 : 540);
        if (prompt == null || summary) shorter = null;
        prompt ??= new("简要回应连接测试。","请只回复已连接。");
        object Messages(Prompt p) => new[] {
            new { role = reasoningModel ? "developer" : "system", content = p.System },
            new { role = "user", content = p.User }
        };
        bool usedShorter = false;
        var payload = new Dictionary<string,object>
        {
            ["model"] = o.Model,
            ["messages"] = Messages(prompt),
            ["stream"] = o.Stream,
            [reasoningModel ? "max_completion_tokens" : "max_tokens"] = maxTokens ?? budget
        };
        if (!reasoningModel) payload["temperature"] = 0.35;
        if (deepSeek && o.Model is DeepSeekFlash or DeepSeekPro or "deepseek-v4-flash" or "deepseek-v4-flash-vision-exp")
            payload["thinking"] = new { type="disabled" };
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                using var req = new HttpRequestMessage(HttpMethod.Post, uri)
                {
                    Content = new StringContent(JsonSerializer.Serialize(payload),Encoding.UTF8,"application/json")
                };
                if (o.Key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer",o.Key);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(
                    payload.GetValueOrDefault("stream") is true ? "text/event-stream" : "application/json"));
                using var res = await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
                if (res.IsSuccessStatusCode)
                {
                    // Never retry a successful POST, even if the stream is empty or fails later.
                    await ReadReplyAsync(res.Content, new Reply(delta, deepSeek, o.Key), token).ConfigureAwait(false);
                    return usedShorter;
                }
                int status = (int)res.StatusCode;
                var error = status is 400 or 413 or 422 or 404 or 429
                    ? await ReadErrorAsync(res.Content,token).ConfigureAwait(false) : default;
                token.ThrowIfCancellationRequested();
                // Context and parameter corrections share one retry and the original deadline.
                if (!singleAttempt && attempt == 0 && status is 400 or 413 or 422 && error.CanShorten &&
                    shorter != null && !string.IsNullOrWhiteSpace(shorter.User) && !string.IsNullOrWhiteSpace(shorter.System) &&
                    shorter.User.Length + shorter.System.Length < prompt.User.Length + prompt.System.Length)
                {
                    payload["messages"] = Messages(shorter);
                    usedShorter = true;
                    continue;
                }
                if (!singleAttempt && attempt == 0 && status is 400 or 422 && Adjust(payload,error)) continue;
                throw Failure(status,error.Kind,deepSeek);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException("模型服务响应超时，请稍后重试。"); }
        catch (HttpRequestException) { throw new InvalidOperationException("无法连接模型服务，请检查地址和网络。"); }
        catch (IOException) { throw new InvalidOperationException("接口连接中断，请重新生成。"); }
        catch (JsonException) { throw new InvalidOperationException("服务返回的数据格式不受支持。"); }
    }

    private enum Problem { Unknown, Model, Context, Auth, Balance, Permission, Rate, Invalid, Service, Timeout }
    private readonly record struct Error(Problem Kind, string? Unsupported = null, bool CanShorten = false);
    private static JsonElement Field(JsonElement parent, string key) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key,out var v) ? v : default;
    private static string? Text(JsonElement parent, string key) =>
        Field(parent,key) is {ValueKind:JsonValueKind.String} value ? value.GetString() : null;
    private static bool Present(JsonElement element) => element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    // Only a concrete parameter rejection can change the second JSON request.
    // Keep a token bound even if the provider uses a different parameter name.
    private static bool Adjust(Dictionary<string,object> payload, Error error)
    {
        if (error.Kind != Problem.Invalid) return false;
        switch (error.Unsupported)
        {
            case "stream" when payload["stream"] is true: payload["stream"] = false; return true;
            case "temperature": return payload.Remove("temperature");
            case "max_tokens" when payload.Remove("max_tokens", out var limit):
                payload["max_completion_tokens"] = limit; return true;
            case "max_completion_tokens" when payload.Remove("max_completion_tokens", out var cap):
                payload["max_tokens"] = cap; return true;
            default: return false;
        }
    }

    private static async Task<Error> ReadErrorAsync(HttpContent content, CancellationToken ct)
    {
        if (content.Headers.ContentLength is 0 or > ErrorLimit) return default;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var stream = await content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            var buffer = new byte[ErrorLimit];
            int n = await stream.ReadAtLeastAsync(buffer,buffer.Length,false,limit.Token).ConfigureAwait(false);
            if (n == buffer.Length) return default;
            if (content.Headers.ContentType?.MediaType=="text/plain")
            {
                var plain=Encoding.UTF8.GetString(buffer,0,n).Trim();
                if (plain.Length>0 && plain[0] is not ('{' or '[' or '<' or '"'))
                    return Classify(JsonSerializer.SerializeToElement(plain));
            }
            using var doc = JsonDocument.Parse(buffer.AsMemory(0,n));
            return Classify(doc.RootElement);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return default; }
        catch (Exception ex) when (ex is IOException or HttpRequestException or JsonException) { return default; }
    }

    private static Error Classify(JsonElement root)
    {
        var error = Field(root,"error");
        if (!Present(error)) error = Field(root,"detail");
        if (!Present(error)) error = root;
        if (error.ValueKind == JsonValueKind.Array && error.GetArrayLength() == 1) error = error[0];
        string message = (error.ValueKind == JsonValueKind.String ? error.GetString() :
            Text(error,"message") ?? Text(error,"msg"))?.Trim().ToLowerInvariant() ?? "";
        string type = Text(error,"type")?.ToLowerInvariant() ?? "";
        var code = Field(error,"code");
        if (!Present(code)) code = Field(error,"status");
        string tag = code.ValueKind == JsonValueKind.String ? code.GetString()!.ToLowerInvariant()
            : code.ValueKind == JsonValueKind.Number ? code.GetRawText() : "";
        bool Has(params string[] keys) => keys.Any(k => tag == k || type == k ||
            (!char.IsAsciiDigit(k[0]) && message.Contains(k,StringComparison.Ordinal)));
        if (Has("401","authentication_error","invalid_api_key","invalid api key","unauthorized","认证失败")) return new(Problem.Auth);
        if (Has("402","insufficient_balance","insufficient_quota","balance","quota","payment required","余额","额度不足")) return new(Problem.Balance);
        if (Has("403","permission_denied","permission_error","permission denied","access denied","forbidden","无权","权限不足","没有权限")) return new(Problem.Permission);
        if (Has("429","rate_limit_exceeded","rate_limit_error","rate limit","too many requests","限流","过于频繁")) return new(Problem.Rate);
        if (Has("408","timeout","timed out","超时")) return new(Problem.Timeout);
        if (Has("500","502","503","504","server_error","overloaded_error")) return new(Problem.Service);
        if (Has("model_not_found","invalid_model","model_not_exist","model not exist","model not found","unknown_model")) return new(Problem.Model);
        string? param = Text(error,"param") ?? Text(error,"parameter");
        var loc = Field(error,"loc");
        if (param == null && loc.ValueKind == JsonValueKind.Array && loc.GetArrayLength() > 0 &&
            loc[loc.GetArrayLength()-1] is { ValueKind:JsonValueKind.String } last) param = last.GetString();
        static bool LengthCode(string value) => value is "context_length_exceeded" or "prompt_too_long" or "input_too_long";
        // A window size can also appear in an unrelated validation failure.
        // For prose-only limits, require an actual input token count.
        bool window = Has("maximum context length");
        bool countedInput = window && Regex.IsMatch(message,
            @"\b(?:your (?:messages?|prompt|input) resulted in [\d,]+ tokens?|you requested [\d,]+ (?:input|prompt) tokens?|" +
            @"[\d,]+ (?:tokens? )?in (?:the |your )?(?:messages?|prompt|input))\b",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        bool tooLong = LengthCode(tag) || LengthCode(type) || LengthCode(message) ||
            Has("context length exceeded","prompt is too long","input is too long","prompt too long","input too long",
                "输入长度超过","输入文本过长","上下文长度超过","上下文过长") || countedInput;
        if (tooLong || window)
        {
            // Keep the diagnostic for ambiguous errors, including output-cap rejections.
            // Only a structured rejection of the input can authorize another POST.
            bool input = param is null or "" or "messages" or "prompt" or "input" or "context_length";
            bool outputOnly = !Has("messages","input","prompt") &&
                Has("output tokens","completion tokens","in your completion","in the completion","completion length");
            return new(Problem.Context, CanShorten: tooLong && input && !outputOnly && root.ValueKind == JsonValueKind.Object &&
                !Present(Field(root,"choices")));
        }
        // Require the rejection to refer to the field itself. Do not replay a
        // request just because the error also mentions another known option.
        if (param == null)
        {
            const string name = @"(?<field>stream(?:ing)?|temperature|max_tokens|max_completion_tokens)(?![a-z0-9_])";
            const string sep = @"[\s""':\x60=，：‘’“”]*";
            var match = Regex.Match(message,
                @"(?:unsupported(?: parameter| value)?|unknown parameter|unrecognized request argument(?: supplied)?|(?:does not|doesn't) support|不支持(?:参数)?)"+sep+name+
                @"|(?<![a-z0-9_])"+name+sep+@"(?:true\s*)?(?:(?:is|are)\s+)?(?:unsupported|not supported|not allowed|not permitted|does not support|不支持|不允许)",
                RegexOptions.CultureInvariant);
            if (match.Success) param=match.Groups["field"].Value;
        }
        else if (!Has("unsupported_parameter","unsupported_value","extra_forbidden","not supported","does not support",
            "unsupported","unknown parameter","unrecognized request argument","not permitted","not allowed","不支持","不允许")) param=null;
        if (param!=null) return new(Problem.Invalid,param == "streaming" ? "stream" : param);
        return new(Has("invalid_request_error","invalid_parameter","400","422") ? Problem.Invalid : Problem.Unknown);
    }

    // A rejection is not an invitation to send a second, possibly more
    // detailed request. This also covers error events inside HTTP 200 SSE.
    internal sealed class RequestDenied(string message):InvalidOperationException(message) { }

    private static InvalidOperationException Failure(int status, Problem kind, bool deepSeek)
    {
        string model = deepSeek ? $"请核对模型名，可填写 {DeepSeekFlash} 或 {DeepSeekPro}。" : "请核对服务商提供的模型 ID 和访问权限。";
        string hint = (status,kind) switch
        {
            (401,_) or (_,Problem.Auth) => "身份验证失败，请重新填写该服务的 API 密钥。",
            (402,_) or (_,Problem.Balance) => "账户余额或可用额度不足，请检查服务商的计费和额度设置。",
            (403,_) or (_,Problem.Permission) => "接口拒绝访问，请检查账户和模型权限。",
            (429,_) or (_,Problem.Rate) => "请求过于频繁，请稍后重试或降低调用频率。",
            (408,_) or (_,Problem.Timeout) => "模型服务响应超时，请稍后重试。",
            (>=500 and <600,_) or (_,Problem.Service) => "模型服务暂时不可用，请稍后重试。",
            (_,Problem.Model) => "找不到可用的模型。" + model,
            (_,Problem.Context) => "输入超过模型的上下文限制，请精简问题或资料后重试。",
            (404,_) => "找不到接口或模型，请核对 Chat Completions 地址。" + model,
            (400,_) or (422,_) or (_,Problem.Invalid) => "请求参数无效，请确认接口支持 Chat Completions。" + model,
            _ => "请检查模型服务状态和接口配置。"
        };
        string message=(status == 0 ? "模型服务返回错误。" : $"HTTP {status}。") + hint;
        return status is 401 or 402 or 403 or 404 or 429 ||
            kind is Problem.Auth or Problem.Permission or Problem.Balance or Problem.Rate or Problem.Model
            ?new RequestDenied(message):new InvalidOperationException(message);
    }

    // Sniff the body because some compatible providers serve JSON even when
    // streaming was requested, or label an SSE stream application/json.
    private static async Task ReadReplyAsync(HttpContent content, Reply reply, CancellationToken ct)
    {
        using var source = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(source,Encoding.UTF8);
        StringBuilder? json = null, multiLineEvent = null;
        bool errorEvent = false;
        void FlushEvent()
        {
            if (multiLineEvent!=null) reply.Parse(multiLineEvent.ToString(),errorEvent);
            else if (errorEvent) throw Failure(0,Problem.Unknown,false);
            multiLineEvent=null;
        }
        await foreach (string line in Lines(reader,ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            string text = line.Trim();
            if (text.Length == 0) { FlushEvent(); continue; }
            if (text.StartsWith(':')) continue;
            if (text.StartsWith("event:",StringComparison.Ordinal))
            {
                errorEvent = text[6..].Trim().Equals("error",StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (text.StartsWith("data:",StringComparison.Ordinal))
            {
                var data = text[5..].Trim();
                if (data == "[DONE]") break;
                if (data.Length == 0) continue;
                if (multiLineEvent != null)
                {
                    if (multiLineEvent.Length + data.Length + 1 > FrameLimit)
                        throw new InvalidOperationException("模型返回的数据过长。");
                    multiLineEvent.Append('\n').Append(data);
                }
                else
                {
                    // Tolerate both a JSON object per line without SSE blank
                    // separators and a single event spread over data fields.
                    try { reply.Parse(data,errorEvent); }
                    catch (JsonException) when (data.StartsWith('{')) { multiLineEvent=new StringBuilder(data); }
                }
                continue;
            }
            if (json == null && !text.StartsWith('{')) continue;
            json ??= new StringBuilder();
            if (json.Length + text.Length > FrameLimit) throw new InvalidOperationException("模型返回的数据过长。");
            json.Append(text);
        }
        ct.ThrowIfCancellationRequested();
        if (json != null) reply.Parse(json.ToString(),errorEvent);
        else FlushEvent();
        reply.Finish();
    }

    private static async IAsyncEnumerable<string> Lines(StreamReader reader,[EnumeratorCancellation] CancellationToken ct)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        bool afterCr=false;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(),ct).ConfigureAwait(false)) != 0)
        {
            for (int i = 0; i < count; i++)
            {
                bool skip=afterCr && buffer[i]=='\n';
                afterCr=buffer[i]=='\r';
                if (skip) continue;
                if (buffer[i] is '\r' or '\n')
                {
                    yield return line.ToString();
                    line.Clear();
                }
                else
                {
                    if (line.Length >= FrameLimit) throw new InvalidOperationException("模型返回的数据过长。");
                    line.Append(buffer[i]);
                }
            }
        }
        if (line.Length > 0) yield return line.ToString();
    }

    private sealed class Reply(Action<string> delta, bool deepSeek, string key)
    {
        private bool received, reasoning;
        private int total;
        private string? finish;
        private string pending = "", possibleKey = "";
        private string? closing;
        private static readonly (string Open, string End)[] Tags =
            [("<think>","</think>"),("<thinking>","</thinking>"),("<analysis>","</analysis>"),("<reasoning>","</reasoning>")];

        internal void Parse(string json, bool errorEvent)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (errorEvent || Present(Field(root,"error")) || Text(root,"type") == "error")
                throw Failure(0,Classify(root).Kind,deepSeek);
            var choices = Field(root,"choices");
            if (choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength()==0) return;
            var choice = choices[0];
            finish = Text(choice,"finish_reason") ?? finish;
            if (Present(Field(choice,"error")) || finish=="error") throw Failure(0,Classify(choice).Kind,deepSeek);
            var part = Field(choice,"delta");
            if (!Present(part)) part = Field(choice,"message");
            if (Present(Field(part,"error"))) throw Failure(0,Classify(part).Kind,deepSeek);
            reasoning |= Present(Field(part,"reasoning_content")) || Present(Field(part,"reasoning"));
            if (Text(part,"refusal") is {Length:>0}) finish = "content_filter";
            if (finish=="content_filter") return;
            var content = Field(part,"content");
            if (content.ValueKind==JsonValueKind.String) Append(content.GetString());
            else if (content.ValueKind==JsonValueKind.Array)
            {
                foreach (var block in content.EnumerateArray())
                {
                    if (block.ValueKind == JsonValueKind.String) Append(block.GetString());
                    else if (Text(block,"type") is null or "text" or "output_text")
                        Append(Text(block,"text") ?? Text(Field(block,"text"),"value"));
                    else if (Text(block,"type") is "reasoning" or "thinking" or "reasoning_content") reasoning=true;
                }
            }
            else if (!Present(part)) Append(Text(choice,"text"));
        }

        // Some gateways put <think> blocks directly in content. Hold a
        // possible partial tag across frames, never pass its contents to UI.
        private void Append(string? text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ReadOnlySpan<char> rest = (pending.Length==0 ? text : pending + text).AsSpan();
            pending="";
            while (rest.Length > 0)
            {
                if (closing != null)
                {
                    int end = rest.IndexOf(closing,StringComparison.OrdinalIgnoreCase);
                    if (end < 0)
                    {
                        pending = rest[Math.Max(0,rest.Length - closing.Length + 1)..].ToString();
                        return;
                    }
                    rest = rest[(end + closing.Length)..];
                    closing = null;
                    continue;
                }
                int at = rest.IndexOf('<');
                if (at < 0) { Emit(rest.ToString()); return; }
                if (at > 0) { Emit(rest[..at].ToString()); rest=rest[at..]; }
                foreach(var (open,endTag) in Tags)
                {
                    if (rest.StartsWith(open,StringComparison.OrdinalIgnoreCase))
                    {
                        reasoning=true;
                        closing=endTag;
                        rest=rest[open.Length..];
                        break;
                    }
                    if (open.AsSpan().StartsWith(rest,StringComparison.OrdinalIgnoreCase)) { pending=rest.ToString(); return; }
                }
                if (closing==null) { Emit("<"); rest=rest[1..]; }
            }
        }

        private void Emit(string text)
        {
            total += text.Length;
            if (total > 16000) throw new InvalidOperationException("回答过长，已停止。");
            // A faulty gateway can echo the bearer token even in normal text.
            // Hold only a matching suffix so a split token cannot reach the UI.
            if (key.Length>0)
            {
                text = possibleKey + text;
                if (text.Contains(key,StringComparison.Ordinal))
                    throw new RequestDenied("回复含有认证信息，已停止显示。请检查接口地址并更换密钥。");
                int keep=Math.Min(text.Length,key.Length-1);
                while (keep>0 && !key.AsSpan().StartsWith(text.AsSpan(text.Length-keep),StringComparison.Ordinal)) keep--;
                possibleKey = text[^keep..];
                text = text[..^keep];
            }
            if (text.Length>0) Write(text);
        }

        private void Write(string text)
        {
            if (!received && string.IsNullOrWhiteSpace(text)) return;
            received = true;
            delta(text);
        }

        internal void Finish()
        {
            if (closing == null && pending.Length != 0) Emit(pending);
            if (possibleKey.Length != 0) Write(possibleKey);
            if (received) return;
            throw new InvalidOperationException(finish switch
            {
                "length" or "max_tokens" => "模型达到输出长度上限，未返回回答正文。请关闭思考模式或更换模型。",
                "content_filter" => "模型服务过滤了回答，请调整问题后重试。",
                "tool_calls" or "function_call" => "接口只返回了工具调用，请选择支持直接文本回答的模型。",
                "insufficient_system_resource" => "模型服务资源不足，请稍后重试。",
                _ when reasoning => "模型只返回了推理内容，没有回答正文。请关闭思考模式或更换模型。",
                _ => "未收到回答正文，请确认接口支持 Chat Completions，或关闭流式输出后重试。"
            });
        }
    }
}
