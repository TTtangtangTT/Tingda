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
    // Replay the callbacks that normally run on the UI thread. Never run a
    // capture device, contact a search engine, or load a real meeting.
    private static async Task VerifyLiveApi(string folder,Action<string> log)
    {
        var search=new SearchStub();
        var ui=new MainWindow {ShowActivated=false,ShowInTaskbar=false,publicSearch=search,
            archive=new ChatArchive(Path.Combine(folder,"test-live-api"))};
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct=limit.Token;
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        const string path="/v1/chat/completions", model="live-loopback";
        string endpoint="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+path;
        var api=new Options(Scene.Technical,Remote:true,Endpoint:endpoint,Model:model,Scope:7);
        const string question="Redis 热点订单缓存过期后，如何减轻数据库压力？";
        const string condition="订单缓存有效期不能超过 20 秒。";
        const string reply="可以在缓存失效时合并同一订单的并发请求。";
        const string privateMarker="未授权的旧会话标记", oldDetail="蓝票订单", noise="无关索引练习";
        string intro=string.Concat(Enumerable.Repeat("我先交代运行环境，入口由负载均衡器转发流量，客户端按日更新。",6));
        string talk=intro+condition+"我想问的是，"+question+
            string.Concat(Enumerable.Repeat("监控日志和告警规则由值班同事维护，日志归档流程在手册中。",6));

        void StopCapture()
        {
            ui.CancelLive();
            ui.session?.Stop(true);
            ui.session=null;
            ui.running=ui.stopping=false;
            ui.lastSpoken=null;
        }
        void StartCapture()
        {
            ui.audioVersion++;
            ui.session=new ListeningSession(false,null);
            ui.running=true;
        }
        void Fresh(Options? cfg=null,AutoMode mode=AutoMode.Questions)
        {
            StopCapture();
            ui.SwitchChat(new Chat {Settings=cfg??api,Mode=mode,AutoAttempted=true});
            StartCapture();
            Verify(ui.active==null && ui.history.Count==0 && !server.Pending(),"clean capture boundary");
        }
        async Task Until(Func<bool> ready,string step)
        {
            long end=Environment.TickCount64+5000;
            while(!ready())
            {
                Verify(!server.Pending(),"unexpected API request during "+step);
                Verify(Environment.TickCount64<end,"live verification timed out during "+step);
                await Task.Delay(10,ct);
            }
            Verify(!server.Pending(),"unexpected API request after "+step);
        }
        async Task Prepare(string text,int? gap=null)
        {
            ui.ShowDraft(text,gap);
            ui.PrepareStable(text,gap,false,false);
            await Until(()=>ui.LivePrepared,"local preparation");
        }

        // Hold the SSE connection open when testing the arrival of new speech.
        // A second HTTP request cannot hide behind the first response.
        async Task<string> Respond(string content,Func<Task>? duringStream=null)
        {
            while(!server.Pending())
            {
                Verify(ui.active!=null || ui.check!=null,"expected the committed question to reach the API");
                await Task.Delay(8,ct);
            }
            using var client=await server.AcceptTcpClientAsync(ct);
            using var stream=client.GetStream();
            using var input=new StreamReader(stream,Encoding.Latin1,false,4096,true);
            Verify((await input.ReadLineAsync(ct))?.StartsWith($"POST {path} HTTP/")==true,"selected live endpoint");
            int length=0;
            while(await input.ReadLineAsync(ct) is {Length:>0} header)
                if(header.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=int.Parse(header[15..]);
            Verify(length is >0 and <180000,"bounded live API payload");
            var raw=new char[length];
            Verify(await input.ReadBlockAsync(raw,ct)==length,"complete live request");
            using var doc=JsonDocument.Parse(Encoding.Latin1.GetBytes(raw));
            var body=doc.RootElement;
            Verify(body.GetProperty("model").GetString()==model && body.GetProperty("stream").GetBoolean(),
                "selected streaming model for live and manual requests");
            var messages=body.GetProperty("messages");
            foreach(var message in messages.EnumerateArray())
            {
                string item=message.GetProperty("content").GetString()!;
                Verify(!item.Contains(privateMarker) && !item.Contains(noise),"excluded history never leaves this chat");
            }
            var chunk=JsonSerializer.Serialize(new {choices=new[]{new {delta=new {content}}}});
            await stream.WriteAsync(Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n"+
                "Content-Type: text/event-stream\r\n\r\ndata: "+chunk+"\n\n"),ct);
            if(duringStream!=null)await duringStream();
            await stream.WriteAsync("data: [DONE]\n\n"u8.ToArray(),ct);
            return messages.EnumerateArray().Last(m=>m.GetProperty("role").GetString()=="user").GetProperty("content").GetString()!;
        }
        async Task<string> Finish(Func<Task>? duringStream=null)
        {
            string payload=await Respond(reply,duringStream);
            await Until(()=>ui.active==null,"one final answer");
            Verify(ui.current is {State:"已完成",Remote:true} turn && turn.Answer==reply && ui.pending.Count==0,
                "live reply completes once with no extra analysis or queued turns");
            return payload;
        }
        try
        {
            await ui.VerifyQuestionWeb(folder,log,api,Fresh,Prepare,Respond,Until);
            QuestionSearchTermChecks.Run(log);
            QuestionSourceChecks.Run(log);
            SmartTermChecks.Run(log);
            FreshSourceChecks.Run(log);
            await ui.VerifySmartApi(folder,log,api,Fresh,Prepare,Respond,Until,server,ct);
            ui.publicSearch=search;
            if(Environment.GetEnvironmentVariable("ECHODESK_QUESTIONWEB_ONLY")=="1")return;
            Fresh();
            ui.ShowDraft(intro);
            ui.ShowDraft(talk);
            ui.ShowDraft(talk);
            ui.SetWaiting(true);
            // Prove that the interim callback itself does useful work, even
            // before the recognizer supplies a stable phrase or final text.
            await Until(()=>ui.LivePrepared,"interim speech before a stable phrase");
            ui.PrepareStable(talk,null,false,false);
            await Until(()=>ui.LivePrepared,"stable version of the same speech");
            var saved=ui.Snapshot();
            Verify(ui.active==null && ui.history.Count==0 && ui.speech.Count==0 && saved.Turns.Length==0 &&
                saved.Speech.Length==0 && saved.Draft=="" && !ui.MakeExport().Contains("热点订单") && search.Calls.IsEmpty,
                "draft and stable speech remain local and outside saved history");
            ui.AcceptText(talk);
            var first=ui.current!;
            string sent=await Finish(async ()=>
            {
                await Until(()=>ui.Output.Text==reply,"first streamed text before DONE");
                var token=ui.generation!.Token;
                ui.ShowDraft("补充一个条件，不能读取过期结果。",3200);
                Verify(ui.active==first && !token.IsCancellationRequested && ui.Output.Text==reply && ui.history.Count==1,
                    "new partial speech does not cancel or replace a streaming reply");
                ui.CancelLive();
            });
            Verify(first.LiveHit && first.Question==talk && sent.Contains("数据库压力") && sent.Replace(" ","").Contains("20秒"),
                "same stable text reuses the plan and keeps the middle question and early limit");
            ui.AcceptText(talk,gapMs:800);
            ui.AcceptText("嗯。",gapMs:900);
            Verify(ui.history.Count==1 && ui.speech.Count==1 && ui.active==null && !server.Pending(),
                "recognizer echo and filler do not generate again");

            Fresh();
            const string wrong="可将订单缓存保留五分钟。";
            await Prepare(intro+question+wrong);
            string corrected=intro+question+"更正一下，禁止使用本地缓存，只允许查询主库。";
            ui.AcceptText(corrected);
            string changed=await Finish();
            Verify(!ui.current!.LiveHit && changed.Contains("禁止使用本地缓存") && !changed.Contains(wrong) &&
                !ui.MakeExport().Contains(wrong),"a changed last clause invalidates the old plan");

            Fresh();
            void Earlier(string q,string answer,Options cfg)=>ui.history.Add(new Turn(q,"会议提问","",cfg,false)
                {Config=null,State="已完成",Answer=answer});
            Earlier("Redis 存储哪些蓝票订单？","仅存储已核销的蓝票订单。",api);
            for(int i=0;i<120;i++)Earlier($"{noise}第 {i} 项，如何加快查询？","检查联合索引。",api);
            Earlier("Redis 中的"+privateMarker+"是什么？",privateMarker,api with {Scope=api.Scope-1});
            Earlier("Redis 是否缓存"+privateMarker+"？",privateMarker,api with {Remote=false});
            await Prepare(talk);
            ui.AcceptText(talk);
            string contextual=await Finish();
            Verify(contextual.Contains(oldDetail) && contextual.Contains("数据库压力") && ui.current!.UsedRounds>0,
                "one live request contains authorized distant Redis history and the actual question");

            Fresh();
            ui.AcceptText("我先说明一下，现场的可用内存只有 4 GB。");
            const string follow="你会如何设计订单缓存？";
            await Prepare(follow,1400);
            ui.AcceptText(follow,gapMs:1400);
            Verify((await Finish()).Contains("4 GB") && ui.current!.LiveHit,"prepared short question keeps the spoken lead-in");

            Fresh(mode:AutoMode.Manual);
            ui.ShowDraft(talk);
            ui.PrepareStable(talk,null,false,false);
            ui.AcceptText(talk);
            Verify(!ui.LivePrepared && ui.history.Count==0 && ui.speech.Count==1 && ui.active==null && !server.Pending(),
                "transcription-only mode does not answer");
            var manual=ui.Ask(talk,"手动提问","")!;
            string analysis=await Respond($"问题：{question}\n背景：{condition}\n摘要：无");
            string full=await Finish();
            Verify(!manual.LiveHit && analysis.Contains("数据库压力") && manual.AnalysisSource.Length>0 && full.Contains("数据库压力"),
                "a manual question while listening still uses separate model analysis");

            Fresh(api with {ModelAnalysis=false});
            ui.ShowDraft(talk);
            ui.PrepareStable(talk,null,false,false);
            ui.AcceptText(talk);
            Verify((await Finish()).Contains("数据库压力") && !ui.current!.LiveHit,"analysis disabled still answers once");
            var strict=ProjectLibrary.Create([],"Redis 热点订单缓存过期后合并同一订单的并发请求，以减轻数据库压力。",ct)!;
            Fresh(api with {Project=strict with {Strict=true}});
            ui.ShowDraft(talk);
            ui.PrepareStable(talk,null,false,false);
            ui.AcceptText(talk);
            await Until(()=>ui.active==null,"offline evidence only");
            Verify(!ui.LivePrepared && ui.current is {Direct:true,Remote:false,LiveHit:false} &&
                ui.current.Answer.Contains("并发请求"),"strict mode answers from original text without API access");

            Fresh();
            await Prepare(talk);
            StopCapture();
            Verify(!ui.LivePrepared && !server.Pending(),"stop discards the plan without submitting it");
            StartCapture();
            ui.AcceptText(talk);
            await Finish();
            Verify(!ui.current!.LiveHit,"same text after restart cannot use an old capture");
            ui.ShowDraft(question);
            ui.PrepareStable(question,null,false,false);
            StopCapture();
            ui.ResetSession();
            await Task.Delay(100,ct);
            Verify(!ui.LivePrepared && ui.active==null && ui.history.Count==0 && ui.speech.Count==0 && !server.Pending(),
                "a late worker cannot restore a cleared draft");

            StopCapture();
            var old=new SavedTurn("Redis 里存了哪些蓝票订单？","手动提问",DateTimeOffset.Now,false,true,false,
                2,Scene.Technical,"只保存已核销的蓝票订单。","已完成","",false,false,false);
            ui.SwitchChat(Restore(new SavedChat(Guid.NewGuid(),"订单讨论",DateTimeOffset.Now,Scene.Technical,
                AutoMode.Questions,2,null,[],[old],0,"")));
            ui.ApplySettings(api,skipAuto:true);
            foreach(bool grant in new[]{false,true,false})
            {
                ui.ChatOverlay.Visibility=Visibility.Visible;
                ui.AllowRestored.IsChecked=grant;
                ui.ChangeRestoredAccess(ui.AllowRestored,new RoutedEventArgs());
                ui.HideChats();
                Verify(ui.SharesRestored==grant && !server.Pending(),"restored access changes do not send questions");
                StartCapture();
                const string recall="回到之前的 Redis，它缓存的内容是什么？";
                await Prepare(recall);
                ui.AcceptText(recall);
                Verify((await Finish()).Contains(oldDetail)==grant,"restored context follows the active grant after restart");
                StopCapture();
            }

            var project=ProjectLibrary.Create([new ProjectDocument("巡检内部记录.pdf",
                [new("第1页","项目名称：私有巡检。我们使用 YOLOv8 检测表面划痕。我负责数据标注。")])],"",ct)!;
            Fresh(api with {Project=project with {Summary="使用 YOLOv8 检测表面划痕。"},AllowProjectApi=true});
            var web=ui.currentChat.Reading;
            web.Begin(project,search,(_,_)=>Task.FromResult("{\"need\":[1]}"));
            await Until(()=>!web.Busy,"priming synthetic research cache");
            Verify(web.Ready==1 && search.Calls.SequenceEqual(["YOLOv8"]),"one synthetic page ready");
            const string principle="YOLOv8 的工作原理是什么？";
            await Prepare(principle);
            ui.AcceptText(principle);
            string publicOnly=await Finish();
            Verify(publicOnly.Contains("99.3%") && !publicOnly.Contains("数据标注") && !publicOnly.Contains("私有巡检") &&
                !publicOnly.Contains("巡检内部记录") && search.Calls.Count==1,"use cached public evidence without personal context or a fresh search");
            log("PASS live API: local preparation, single streaming answer, correction, permissions, manual analysis, strict mode, restart and cached evidence");
        }
        finally { StopCapture();ui.Close(); }
    }
}
#endif
