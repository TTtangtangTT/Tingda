#if VERIFICATION
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    // Run in two fresh processes with the same isolated --verify folder.
    // Only the final question uses inference. No project, API or web lookup.
    private async Task VerifyLongConversation(string folder,Action<string> log,bool first)
    {
        string path=Path.Combine(Path.GetFullPath(folder),"long-chat");
        Verify(LocalBrain.Installed && (first?!Directory.Exists(path):Directory.Exists(path)),
            "use a fresh QA folder to save, then reuse the same folder to resume");
        archive=new ChatArchive(path);
        var store=Archive;
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var ct=limit.Token;
        async Task Until(Func<bool> done)
        {
            while(!done())await Task.Delay(30,ct);
        }
        await StartAutoSave();
        Verify(CanAutoSave && !options.UsesApi && !options.Remote && options.Project==null &&
            !currentChat.Reading.Enabled && !stealth && !consented && session==null,"isolated local chat");

        const string decoy="另一个项目的 Redis 只存访客头像，保留 47 分钟。";
        const string draft="回到最早的 Redis 缓存，存什么、多久过期？只说最终的内容和有效期。";
        // Split the value and its revised lifetime across two old questions.
        // Neither answer to those questions supplies both final facts.
        var prior=new List<(string Question,string Answer)>
        {
            ("我们把订单查询结果放在 Redis 里，缓存 5 分钟。这样做有什么好处？",
             "重复查询可以直接读取订单查询结果，减少数据库负担。")
        };
        (string Question,string Answer)[] topics=[
            ("如何定位慢查询？","检查执行计划和扫描行数，找出最耗时的操作。"),
            ("消息重复投递怎么办？","用消息标识和唯一约束保证幂等。"),
            ("怎样定位内存泄漏？","对比两次堆快照，沿引用链查找没有释放的对象。"),
            ("为什么需要链路追踪？","利用请求标识串起多次调用，定位耗时环节。"),
            ("数据库死锁怎么排查？","查看锁等待关系，统一事务加锁顺序。"),
            ("如何设计灰度发布？","先放开小部分流量，观察错误率再逐步放量。"),
            ("如何处理突发流量？","按服务容量限流，异步削峰。"),
            ("怎样降低日志开销？","使用异步写入并对高频日志采样。"),
            ("如何排查线程阻塞？","分析线程栈和锁持有者，缩短临界区。"),
            ("如何保证接口兼容？","新增可选字段并运行旧客户端的契约测试。")
        ];
        foreach(string system in new[]{"排课","考勤","导航","排班","日历","阅卷","直播","课堂","天气","相册","翻译","搜索"})
            foreach(var (question,answer) in topics)prior.Add(($"{system}系统中，{question}",answer));
        prior.Insert(6,("更正一下，Redis 缓存的过期时间改成 20 秒，其他条件不变。有什么影响？",
            "有效期缩短后数据更新更及时，数据库的读取压力可能上升。"));

        if(first)
        {
            Verify(history.Count==0 && Input.Text=="","blank QA workspace");
            ScenePicker.SelectedIndex=(int)Scene.Technical;
            var other=currentChat;
            history.Add(new Turn(decoy,"手动提问","",options,false)
                {Answer="这个项目只缓存访客头像。",State="已完成",Config=null});
            TouchChat();
            NewChatClick(this,new RoutedEventArgs());
            await writes.WaitAsync(ct);
            Verify(other.Saved && other!=currentChat && history.Count==0,"separate conflicting Redis chat");

            currentChat.Name="后端系统设计复习";
            currentChat.Named=true;
            var start=DateTimeOffset.Now.AddMinutes(-prior.Count);
            foreach(var (question,answer) in prior)
                history.Add(new Turn(question,"手动提问","",options,false)
                    {Time=start.AddMinutes(history.Count),Answer=answer,State="已完成",Config=null});
            ShowTurn(history[^1]);
            Input.Text=draft;
        }
        else
        {
            Verify(Input.Text==draft && options.Scene==Scene.Technical &&
                history.Select(t=>(t.Question,t.Answer)).SequenceEqual(prior) &&
                history.All(t=>t.State=="已完成" && !t.Remote && t.Config==null),"restore exact history and unsent draft");
            Notify();
            AskClick(this,new RoutedEventArgs());
            await Until(()=>active==null && pending.Count==0);
            Verify(history.Count==prior.Count+1 && Input.Text=="","submit the restored draft exactly once");
            var reply=history[^1];
            log($"Q{history.Count} ({reply.UsedRounds} prior turns, {reply.CompressedRounds} compressed): {reply.Question}\n{reply.Answer}\n{Status.Text}");
            log($"Model summary: {reply.ModelSummary}\nSynthetic review: {reply.ModelTrace}\nUsed: {reply.UsedContext}");
            Verify(reply.State=="已完成" && !reply.Remote && !reply.Direct && reply.Question==draft &&
                reply.Answer.Length>0,"local generation: "+reply.State+" "+reply.Error);
        }

        await Until(()=>writes.IsCompleted && (!currentChat.Dirty || currentChat.SaveError!=""));
        Verify(currentChat.Saved && !currentChat.Dirty && SaveStatus.Text=="已保存","automatic save: "+currentChat.SaveError);
        if(!first)
        {
            var reply=history[^1];
            Picture(Root,1054,705,Path.Combine(folder,"long-answer.png"));
            Verify(QuestionText.Text==draft && Output.Text==reply.Answer && HistoryLabel.Text==history.Count.ToString() &&
                Status.Text.Contains("要点") && ViewContext.Visibility==Visibility.Visible &&
                Status.Text.Contains("模型总结") && reply.ModelSummary.Contains("订单查询结果") &&
                Regex.IsMatch(reply.ModelSummary,@"20\s*秒") && reply.UsedContext.Contains(reply.ModelSummary) &&
                !reply.UsedContext.Contains("访客头像") && !reply.UsedContext.Contains("投递") && !reply.UsedContext.Contains(draft),"show the recovered answer, total history and compressed context");
            Verify(ViewContext.Content is System.Windows.Controls.TextBlock label && label.Text==Status.Text &&
                label.ActualWidth>80 && ContextDetail(reply).Contains(reply.UsedContext.TrimEnd()) &&
                reply.AnalysisSource.Length>0 && ContextDetail(reply).Contains(reply.AnalysisSource),"visible context link and exact local excerpts");
            stealth=true;
            UpdateAnswer();
            Verify(ViewContext.Visibility!=Visibility.Visible && !Status.Text.Contains("要点"),"hide history inspection in private mode");
            stealth=false;
            UpdateAnswer();
            Verify(reply.UsedRounds>=2 && reply.UsedRounds<=prior.Count && reply.CompressedRounds>0 &&
                reply.CompressedRounds<=reply.UsedRounds,"use both distant facts with compressed history");
            string answer=Regex.Replace(reply.Answer.Normalize(System.Text.NormalizationForm.FormKC),@"[\s*_]","");
            Verify(Regex.IsMatch(reply.Answer,@"订单|訂單|\borders?\b",RegexOptions.IgnoreCase) &&
                Regex.IsMatch(answer,@"(?<!\d)(?:20|二十|廿)(?:秒|s(?![a-z])|seconds?)",RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(answer,@"头像|頭像|訪客|访客|avatar|(?:5|五|47|四十七)(?:分[钟鐘]|min)|300(?:秒|s)",RegexOptions.IgnoreCase),
                "answer must recall the order data and revised TTL without obsolete or cross-chat facts");
        }
        var id=currentChat.Id;
        string finalAnswer=first?"":history[^1].Answer;
        Close();
        await Until(()=>closing);
        var disk=await Task.Run(()=>store.Load(id,ct),ct);
        var otherId=store.List(ct).Single(s=>s.Id!=id).Id;
        Verify(store.Load(otherId,ct).Turns.Single().Question==decoy && store.ReadResume(ct).Last==id &&
            disk.Draft==(first?draft:"") && disk.Turns.Length==prior.Count+(first?0:1) &&
            disk.Turns.Take(prior.Count).Select(t=>(t.Question,t.Answer)).SequenceEqual(prior) &&
            (first || disk.Turns[^1].Question==draft && disk.Turns[^1].Answer==finalAnswer),
            "normal exit preserves both chats and every original question and answer");
        log(first?$"PASS saved {prior.Count} local turns plus a draft and a separate conflicting chat":
            $"PASS resumed {prior.Count} turns and answered using the first question and its correction at turn 7");
    }
}
#endif
