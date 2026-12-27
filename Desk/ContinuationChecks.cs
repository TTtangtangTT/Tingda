#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class MainWindow
{
    // The same embedded waveform, recognizer, dispatch path and local answer
    // engine as the short demo. Only the silence between the two words changes.
    private async Task VerifyLongAudio(string folder, Action<string> log)
    {
        ResetSession();
        var timer=Stopwatch.StartNew();
        bool hadAnswer=false, blank=false;
        void CheckText(object sender, TextChangedEventArgs e)
        {
            if (Output.Text.Length>0) hadAnswer=true;
            else if (hadAnswer) blank=true;
        }
        Output.TextChanged+=CheckText;
        try
        {
            var run=Listen(true,examplePauseMs:9300);
            async Task WaitFor(Func<bool> predicate)
            {
                while (!predicate())
                {
                    if (timer.Elapsed.TotalSeconds>65) throw new TimeoutException("long audio: "+NoticeText.Text+" "+Status.Text);
                    await Task.Delay(25);
                }
            }
            await WaitFor(()=>history.Count==1 || run.IsCompleted);
            Verify(history.Count==1 && QuestionText.Text=="请问数据库索引为什么？","first half was submitted before the speaker resumed");
            var first=history[0];
            log($"Long pause at {timer.Elapsed.TotalSeconds:F2}s: {first.Question} / {first.State}");
            await WaitFor(()=>previewingContinuation || run.IsCompleted);
            Verify(previewingContinuation && DraftText.Text.Contains("索引为什么能提高") &&
                QuestionText.Text==first.Question && current==first && history.Count==1,"keep the original question while the second half is provisional");
            Picture(Root,862,550,Path.Combine(folder,"resumed.png"));
            var prior=CaptureLine(QuestionFrame);
            var priorPanel=CaptureLine(AnswerPanel);
            log($"Speech resumed at {timer.Elapsed.TotalSeconds:F2}s: {DraftText.Text} / visible answer length {Output.Text.Length}");
            await run;
            Verify(history.Count==1 && speech.Count==1 && Feed.Children.Count==1 && current!=first && current?.Revised==true
                && current.Question=="请问数据库索引为什么能提高查询速度？" && QuestionText.Text==current.Question &&
                speech[0].Text==current.Question && pending.Count==0,"join the late continuation, replacing the obsolete model request");
            await WaitFor(()=>active==null);
            Verify(!blank && hadAnswer && Output.Text.Contains("索引") && current?.State=="已完成" &&
                current.BeforeRevision==null && !MakeExport().Contains(first.Question),"stable regenerated local response");
            Picture(Root,862,550,Path.Combine(folder,"resumed-answer.png"));
            CompareTranscript(prior,CaptureLine(QuestionFrame),Path.Combine(folder,"long-demo.png"));
            CompareTranscript(priorPanel,CaptureLine(AnswerPanel),Path.Combine(folder,"long-panels.png"));
            log($"PASS long audio 9300ms, answered automatically, 1 question / 1 reply, no empty transition: {QuestionText.Text} {Output.Text}");
        }
        finally {Output.TextChanged-=CheckText;}
    }

    private async Task VerifyLocalInterruption(Action<string> log)
    {
        ResetSession();
        var saved=options;
        options=new Options(Scene.Technical,Detailed:true);
        const string start="在高并发系统中，你会如何设计缓存更新策略？";
        const string extra="补充一个条件，不允许读取过期数据。";
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        AcceptText(start);
        var first=active;
        var ct=generation!.Token;
        while (active!=null && Output.Text.Length<6) await Task.Delay(15,limit.Token);
        Verify(active==first && first!=null && Output.Text.Length>=6,"interrupt a live native generation");
        string savedText=Output.Text;
        AcceptText(extra,gapMs:7600);
        Verify(ct.IsCancellationRequested && active!=first && active?.Revised==true && Output.Text==savedText,
            "keep live local draft while the native model restarts");
        while (active!=null) await Task.Delay(25,limit.Token);
        Verify(current?.Question==start+extra && current.State=="已完成" && current.Answer.Length>10 &&
            Output.Text==current.Answer && current.BeforeRevision==null && history.Count==1 && speech.Count==1,
            "native model resumes with the corrected question without blocking the UI");
        log($"PASS interrupted local model at {savedText.Length} characters, new response {Output.Text.Length} characters, history {history.Count}");
        options=saved;
        ResetSession();
    }

    // Feed final ASR text through the actual dispatch path. Strict mode makes
    // every answer a local source lookup, without inference or a network call.
    private async Task VerifyDiscussionLeadIn(Action<string> log)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        async Task Finish() { while(active!=null)await Task.Delay(10,timeout.Token); }
        var saved=options;
        int savedPolicy=AutoPicker.SelectedIndex;
        const string first="我先说一下背景，现场只有 4 GB 显存。";
        const string request="我先介绍一下剩下的条件，现场不能联网。现在想请你比较两种检测器的速度，注意不要只看准确率。";
        try
        {
            ResetSession();
            AutoPicker.SelectedIndex=(int)AutoMode.Questions;
            options=new Options(Scene.Technical,ProjectLibrary.Create([],"检测器处理视频流。",timeout.Token)! with { Strict=true });
            AcceptText(first);
            AcceptText("以前有人问为什么显存不够？这只是背景，先不用回答。",gapMs:2400);
            for(int i=1;i<=12;i++)
                AcceptText($"第 {i} 组的传感器在不同环境下工作，每路每秒有 25 帧，接入时要先对齐时间戳。",gapMs:5500);
            Verify(history.Count==0,"a multi-paragraph introduction alone is not a question");
            AcceptText(request,gapMs:4600);
            await Finish();
            Verify(history.Count==1 && history[0].Question.Contains("比较两种检测器") &&
                history[0].Context.Contains("4 GB") && history[0].Context.Contains("显存不够") && history[0].Context.Contains("第 12 组") &&
                history[0].Context.Length>260,"carry earlier and recent background into the single embedded question");
            AcceptText("补充一个条件，算上预处理时间。",gapMs:7600);
            await Finish();
            Verify(history.Count==1 && history[0].Question.Contains("预处理时间") && history[0].Context.Contains("4 GB"),
                "late conditions retain the original lead-in");
            AcceptText("下一题，请谈谈数据库事务。",gapMs:5500);
            await Finish();
            Verify(history.Count==2 && history[1].Context=="","a separate question does not inherit the previous setup");

            ResetSession();
            AcceptText(first);
            AcceptText("你会如何选取检测器？",gapMs:1400);
            await Finish();
            const string tail="每个作业区都只有一块显卡。";
            AcceptText(tail,gapMs:12,continuesCut:true);
            await Finish();
            Verify(history.Count==1 && history[0].Question.EndsWith(tail) && history[0].Context.Contains("4 GB"),
                "continuous speech after a safety cut keeps conditions after the question");
            AcceptText("数据库事务的隔离级别有哪些？",gapMs:15,continuesCut:true);
            await Finish();
            Verify(history.Count==2 && history[1].Context=="","a safety cut does not merge distinct questions");

            foreach(string boundary in new[]{"flush","capture","scope","silence","topic","manual"})
            {
                ResetSession();
                AcceptText(first);
                if(boundary=="capture")audioVersion++;
                if(boundary=="scope")options=options with {Scope=options.Scope+1};
                if(boundary=="manual"){AutoPicker.SelectedIndex=(int)AutoMode.Manual;AutoPicker.SelectedIndex=(int)AutoMode.Questions;}
                AcceptText(boundary=="topic"?"换个话题，请讨论数据库事务。":request,
                    gapMs:boundary=="flush"?null:boundary=="silence"?31000:1400);
                await Finish();
                Verify(history.Count==1 && history[0].Context=="" && !history[0].Question.Contains("4 GB"),
                    "background isolation at "+boundary);
            }
            var initial=DateTimeOffset.UtcNow;
            var passages=Enumerable.Range(0,40).Select(i=>new Utterance(initial.AddSeconds(i*9),
                $"第 {i} 段背景。"+new string('甲',350)+"𠀋",false,"")).ToList();
            var bounded=Questions.Segment(request,initial.AddSeconds(360),passages,false);
            Verify(bounded.Context.Length+request.Length<=12_000 && bounded.Context.Contains("第 10 段背景") &&
                bounded.Context.EndsWith("𠀋") && bounded.Context.IsNormalized(),
                "bound a continuous setup by text, not elapsed time or a small turn count");
            Verify(Questions.Segment(new string('甲',11_998)+"？",initial.AddSeconds(360),passages,false).Context=="",
                "one spare code unit cannot fit both an excerpt and an ellipsis");
            Verify(QuestionContinuation.TryJoin(new string('甲',1350)+"请设计一个缓存。","补充一个条件，最多 3 MB。",6500)?.Contains("3 MB")==true &&
                !Questions.IsQuestion("我们需要考虑如何实现故障降级。") &&
                Questions.IsQuestion("用户以前问过怎么重放消息这只是背景我现在想问你会如何提交偏移量") &&
                Questions.IsQuestion("我们先说背景线上不能额外申请机器我的问题是你会怎么优化延迟目标是二十毫秒"),
                "long continuation, declarative setup and unpunctuated request");
            log("PASS long technical speech, embedded question, safety cut, late constraint, bounded text and background isolation");
        }
        finally
        {
            ResetSession();
            AutoPicker.SelectedIndex=savedPolicy;
            options=saved;
        }
    }

    // A loopback-only stream controlled by the test. Delay, interrupt and finish
    // requests separately so a fast model cannot hide an incorrect handoff.
    private async Task VerifyLateReplies(string folder, Action<string> log)
    {
        await VerifyDiscussionLeadIn(log);
        ResetSession();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token=timeout.Token;
        async Task Until(Func<bool> ready)
        {
            while(!ready()) await Task.Delay(16,token);
        }
        const string a="你负责的项目是什么？", b="重点说一下数据库索引的设计。";
        options=new Options(Project: ProjectLibrary.Create([], "我负责的是订单模块，主要设计了数据库索引。",token)! with {Strict=true});
        AcceptText(a);
        await Until(()=>active==null);
        string original=Output.Text;
        ShowDraft(b,9300);
        Verify(original.Length>0 && Output.Text==original && current?.Question==a,"original reply before final");
        AcceptText(b,gapMs:9300);
        Verify(Output.Text.Length>0 && history.Count==1 && QuestionText.Text.Contains(a) && QuestionText.Text.Contains(b),"same original two messages, no blank or new history item");
        await Until(()=>active==null);
        Verify(current?.Direct==true && current.Reference.Contains("索引") && current.Answer==Output.Text && speech.Count==1,
            "already completed strict answer reruns project retrieval");
        log($"PASS prior release reproduction: first answer {original.Length} chars, after continuation {Output.Text.Length} chars, history {history.Count}");
        ResetSession();

        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        options=new Options(Scene.Technical, Remote:true, Endpoint:$"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/v1/chat/completions",Model:"fake");
        UpdateOptions();
        int requests=0;
        async Task<TcpClient> Request(string expected, bool fail=false)
        {
            var client=await server.AcceptTcpClientAsync(token);
            var stream=client.GetStream();
            using var reader=new StreamReader(stream,Encoding.ASCII,false,4096,true);
            int size=0;
            while(await reader.ReadLineAsync(token) is {Length:>0} line)
                if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))size=int.Parse(line[15..]);
            var raw=new char[size];
            Verify(size>0 && await reader.ReadBlockAsync(raw,token)==size,"stream request length");
            using var json=JsonDocument.Parse(new string(raw));
            var user=json.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
            Verify(user.EndsWith("本次问题："+expected) && !user.Contains("旧响应标记"),"model payload contains precisely the revised question: "+user);
            requests++;
            string head=fail ? "HTTP/1.1 503 Unavailable\r\nContent-Length: 0\r\n" :
                "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head+"Connection: close\r\n\r\n"), token);
            return client;
        }
        async Task Send(TcpClient target,string part,bool finish=true)
        {
            string chunk=JsonSerializer.Serialize(new {choices=new[]{new {delta=new {content=part}}}});
            await target.GetStream().WriteAsync(Encoding.UTF8.GetBytes("data: "+chunk+"\n\n"+(finish?"data: [DONE]\n\n":"")),token);
        }
        const string first="请问数据库索引为什么？", tail="能提高查询速度。", full="请问数据库索引为什么能提高查询速度？";
        const string oldWords="旧响应标记。这里的说明只对应前半句。";
        AcceptText(first);
        var firstTurn=current;
        var stopToken=generation!.Token;
        using var old=await Request(first);
        await Send(old,oldWords,false);
        await Until(()=>Output.Text==oldWords);
        ShowDraft("能提高查询。",8200);
        Verify(current==firstTurn && !stopToken.IsCancellationRequested && QuestionText.Text==first && Output.Text==oldWords && MiniLive.Text.Contains("数据库索引为什么能提高"),
            "draft does not cancel or replace a live answer");
        AcceptText(tail,gapMs:8200);
        Verify(stopToken.IsCancellationRequested && current!=firstTurn && history.Count==1 && speech.Count==1 &&
            Feed.Children.Count==1 && Output.Text==oldWords && !Copy.IsEnabled && Status.Text.Contains("原答") && QuestionText.Text==full,"cancel obsolete generation only after final");
        using var second=await Request(full);
        await Send(second,"索",false);
        await Until(()=>current?.Answer=="索");
        Verify(Output.Text==oldWords && Working.Visibility==Visibility.Collapsed && CheckReference.Visibility==Visibility.Collapsed,"do not replace old answer with one token");
        Picture(Root,1054,705,Path.Combine(folder,"held-response.png"));
        VerifyPrivateLayout(true);
        Picture(Root,430,510,Path.Combine(folder,"held-private.png"));
        Verify(Output.Text==ReadingLines(oldWords) && Status.Text.Contains("原答"),"private window also retains previous output");
        string longLine="数据库索引"+new string('甲',150)+"最新的补充条件";
        ShowMiniLine(longLine,"补充中 · ");
        Verify(MiniLive.Text.Contains("数据库索引") && MiniLive.Text.EndsWith("最新的补充条件")
            && MiniLive.ToolTip==null,"private transcript retains subject and newest words");
        VerifyPrivateLayout(false);
        try { await Send(old,"迟到的旧数据"); } catch(IOException) { /* Expected when cancellation already closed the client. */ }
        const string fresh="索引能减少读盘次数。";
        await Send(second,fresh[1..]);
        await Until(()=>active==null);
        Verify(Output.Text==fresh && Copy.IsEnabled && MakeExport().Contains(full) && !MakeExport().Contains(oldWords) &&
            !MakeExport().Contains("迟到的旧数据") && history.Count==1,"single clean replacement");
        AcceptText(tail,gapMs:1200);
        AcceptText("嗯。",gapMs:1300);
        Verify(history.Count==1 && speech.Count==1 && active==null,"ignore echo and filler");
        const string detail="补充一个条件，只考虑等值查询。";
        AcceptText(detail,gapMs:11400);
        using var third=await Request(full+detail);
        Verify(Output.Text==fresh && history.Count==1 && speech.Count==1 && pending.Count==0,"second continuation after completed answer");
        await Send(third,"等值查询可以通过索引定位对应键值。");
        await Until(()=>active==null);
        var shown=Output.Text;
        const string tcp="请解释一下 TCP 三次握手。", design="你会如何设计订单系统？", rule="前提是不能使用缓存。";
        AcceptText(tcp,gapMs:9000);
        using var separate=await Request(tcp);
        Verify(history.Count==2 && speech.Count==2 && Output.Text==shown && QuestionText.Text==full+detail && arriving==active,"retain previous pair until unrelated answer can be read");
        var tcpStop=generation!.Token;
        AcceptText(design,gapMs:6000);
        AcceptText(rule,gapMs:12000);
        Verify(pending.Count==1 && pending.Peek().Question==design+rule && !tcpStop.IsCancellationRequested && history.Count==3 && speech.Count==3,
            "queued continuation does not cancel other questions");
        await Send(separate,"连接建立需要确认收发双方的能力。");
        using var fourth=await Request(design+rule);
        Verify(Output.Text.Contains("收发双方") && QuestionText.Text==tcp && history.Count==3,"independent previous answer remains readable");
        await Send(fourth,"使用持久化存储，避免依赖缓存。");
        await Until(()=>active==null);
        Verify(QuestionText.Text==design+rule && Output.Text.Contains("持久化") && history.Count==3 && HistoryLabel.Text.EndsWith("3") && pending.Count==0,"queued replacement answered once");
        var previous=Output.Text;
        const string added="而且需要在高并发下运行。";
        AcceptText(added,gapMs:9000);
        using var failed=await Request(design+rule+added,true);
        await Until(()=>active==null);
        Verify(Output.Text.StartsWith(previous) && Status.Text.Contains("仍为原答") && current?.State=="生成失败" && !Copy.IsEnabled && history.Count==3,
            "failed replacement keeps explicitly marked prior text");
        Verify(requests==6 && !server.Pending(),"no extra network generation");
        log("PASS streaming continuation, late response isolation, retained screen, private view, repeat, multi-part correction, separate question, queue replacement and HTTP failure");
        ResetSession();
        AcceptText(first);
        using var manuallyStopped=await Request(first);
        Interrupt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(()=>active==null);
        AcceptText(tail,gapMs:7600);
        Verify(speech.Count==2 && history.Count==1 && history[0].State=="已停止" && !server.Pending(),
            "explicit stop must not silently restart the canceled question");
        ResetSession();

        options=new Options();
        AcceptText("请简单介绍一下你自己。");
        Ask("请简单介绍一下你自己。","手动提问","");
        AcceptText("补充一个条件，只限最近一年。",gapMs:12000);
        Verify(history.Count==2 && history[^1].Source=="手动提问" && speech.Count==2,"manual intervention breaks spoken chain");
        ResetSession();
        AcceptText("请简单介绍一下你自己。");
        options=options with {Scope=options.Scope+1};
        AcceptText("补充一个条件，只限最近一年。",gapMs:7500);
        Verify(speech.Count==2 && !history[0].Revised,"no revision across scope");
        ResetSession();
        AutoPicker.SelectedIndex=2;
        AcceptText(first);
        AcceptText(tail,gapMs:8800);
        Verify(history.Count==0 && speech.Count==2,"transcript-only never auto-generates");
        AutoPicker.SelectedIndex=0;
        ResetSession();
        AcceptText("请简单介绍一下你自己。");
        AcceptText("补充一个条件，只限最近一年。",gapMs:null);
        Verify(speech.Count==2 && !history[0].Revised,"capture or explicit flush boundary");
        ResetSession();
        log("PASS scope, manual actions, transcript-only mode and capture boundary");
    }
}
#endif
