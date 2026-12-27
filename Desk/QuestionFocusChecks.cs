#if VERIFICATION
using System.Text;

namespace EchoDesk;

internal static class QuestionFocusChecks
{
    internal static void Run(Action<string> log)
    {
        int count=0;
        void Verify(bool condition,string reason)
        {
            if(!condition)throw new InvalidOperationException("Long speech: "+reason);
            count++;
        }

        const string simple="我们把订单查询结果放在 Redis 里，缓存5分钟。这样做有什么好处？";
        const string noise="这是之前的例行汇报，周会上已经展示了各个团队的进展。";
        string repeated=string.Concat(Enumerable.Repeat(noise,95));
        string voice=string.Concat(Enumerable.Repeat("前期运行状态一直比较平稳",185));
        string noMarks="我想请你分析一下为什么 ByteTrack 在遮挡时会出现身份切换还想知道怎么用 IDF1 验证改动效果";
        var strictUtf8=new UTF8Encoding(false,true);
        foreach(bool api in new[]{false,true})
        {
            QuestionFocus Focus(string raw,string before="")
            {
                var value=QuestionFocus.Extract(raw,before,api);
                Verify(value.Long && value.Question.Length>0 && value.Question.Length<=(api?700:390) &&
                    value.Question.Length+value.Context.Length<=(api?2200:800),"question and evidence budget");
                _=strictUtf8.GetByteCount(value.Question+value.Context);
                return value;
            }
            Verify(QuestionFocus.Extract(simple,"刚刚接了一个新项目。",api)==new QuestionFocus(simple,"刚刚接了一个新项目。",false),
                "ordinary two-sentence question is unchanged");
            var segments=Focus("那这种方案有什么代价？","只能用现有的两台设备。"+repeated+"要求 P95 ≤ 85.5 ms。"+repeated+"我们打算用 Redis。");
            Verify(segments.Question=="那这种方案有什么代价？" && segments.Context.Contains("两台设备") &&
                segments.Context.Contains("85.5 ms") && segments.Context.Contains("Redis"),"anaphora across a long introduction");

            const string ask="低照度下 YOLOX 误报率升高，怎样分别验证检测器和跟踪器的影响？";
            var middle=Focus("我先介绍一下背景。"+repeated+ask+repeated+"另外，显存不得超过 8 GB。");
            Verify(middle.Question.Contains(ask) && !middle.Question.Contains("例行汇报") &&
                middle.Context.Contains("8 GB"),"middle question wins over the introduction and retains trailing constraints");

            var multiple=Focus("采用 H.264 时如何同时降低带宽和时延？"+repeated+
                "第二个问题是接收端丢包时如何恢复关键帧？"+repeated+"更正一下，编码改为 H.265。");
            Verify(multiple.Question.Contains("降低带宽") && multiple.Question.Contains("如何恢复关键帧") &&
                multiple.Question.IndexOf("降低带宽",StringComparison.Ordinal)<multiple.Question.IndexOf("恢复关键帧",StringComparison.Ordinal) &&
                (multiple.Question+multiple.Context).Contains("H.265"),"separate subquestions and a later correction");
            var ending=Focus(repeated+"线上不能重启机器。"+repeated+"那请给出具体的回滚步骤。");
            Verify(ending.Question.Contains("回滚步骤") && ending.Context.Contains("不能重启"),"imperative question without a question mark");

            foreach(int shift in new[]{0,23,30,37,81,142})
            {
                var speech=Focus(voice+new string('啊',shift)+noMarks+voice+"补充一下预算上限为 3500 元");
                Verify(speech.Question.Contains("ByteTrack") && speech.Question.Contains("身份切换") &&
                    speech.Question.Contains("IDF1") && (speech.Question+speech.Context).Contains("3500 元"),
                    "unpunctuated oral question stays together at arbitrary offsets");
            }

            var quote=Focus(repeated+"有人问过怎么清理旧数据？这个只是背景。"+repeated+
                "我真正的问题是磁盘空间不足时如何切换副本？"+repeated);
            Verify(quote.Question.Contains("切换副本") && !quote.Question.Contains("清理旧数据"),
                "a quoted past question is background when an actual question follows");
            var redirected=Focus(voice+"用户问过如何重放消息这只是背景现在我真正想问的是消费者重启时如何提交 Kafka 偏移量"+voice);
            Verify(redirected.Question.Contains("偏移量") && !redirected.Question.Contains("重放消息"),
                "separate a quoted prior topic and the real ask even without punctuation");
            string metrics=string.Concat(Enumerable.Range(1,160).Select(i=>$"第 {i} 个区域已经完成了本周门店巡检。"));
            var dense=Focus(metrics+"支付网关提供唯一交易流水号。"+"如何避免订单重复扣款？"+metrics);
            Verify(dense.Question.Contains("重复扣款") && dense.Context.Contains("唯一交易流水号"),
                "an immediately preceding fact should beat unrelated numbered records");
            var named=Focus("如何判断是哪种方法造成了漏检？","传送带使用 YOLOX 和 ByteTrack。"+metrics);
            Verify(named.Context.Contains("YOLOX") && named.Context.Contains("ByteTrack"),
                "numbered status updates cannot displace the named methods in a preceding premise");
            var imperative=Focus(voice+"拿你最近参与的项目举个例子"+voice);
            Verify(imperative.Question.Contains("参与的项目举个例子"),"implicit request inside unpunctuated speech");
            var changed=Focus("怎么快速定位交换机丢包"+voice+"更正一下改为局域网"+voice+"更正一下改为公网"+voice+
                "更正一下改为内网"+voice+"更正一下改为移动网络"+voice);
            Verify(changed.Question.Contains("定位交换机丢包") && (changed.Question+changed.Context).Contains("移动网络"),
                "retain the task and the last revision even after multiple long corrections");

            var mixed=Focus(repeated+"The SLA is 99.95%. How would you compare Redis and Memcached under write pressure? "+repeated);
            Verify(mixed.Question.Contains("compare Redis and Memcached") && mixed.Context.Contains("99.95%"),"English question and decimal SLA");
            var unicode=Focus(string.Concat(Enumerable.Repeat("🚥路口",3840))+"怎么控制拥堵？"+new string('答',16000));
            Verify(unicode.Question.Contains("怎么控制拥堵"),"Unicode and near-maximum input length");
            var brief=Focus("怎么解决这个问题？",new string('甲',241));
            Verify(brief.Context.Length>0 && brief.Question=="怎么解决这个问题？","retain long spoken context with a short ask");
        }
        using var source=new CancellationTokenSource();
        source.Cancel();
        bool stopped=false;
        try { QuestionFocus.Extract(repeated+noMarks,repeated,false,source.Token); }
        catch(OperationCanceledException){ stopped=true; }
        Verify(stopped,"stop request cancels analysis");
        log($"PASS {count} long speech checks: buried questions, anaphora, subquestions, constraints, corrections, Unicode and cancellation");
    }
}
#endif
