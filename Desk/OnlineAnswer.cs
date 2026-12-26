using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace EchoDesk;

internal static class OnlineAnswer
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler {
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(12),
        PooledConnectionLifetime = TimeSpan.FromMinutes(3)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public static string? Validate(Options o)
    {
        if (!o.Remote) return null;
        if (!Uri.TryCreate(o.Endpoint, UriKind.Absolute, out var uri)
            || !(uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback))
            || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return "请填写完整 HTTPS 地址。本机服务可用 http://127.0.0.1，地址不能包含密钥、参数或账号。";
        if (o.Model.Length == 0) return "请填写模型名称。";
        if (!uri.IsLoopback && o.Key.Length == 0) return "请填写服务商提供的 API 密钥。";
        if (o.Key.Any(c => c <= 32 || c > 126)) return "密钥中不能有空格、换行或非英文字符。";
        return null;
    }

    public static Task ProbeAsync(Options o, CancellationToken ct) =>
        AnswerAsync(o with {Project=null}, new("简要回应连接测试。","请只回复已连接。"),static _=>{},ct,80);

    public static async Task AnswerAsync(Options o, Prompt prompt, Action<string> delta, CancellationToken ct, int? maxTokens=null)
    {
        if (!o.Remote) throw new InvalidOperationException("外部接口未开启。");
        if (Validate(o) is string m) throw new InvalidOperationException(m);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lifetime.CancelAfter(TimeSpan.FromSeconds(100));
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(o.Endpoint))
        {
            Content = new StringContent(JsonSerializer.Serialize(new {
                model = o.Model, messages = new[] { new { role="system", content=prompt.System }, new { role="user", content=prompt.User } },
                stream = true, temperature = 0.35, max_tokens = maxTokens ?? (o.Detailed ? 900 : 540)
            }),Encoding.UTF8,"application/json")
        };
        if (o.Key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.Key);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        try
        {
            using var res = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, lifetime.Token).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException(res.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "接口拒绝访问，请检查密钥和模型权限。",
                HttpStatusCode.NotFound => "找不到接口或模型，请检查完整的 Chat Completions 地址和模型名。",
                HttpStatusCode.TooManyRequests => "调用过于频繁或额度不足，请稍后重试。",
                _ => $"接口返回 HTTP {(int)res.StatusCode}，请检查服务和模型配置。"
            });
            using var stream = await res.Content.ReadAsStreamAsync(lifetime.Token).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            bool received = false;
            int total = 0;
            void Parse(string json)
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("error", out _)) throw new InvalidOperationException("模型服务返回错误，请检查服务状态及配置。");
                if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0) return;
                var c = choices[0];
                if (!(c.TryGetProperty("delta", out var p) || c.TryGetProperty("message", out p))) return;
                if (p.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String && content.GetString() is {Length: > 0} text)
                {
                    total += text.Length;
                    if (total > 16000) throw new InvalidOperationException("回答过长，已停止。");
                    received = true;
                    delta(text);
                }
            }
            if (res.Content.Headers.ContentType?.MediaType?.Equals("application/json",StringComparison.OrdinalIgnoreCase)==true)
            {
                var buf=new char[256*1024];
                int read=await reader.ReadBlockAsync(buf.AsMemory(),lifetime.Token).ConfigureAwait(false);
                if(read==buf.Length)throw new InvalidOperationException("模型返回的数据过长。");
                Parse(new string(buf,0,read));
            }
            else
            {
                while (await reader.ReadLineAsync(lifetime.Token).ConfigureAwait(false) is { } line)
                {
                    if (!line.StartsWith("data:", StringComparison.Ordinal))
                    {
                        if(!received && line.TrimStart().StartsWith('{'))Parse(line);
                        continue;
                    }
                    var data = line[5..].Trim();
                    if (data == "[DONE]") break;
                    if (data.Length > 0) Parse(data);
                }
            }
            lifetime.Token.ThrowIfCancellationRequested();
            if (!received) throw new InvalidOperationException("没有收到回答，请确认接口支持 Chat Completions 流式返回。");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException("模型服务响应超时，请稍后重试。"); }
        catch (HttpRequestException) { throw new InvalidOperationException("无法连接模型服务，请检查地址和网络。"); }
        catch (IOException) { throw new InvalidOperationException("接口连接中断，请重新生成。"); }
        catch (JsonException) { throw new InvalidOperationException("服务返回的数据格式不受支持。"); }
    }
}
