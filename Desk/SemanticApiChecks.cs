#if VERIFICATION
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    // Drive the real answer pipeline, including cancellation and permission
    // filtering. This loopback service has no credentials or project files.
    private static async Task VerifySemanticApi(string folder,Action<string> log)
    {
        var ui=new MainWindow {ShowActivated=false,ShowInTaskbar=false,
            archive=new ChatArchive(Path.Combine(folder,"test-semantic-api"))};
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct=stop.Token;
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        const string path="/v1/chat/completions",model="semantic-loopback";
        string endpoint="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+path;
        var config=new Options(Scene.Technical,Remote:true,Endpoint:endpoint,Model:model,Scope:7);
        const string shortQuestion="如何排查线程阻塞？",follow="回到之前的 Redis，它存什么，多久过期？";
        const string focus="Redis 热点订单缓存失效时，怎样降低数据库压力？";
        const string background="订单缓存有效期上限为 20 秒。";
        const string recap="Redis 中的订单查询结果现保留 20 秒。";
        const string answer="已完成本轮回答。",other="跨范围记录",noise="无关的联合索引练习";
        string longTalk=string.Concat(Enumerable.Repeat("最早的版本只在小范围内开放，值班人员负责记录后台任务的运行状态和应用日志。",45))+
            "有个前提，订单缓存有效期不能超过 20 秒。我想问的是，Redis 如何减轻热点订单过期后的数据库压力？"+
            string.Concat(Enumerable.Repeat("另外，服务的部署流程已经写在手册里，我们会整理好日志，交给接班的同事。",46));
        static string Analysis(string q="无",string context="无",string summary="无")=>
            $"问题：{q}\n背景：{context}\n摘要：{summary}";
        static bool HasDuration(string text)=>text.Replace(" ","").Contains("20秒");

        void Fresh(bool history=false,bool stream=true,bool modelAnalysis=true)
        {
            ui.SwitchChat(new Chat {Settings=config with {Stream=stream,ModelAnalysis=modelAnalysis},Mode=AutoMode.Questions});
            Verify(ui.options.UsesApi && ui.history.Count==0 && !server.Pending(),"fresh loopback chat");
            if(!history)return;
            void Add(string question,string reply,Options? cfg=null)=>
                ui.history.Add(new Turn(question,"手动提问","",cfg??ui.options,false)
                    {Config=null,State="已完成",Answer=reply});
            Add("把订单查询结果存在 Redis 中，缓存 5 分钟。有什么风险？","旧配置是五分钟。");
            Add("更正一下，Redis 缓存的过期时间改成 20 秒。","已更新。");
            for(int i=0;i<120;i++)Add($"{noise}第 {i} 题，如何加快查询？","用组合字段限制扫描范围。");
            Add($"Redis {other}甲",other,ui.options with {Scope=ui.options.Scope-1});
            Add($"Redis {other}乙",other,ui.options with {Remote=false});
        }

        // Read the full wire payload before allowing the caller to switch
        // chats. A stopped request may have already closed its connection.
        async Task<string> Exchange(string response,bool reject=false,Action? interrupt=null,int denied=0)
        {
            while(!server.Pending())
            {
                Verify(ui.active!=null,"answer stopped before the expected API request");
                await Task.Delay(8,ct);
            }
            using var client=await server.AcceptTcpClientAsync(ct);
            using var stream=client.GetStream();
            using var input=new StreamReader(stream,Encoding.Latin1,false,4096,true);
            var first=await input.ReadLineAsync(ct);
            Verify(first?.StartsWith($"POST {path} HTTP/")==true,"analysis and answer must use selected endpoint");
            int size=0;
            while(await input.ReadLineAsync(ct) is {Length:>0} line)
                if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))size=int.Parse(line[15..]);
            Verify(size is >0 and <180000,"bounded semantic request");
            var raw=new char[size];
            Verify(await input.ReadBlockAsync(raw,ct)==size,"complete semantic API request");
            using var doc=JsonDocument.Parse(Encoding.Latin1.GetBytes(raw));
            var request=doc.RootElement;
            Verify(request.GetProperty("model").GetString()==model,"selected API model for every stage");
            var messages=request.GetProperty("messages");
            string user=messages.EnumerateArray().Last(m=>m.GetProperty("role").GetString()=="user").GetProperty("content").GetString()!;
            foreach(var message in messages.EnumerateArray())
            {
                string content=message.GetProperty("content").GetString()!;
                Verify(!content.Contains(other) && !content.Contains(noise),"no local-only, superseded scope or unrelated input");
            }
            bool streaming=request.TryGetProperty("stream",out var flag) && flag.GetBoolean();
            string type=streaming && !reject?"text/event-stream":"application/json";
            string body=reject?"""{"error":{"code":"context_length_exceeded"}}""":streaming?
                "data: "+JsonSerializer.Serialize(new{choices=new[]{new{delta=new{content=response}}}})+"\n\ndata: [DONE]\n\n":
                JsonSerializer.Serialize(new{choices=new[]{new{message=new{role="assistant",content=response}}}});
            string status=denied!=0?$"{denied} Denied":reject?"400 Bad Request":"200 OK";
            var bytes=Encoding.UTF8.GetBytes($"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: {type}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n"+body);
            interrupt?.Invoke();
            try { await stream.WriteAsync(bytes,ct); }
            catch(IOException) when(interrupt!=null) { }
            return user;
        }
        async Task Idle()
        {
            while(ui.active!=null)
            {
                Verify(!server.Pending(),"unexpected extra API request");
                await Task.Delay(8,ct);
            }
            Verify(!server.Pending(),"no pending API requests after completion");
        }
        async Task<string> Finish(Turn turn)
        {
            string text=await Exchange(answer);
            await Idle();
            Verify(turn.Remote && turn.State=="已完成" && turn.Answer==answer && ui.current==turn,
                "only final answer text reaches the active chat");
            return text;
        }
        try
        {
            Fresh();
            async Task Short()
            {
                var normal=ui.Ask(shortQuestion,"手动提问","")!;
                string text=await Finish(normal);
                Verify(text.Contains(shortQuestion) && !text.Contains("Redis"),"one call for a short independent question");
            }
            await Short();
            Fresh(history:true,modelAnalysis:false);
            string basic=await Finish(ui.Ask(longTalk,"手动提问","")!);
            Verify(basic.Contains("数据库压力") && basic.Contains("订单查询结果") && HasDuration(basic),
                "disabled analysis makes only one request, preserving local question and history selection");
            Fresh();
            string spokenContext="订单缓存有效期不能超过 20 秒。"+
                string.Concat(Enumerable.Repeat("这些记录由交接班的同事保管，相关流程已经写入运行手册。",14));
            var spoken=ui.Ask("Redis 如何减轻热点订单过期后的数据库压力？","会议提问",spokenContext,automatic:true)!;
            string speech=await Exchange(Analysis(focus,background));
            Verify(speech.Contains("数据库压力") && HasDuration(speech),"analysis includes an early spoken condition, not only the last 240 characters");
            Verify(HasDuration(await Finish(spoken)),"the early condition reaches the answer to a short spoken question");
            foreach(bool history in new[]{false,true})
            {
                Fresh(history,stream:history);
                var turn=ui.Ask(longTalk,"手动提问","")!;
                string source=await Exchange(Analysis(focus,background,history?recap:"无"));
                Verify(source.Contains("Redis") && source.Contains("数据库压力") && HasDuration(source),
                    "analysis sees the middle question and condition beyond the legacy truncation");
                string final=await Finish(turn);
                Verify(final.Contains("降低数据库压力") && HasDuration(final) && turn.Question==longTalk,
                    "model reformulation reaches the answer, original speech preserved");
                if(history)Verify(source.Contains("订单查询结果") && final.Contains("现保留"),
                    "one analysis handles both the long question and old conversation");
            }
            foreach(bool spokenReset in new[]{false,true})
            {
                Fresh(history:true);
                string intro="下一个问题。"+string.Concat(Enumerable.Repeat("独立系统的技术背景只用于说明这里的运行环境。",18));
                const string standalone="另一套 Redis 如何处理失效时的数据库压力？";
                var unrelated=ui.Ask(spokenReset?standalone:intro+standalone,spokenReset?"会议提问":"手动提问",
                    spokenReset?intro:"")!;
                string analysis=await Exchange(Analysis(standalone));
                string response=await Finish(unrelated);
                Verify(!analysis.Contains("订单查询结果") && !response.Contains("订单查询结果") &&
                    unrelated.UsedRounds==0,"a new topic in the lead-in must reset even when the same tool is named");
            }
            Fresh();
            // The visible focused question is all the next API may see
            // when retrying outside the original authorization scope.
            var privateTurn=new Turn(other+longTalk,"会议提问",other,ui.options with {Remote=false,Scope=4},false)
                {Config=null,State="已完成",Answer="旧回答",LongInput=true,FocusQuestion=focus,Analyzed=true};
            ui.history.Add(privateTurn);
            ui.ShowTurn(privateTurn);
            ui.RetryClick(ui,new RoutedEventArgs());
            Verify((await Finish(ui.history[^1])).Contains(focus) && ui.history[^1].Question==focus &&
                ui.history[^1].Context=="","retry only the visible question across services");
            foreach(string mode in new[]{"valid","plain","malformed","number","person","technology","rejected"})
            {
                Fresh(history:true);
                var turn=ui.Ask(follow,"手动提问","")!;
                string value=mode switch
                {
                    "plain"=>recap,
                    "technology"=>Analysis(summary:"MySQL 中的订单查询结果保留 20 秒。"),
                    "malformed"=>"无法归纳，请稍后重试。",
                    "number"=>Analysis(summary:"Redis 中的订单查询结果现保留 9031 秒。"),
                    "person"=>Analysis(summary:"Redis 中的订单查询结果保留 20 秒，由周先生负责。"),
                    _=>Analysis(summary:recap)
                };
                string previous=await Exchange(value,reject:mode=="rejected");
                Verify(previous.Contains("订单查询结果") && HasDuration(previous),"summary sees both distant user conditions");
                string final=await Finish(turn);
                Verify(final.Contains(follow) && final.Contains("订单查询结果") && HasDuration(final) &&
                    !final.Contains("9031") && !final.Contains("周先生") && !final.Contains("无法归纳") &&
                    !final.Contains("MySQL") && (mode is "valid" or "plain"?final.Contains("现保留"):turn.ModelSummary==""),"trusted summary or fallback to original conditions: "+mode);
            }
            foreach(int code in new[]{0,401,402,403,429})
            {
                const string mockKey="fixture-authorization-guard";
                ui.SwitchChat(new Chat {Settings=config with {Key=mockKey}});
                var blocked=ui.Ask(longTalk,"手动提问","")!;
                await Exchange(code==0?mockKey:"",denied:code);
                await Idle();
                Verify(blocked.State=="生成失败" && blocked.Answer=="" && blocked.Error.Length>0 &&
                    !blocked.Error.Contains(mockKey) && !ContextDetail(blocked).Contains(mockKey) &&
                    ui.ViewContext.Visibility==Visibility.Visible && ContextDetail(blocked).Contains("本次发言") &&
                    (code==0?blocked.Error.Contains("认证信息"):blocked.Error.Contains(code.ToString())),
                    "stop after rejected analysis, with a safe visible error and no additional send");
            }
            foreach(bool switchChat in new[]{false,true})
            {
                Fresh();
                var before=ui.currentChat;
                var interrupted=ui.Ask(longTalk,"手动提问","")!;
                await Exchange(Analysis(focus,background),interrupt:()=>
                {
                    if(switchChat)ui.NewChatClick(ui,new RoutedEventArgs());
                    else ui.StopAnswer(ui,new RoutedEventArgs());
                });
                await Idle();
                Verify(interrupted.Answer=="" && interrupted.State=="已停止" &&
                    (switchChat?ui.currentChat!=before && ui.history.Count==0:ui.currentChat==before),
                    "late analysis cannot answer after stop or chat switch");
                await Short();
            }
            const string evidence="Redis 热点订单缓存过期后，对同一订单合并并发请求，以减轻数据库压力。";
            var library=ProjectLibrary.Create([],evidence,ct)!;
            ui.SwitchChat(new Chat {Settings=config with {Project=library with {Strict=true}}});
            var direct=ui.Ask(longTalk,"手动提问","")!;
            await Idle();
            Verify(!direct.Remote && direct.Direct && direct.Answer.Contains("合并并发请求") &&
                direct.Reference.Contains("热点订单缓存"),"strict mode uses the middle question to find local evidence with zero API calls");
            log("PASS API semantics over loopback: short, disabled, long speech, distant history, combined analysis, invalid data, overflow, topic reset, cross-service retry, denied requests, stop, switch and strict mode");
        }
        finally { ui.Close(); }
    }
}
#endif
