#if VERIFICATION
using System.Text;

namespace EchoDesk;

internal static class LiveFocusChecks
{
    internal static void Run(Action<string> log)
    {
        int count=0;
        void Check(bool result,string reason)
        {
            if(!result)throw new InvalidOperationException("Live context: "+reason);
            count++;
        }
        var utf8=new UTF8Encoding(false,true);
        static int Size(QuestionFocus x)=>x.Question.Length+x.Context.Length;
        string before=string.Concat(Enumerable.Range(1,13).Select(i=>
            $"第{i}组同事核对了商场收银台的日常安排，开店收银，闭店后清点库存，报表交给值班经理。"));
        string after=string.Concat(Enumerable.Range(1,14).Select(i=>
            $"第{i}个区域的店长会记录排班信息，更新门店名录与员工手册。这些都是背景，不需要展开。"));
        string callback=before+"支付网关可能重复推送同一笔支付回调，回调里有唯一的交易流水号。"+
            "我最想问的是，如何保证重复通知不会导致订单重复扣款？要求不能增加 Redis 等中间件，只能使用现有的 MySQL。"+after;
        string cache=string.Concat(Enumerable.Repeat("最早的版本只在小范围内开放，值班人员负责记录后台任务的运行状态和应用日志。",45))+
            "有个前提，订单缓存有效期不能超过 20 秒。我想问的是，Redis 如何减轻热点订单过期后的数据库压力？"+
            string.Concat(Enumerable.Repeat("另外，服务的部署流程已经写在手册里，我们会整理好日志，交给接班的同事。",46));
        string noise=string.Concat(Enumerable.Range(1,22).Select(i=>$"第 {i} 个区域完成了员工手册整理和排班登记。"));
        foreach(bool remote in new[]{false,true})
        {
            QuestionFocus Compact(QuestionFocus source)
            {
                string saved=source.Context;
                var result=LiveFocus.Compact(source,remote);
                Check(result.Question==source.Question && result.Long==source.Long && saved==source.Context &&
                    Size(result)<=Size(source),"keep the question, original context and range");
                _=utf8.GetByteCount(result.Context);
                return result;
            }
            var shortAsk=new QuestionFocus("如何排查线程阻塞？","我们在看订单处理。",false);
            Check(ReferenceEquals(Compact(shortAsk),shortAsk),"short turn is unchanged");
            string replay="先说背景。上下游按序投递。接口没有重试。银行扣款后上游按原流水号重放报文。"+
                "同一请求可能在服务恢复时再次到达。延迟目标是 20 毫秒。你会怎样防止重复处理？";
            foreach(var speech in new[]{replay,noise+replay+noise})
            {
                var bank=Compact(QuestionFocus.Extract(speech,"",remote));
                Check(bank.Question.Contains("防止重复处理") && bank.Context.Contains("上下游按序投递") &&
                    bank.Context.Contains("接口没有重试") && bank.Context.Contains("原流水号重放报文") &&
                    bank.Context.Contains("服务恢复时再次到达") && bank.Context.Contains("20 毫秒") &&
                    !bank.Context.Contains("员工手册"),"keep all business events when they fit after template removal");
            }
            var payment=QuestionFocus.Extract(callback,"",remote);
            var paid=Compact(payment);
            Check(paid.Question.Contains("扣款") && paid.Context.Contains("唯一的交易流水号") &&
                paid.Context.Contains("不能增加 Redis") && paid.Context.Contains("只能使用现有的 MySQL"),
                "first pass keeps payment identity and negative constraints");
            Check(Size(paid)<=260 && !paid.Context.Contains("排班信息") && !paid.Context.Contains("清点库存"),
                "numbered background must not take over the prompt");
            var redis=QuestionFocus.Extract(cache,"",remote);
            var expiry=Compact(redis);
            Check(expiry.Question.Contains("数据库压力") && expiry.Context.Contains("不能超过 20 秒") &&
                Size(expiry)<=260 && new[]{"值班人员","接班"}.All(term=>
                    expiry.Context.IndexOf(term,StringComparison.Ordinal)==expiry.Context.LastIndexOf(term,StringComparison.Ordinal)),
                "long middle question, expiry and at most one copy of each introduction");
            var repeated=Compact(new("怎样保证一致性？",string.Concat(Enumerable.Repeat("所有更新经过同一条消息队列。",22))+
                "变更先写入审计表。之后才发送消息。最长延迟为 12 秒。",true));
            Check(repeated.Context.Contains("同一条消息队列") && repeated.Context.Contains("先写入审计表") &&
                repeated.Context.Contains("之后才发送消息") && repeated.Context.Contains("12 秒") &&
                repeated.Context.Length<90,"deduplicate repeated facts before budgeting for distinct conditions");
            var spoken=Compact(QuestionFocus.Extract("Redis 如何减轻热点订单过期后的数据库压力？",
                "订单缓存有效期不能超过 20 秒。"+noise,remote));
            Check(spoken.Context.Contains("不能超过 20 秒"),"a condition at the start of a spoken setup");
            var correction=Compact(QuestionFocus.Extract("第一问，怎么定位丢帧？第二问，如何评估召回率？",
                "设备只允许使用一张显卡。传送带使用 YOLOX 和 ByteTrack。"+noise+
                "曝光不能超过 8.5 ms。更正一下，改为 6.25 ms。不要替换现有的摄像头。"+after,remote));
            Check(correction.Question.Contains("丢帧") && correction.Question.Contains("召回率") &&
                correction.Context.Contains("ByteTrack") && correction.Context.Contains("一张显卡") &&
                correction.Context.Contains("改为 6.25 ms") && correction.Context.Contains("不要替换现有的摄像头") &&
                correction.Context.IndexOf("改为",StringComparison.Ordinal)>correction.Context.IndexOf("8.5",StringComparison.Ordinal),
                "multiple requests, named components, negation and revised measurement");
            var reviewed=Compact(new("怎么防止重复执行？","调用方重复投递。\n原问题片段：如何避免重复执行？怎么恢复中断的任务？\n"+
                noise+"必须按 request_id 去重，禁止写入生产库。",true));
            Check(reviewed.Context.Contains("恢复中断的任务") && reviewed.Context.Contains("request_id") &&
                reviewed.Context.Contains("禁止写入生产库"),"keep any subquestion missed by a model review");
            var mixed=Compact(new("How do we recover safely?","Use broker-v2 and the event_id field. Do not reset offsets. "+
                noise+"The SLA is 99.95%. Correction: the recovery limit is 3.5 s.",true));
            Check(mixed.Context.Contains("broker-v2") && mixed.Context.Contains("event_id") &&
                mixed.Context.Contains("Do not reset") && mixed.Context.Contains("99.95%") &&
                mixed.Context.Contains("3.5 s"),"mixed-language constraints and decimals");
            var nodes=Compact(new("故障后怎么切换？","第 1 个节点禁止启动。第 5 个节点禁止启动。"+
                "第 2 个节点运行 Redis。第 7 个节点运行 Redis。"+noise,true));
            Check(new[]{"第 1 个节点","第 5 个节点","第 2 个节点","第 7 个节点"}.All(nodes.Context.Contains),
                "list numbers identifying different nodes are material");
            var deployment=Compact(new("怎么设计？","用户在弱网环境上传大文件。不能使用 SDK。"+
                "上传内容是文档。更正一下。上传的是相机照片。"+noise,true));
            Check(deployment.Context.Contains("弱网环境") && deployment.Context.Contains("不能使用 SDK") &&
                deployment.Context.Contains("相机照片"),"scenario and the sentence after a correction");
            var privacy=Compact(new("怎么保护隐私？","客户来自本市住院病房。\n原问题片段：怎么保护隐私？怎么验证？\n"+
                noise+"Don't persist image contents. The SLA is 5 ms.",true));
            Check(privacy.Context.Contains("住院病房") && privacy.Context.Contains("怎么验证") &&
                privacy.Context.Contains("Don't persist"),"reviewed background and contracted negation");
            string asr=string.Concat(Enumerable.Repeat("此前运行状况一直比较平稳",34));
            var noMarks=Compact(QuestionFocus.Extract("如何防止回调重入？",asr+"幂等键使用 order_id 且不能更改协议"+asr,remote));
            Check(noMarks.Context.Contains("order_id") && noMarks.Context.Contains("不能更改协议") &&
                noMarks.Context.Length<260,"repeated unpunctuated lead-ins around a condition");
            var sourceAsk=QuestionFocus.Extract(asr+"我想问的是如何检测丢帧以及如何验证修复效果"+asr+
                "更正一下，延迟改为 25 ms。","",remote);
            var answer=Compact(sourceAsk);
            Check(answer.Question.Contains("如何检测丢帧以及如何验证修复效果") &&
                (answer.Question+answer.Context).Contains("延迟改为 25 ms"),"never rewrite the long question to save space");
            log($"Live {(remote?"API":"local")} input chars: payment {Size(payment)} -> {Size(paid)}, cache {Size(redis)} -> {Size(expiry)}");
        }
        log($"PASS {count} compact speech checks: original, subject, constraints, corrections, compounds and repetition");
    }
}
#endif
