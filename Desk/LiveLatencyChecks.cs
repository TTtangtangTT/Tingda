#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace EchoDesk;
public partial class MainWindow
{
    // A previous, separate background statement and a project with similarly
    // named files exercise the same source selector used in an actual call.
    private async Task VerifyLiveProject(string folder,Action<string> log)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct=limit.Token;
        ScenePicker.SelectedIndex=(int)Scene.Technical;
        var docs=Enumerable.Range(1,32).Select(i=>new ProjectDocument($"包装记录{i}.txt",
            [new("包装组",$"第 {i} 批包装盒按颜色分类，仓库每周汇总一次库存。")])).ToList();
        docs.Add(new("瓶盖质检.txt",[new("方案","瓶盖缺陷检测采用 YOLOv8。对象是传送带上的瓶盖，重点识别破损与划痕。"+
            "相机摆放在传送带正上方。照明比较弱时，浅色划痕在原始图像中不明显。"+
            "我负责对照原图复核疑难样本，检查划痕是否漏标，统一多边形的标注边界。训练和验证按生产批次拆分，防止相邻帧泄漏。")]));
        var project=ProjectLibrary.Create(docs.ToArray(),"",ct)!;
        ApplySettings(new Options(Scene.Technical,project),skipAuto:true);
        await WarmAsync(AnswerOptions(false));
        Verify(isWarm && options.Project!=null && !options.UsesApi,"project replay setup");
        session=new ListeningSession(false,null);
        running=true;
        try
        {
            const string setup="我们先谈一下生产线，现场只允许使用现有相机。";
            const string question="在你负责的瓶盖缺陷检测项目里，针对光线弱、划痕不明显的情况，你具体是怎么检查漏标和统一标注边界的？";
            AcceptText(setup);
            Verify(history.Count==0 && speech.Count==1,"separate background");
            foreach(int n in new[]{9,15,22,28,35,41,question.Length-3})
            {
                ShowDraft(question[..n],1800);
                await Task.Delay(1350,ct);
            }
            var watch=Stopwatch.StartNew();
            await Task.Delay(780,ct);
            ShowDraft(question,1800);
            PrepareStable(question,1800,false,false);
            await Task.Delay(Math.Max(0,PhraseTiming.WaitMs(question)-(int)watch.ElapsedMilliseconds),ct);
            var request=live?.Request;
            Verify(request!=null && request.User.Contains("多边形") && request.User.Contains("现有相机") &&
                !request.User.Contains("库存") && history.Count==0 && Output.Text.Length==0,
                "retrieved authorized document and spoken context before commit");
            long committed=watch.ElapsedMilliseconds;
            AcceptText(question,gapMs:1800);
            while(Output.Text.Length==0 && active!=null)await Task.Delay(10,ct);
            await Dispatcher.Yield(DispatcherPriority.Render);
            long visible=watch.ElapsedMilliseconds;
            while(active!=null)await Task.Delay(20,ct);
            var turn=history.Single();
            log($"Project: {docs.Count} files, {request!.System.Length}+{request.User.Length} chars, visible from final {visible-committed} ms / from simulated voice end {visible} ms; {turn.State} {turn.Error}");
            log(turn.Answer);
            Verify(turn.LiveHit && turn.UsedDraft && turn.State=="已完成" && turn.Context.Contains("现有相机") &&
                turn.Reference.Contains("瓶盖质检") && (turn.Answer.Contains("划痕") || turn.Answer.Contains("标注")),
                "answer uses the selected project facts and the spoken lead-in");
            Picture(Root,1054,705,Path.Combine(folder,"project-live.png"));
        }
        finally { CancelLive(); running=false; session=null; }
        log("PASS local live project and lead-in");
    }

    // A deterministic ASR replay. No microphone, external provider or public data.
    // Measure the real model and WPF text changes; speech and VAD timing here
    // are simulated. The separate audio check covers decoder processing.
    private async Task VerifyLiveLatency(string folder,Action<string> log)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var ct=limit.Token;
        ScenePicker.SelectedIndex=(int)Scene.Technical;
        Verify(LocalBrain.Installed && !options.Remote && !stealth && session==null,"local CPU fixture");
        var warm=Stopwatch.StartNew();
        await WarmAsync(AnswerOptions(false));
        Verify(isWarm,"loaded before playback");
        log($"Warmup {warm.ElapsedMilliseconds} ms");
        string before=string.Concat(Enumerable.Range(1,13).Select(i=>
            $"第{i}组同事核对了商场收银台的日常安排，开店收银，闭店后清点库存，报表交给值班经理。"));
        string after=string.Concat(Enumerable.Range(1,14).Select(i=>
            $"第{i}个区域的店长会记录排班信息，更新门店名录与员工手册。这些都是背景，不需要展开。"));
        const string core="支付网关可能重复推送同一笔支付回调，回调里有唯一的交易流水号。"+
            "我最想问的是，如何保证重复通知不会导致订单重复扣款？要求不能增加 Redis 等中间件，只能使用现有的 MySQL。";
        string question=before+core+after;
        async Task Replay(string id,string final,string[] partials)
        {
            ResetSession();
            session=new ListeningSession(false,null);
            running=true;
            try
            {
                var ruler=Stopwatch.StartNew();
                Prompt? previous=null;
                void Trace(string text)
                {
                    if(id!="long")return;
                    var input=live?.Request;
                    string common=input!=null && previous!=null && input.System==previous.System?
                        input.User.Zip(previous.User).TakeWhile(x=>x.First==x.Second).Count().ToString():"-";
                    log($"t={ruler.ElapsedMilliseconds} {text} input={input?.System.Length}+{input?.User.Length} common={common} prefix={prefixWork?.Status}, draft={live?.Prediction?.Status}");
                    previous=input;
                }
                foreach(var part in partials)
                {
                    ShowDraft(part);
                    await Task.Delay(1350,ct);
                    Trace("partial "+part.Length);
                }
                var watch=Stopwatch.StartNew();
                await Task.Delay(680,ct);
                ShowDraft(final);
                SetWaiting(true);
                PrepareStable(final,null,false,false);
                int delay=PhraseTiming.WaitMs(final);
                await Task.Delay(Math.Max(0,delay-(int)watch.ElapsedMilliseconds),ct);
                Verify(history.Count==0 && speech.Count==0 && Output.Text=="" && current==null,
                    "never display, archive or export unconfirmed speech");
                Trace("stable");
                long committed=watch.ElapsedMilliseconds;
                AcceptText(final);
                Verify(history.Count==1 && speech.Count==1,"exactly one confirmed question");
                var turn=history.Single();
                while(Output.Text.Length==0 && active!=null)await Task.Delay(10,ct);
                await Dispatcher.Yield(DispatcherPriority.Render);
                long visible=watch.ElapsedMilliseconds;
                int count=Output.Text.Length;
                while(Output.Text.Length<18 && active!=null)await Task.Delay(10,ct);
                long readable=watch.ElapsedMilliseconds;
                while(active!=null)await Task.Delay(25,ct);
                log($"{id}: {final.Length} chars. VAD replay {committed} ms, first model text {turn.First.TotalMilliseconds:0} ms, visible from final {visible-committed} ms, visible from voice end {visible} ms, displayed {count} chars, 18 chars {readable} ms, total {watch.ElapsedMilliseconds} ms. plan={turn.LiveHit} draft={turn.UsedDraft} {turn.State} {turn.Error}");
                log($"Question: {turn.DisplayQuestion}\nAnswer: {turn.Answer}");
                Verify(turn.Live && turn.LiveHit && turn.UsedDraft && turn.AnalysisSource.Length==0,
                    "stable speech uses the private draft and a single answer");
                Verify(turn.State=="已完成" && turn.Answer.Length>5 && turn.Question==final,"successful answer");
                if(id=="long")
                {
                    Verify(turn.DisplayQuestion.Contains("扣款") && turn.FocusBackground.Contains("MySQL") &&
                        turn.FocusBackground.Contains("流水号") && turn.FocusBackground.Contains("Redis"),
                        "preserve actual question, gateway ID and constraints");
                    Verify(turn.Answer.Contains("流水号") || turn.Answer.Contains("幂等") || turn.Answer.Contains("唯一"),"answer the payment constraint");
                    Picture(Root,1054,705,Path.Combine(folder,"live-long.png"));
                }
            }
            finally {running=false;session=null;}
        }
        await Replay("long",question,[before,before+core[..36],before+core,before+core+after[..120],before+core+after[..350]]);
        await Replay("short","请问数据库索引为什么能提高查询速度？",["请问数据库","请问数据库索引为什么","请问数据库索引为什么能提高查询"]);
        await Replay("late","前面说的接口每秒最多 500 个请求，更正一下，现在只允许 80 个请求，应该怎么限制？",
            ["前面说的接口每秒最多 500 个请求，应该怎么限制？","前面说的接口每秒最多 500 个请求，更正一下"]);
        log("PASS local timing replay");
    }
}
#endif
