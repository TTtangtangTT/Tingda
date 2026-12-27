#if VERIFICATION
namespace EchoDesk;

public partial class MainWindow
{
    private static void VerifyConversationMemory(Action<string> log)
    {
        var cfg=new Options(Scene.Technical,Scope:3);
        Turn Done(string q,string a,Options? c=null,bool demo=false)=>new(q,"手动提问","",c??cfg,demo)
        {
            State="已完成",Answer=a,Time=DateTimeOffset.Now.AddHours(-3)
        };
        var start=Done("ByteTrack 为什么要做两次匹配？","第一次先关联高分框，第二次再尝试低分框。");
        var next=Done("那它如何处理遮挡？","短时遮挡后尝试把低置信度目标接回原有轨迹。");
        var pending=new Turn("能举个例子吗？","会议提问","",cfg,false);
        var bad=Done("错误主题","已中断");
        bad.State="已停止";
        var chain=ConversationMemory.Snapshot([
            start,Done("无权发送","跨服务",cfg with {Scope=2}),Done("演示内容","演示回答",demo:true),
            Done("答辩","不同场景",cfg with {Scene=Scene.Defence}),next,bad,pending,
            Done("排队中","后来的问题")],pending);
        var memory=ConversationMemory.Select(chain,pending.Question,"",false)!;
        Verify(chain.Length==2 && memory.Rounds.Length==2 && memory.Subject.Question==start.Question,
            "only earlier completed same-chat turns in the same scope, scene and demo mode");
        var basePrompt=Questions.Build(cfg,pending.Question,"",memory.Lookup);
        var combined=memory.Attach(basePrompt,cfg,out int used);
        Verify(used==2 && combined.User.Contains(start.Answer) && combined.User.Contains(next.Answer) &&
            combined.User.IndexOf(start.Question,StringComparison.Ordinal)<combined.User.IndexOf(next.Question,StringComparison.Ordinal) &&
            combined.User.EndsWith(pending.Question) && combined.Facts=="" && combined.Reference=="",
            "chronological follow-up uses original question, not its answer, as the retrieval subject");
        Verify(ConversationMemory.Select(chain,"换个问题，它的局限是什么？","",false)==null &&
            ConversationMemory.Select(chain,"那 MySQL 索引呢？","",false)==null &&
            ConversationMemory.Select(chain,"介绍一下你自己。","",false)==null &&
            ConversationMemory.Select(chain,"讲讲这个项目的背景和目标。","",false)==null,
            "a new topic, a different named method or an introduction stands alone");

        var earlier=ConversationMemory.Select([new("Transformer 如何编码位置信息？","位置编码"),..chain],
            "回到之前讲的 ByteTrack，它的关联条件是什么？","",false)!;
        Verify(earlier.Subject.Question==start.Question && earlier.Rounds.All(t=>!t.Question.Contains("Transformer")),
            "explicit return to an older topic skips intervening subjects");
        var conditions=ConversationMemory.Select([
            new("更正一下，YOLOv8 的单帧耗时上限改为 40 毫秒，检测任务不变。","按新时限验证。"),
            new("另一个问题，数据库时延上限为 90 毫秒。","索引。"),
            new("用 YOLOv8 检测瓶盖缺陷，单帧耗时上限为 70 毫秒。","原计划70。")],
            "回到之前的 YOLOv8。我想问的是，现场检测什么，最新的上限是多少？","",false);
        Verify(conditions is {Rounds.Length:2} && conditions.Rounds[0].Question.Contains("瓶盖") &&
            conditions.Rounds[1].Question.Contains("40") && conditions.Rounds.All(t=>t.Answer==""),
            "keep the named topic when a conversational lead-in precedes a question about a limit");
        var changed=ConversationMemory.Select([new("我说的是 YOLOX，不是 ByteTrack。","检测器。"),..chain],"它的原理呢？","",false)!;
        Verify(changed.Subject.Question.Contains("YOLOX") && !changed.Subject.Question.Contains("ByteTrack") &&
            changed.Rounds.Length==1,"the corrected subject wins over the superseded topic");
        var update=ConversationMemory.Select([
            new("更正一下，Redis 缓存改成 20 秒。有哪些影响？","原来是五分钟。"),
            new("回到刚才的 Redis，它存的是什么，多久过期？","五分钟过期。"),
            new("换个话题，联合索引怎么加快查询？","按索引顺序匹配。"),
            new("把订单查询结果放在 Redis 里缓存 5 分钟，为什么要设置过期时间？","五分钟够用。")],
            "那现在它多久失效，存什么？","",false)!;
        var revised=update.Attach(new("规则","本次问题：那现在它多久失效，存什么？"),cfg,out int afterChange);
        Verify(afterChange==3 && revised.User.Contains("订单查询结果") && revised.User.Contains("20 秒") &&
            !revised.User.Contains("联合索引") && !revised.User.Contains("五分钟") &&
            revised.User.IndexOf("20 秒",StringComparison.Ordinal)>revised.User.IndexOf("5 分钟",StringComparison.Ordinal),
            "keep unchanged user constraints, drop earlier answers and prefer the latest correction over lexical overlap");

        var document=ProjectLibrary.Create([],"订单查询压测的 P95 响应时间从 430 毫秒降至 92 毫秒。",default)!;
        var direct=cfg with {Project=document with {Strict=true}};
        var reading=new Turn("具体呢？","追问","",direct,false);
        var raw=ConversationMemory.Snapshot([
            Done("订单查询 P95 时延降低了多少？","无依据的数字 77777"),
            Done("可以再详细说说吗？","这也不是原文。"),reading],reading);
        var lookup=ConversationMemory.Select(raw,reading.Question,"",false)!;
        var exact=Questions.Build(direct,reading.Question,"",lookup.Lookup);
        Verify(raw.All(t=>t.Answer.Length==0) && exact.Direct.Contains("92") &&
            !exact.Facts.Contains("77777") && lookup.Attach(exact,direct,out int directUsed)==exact && directUsed==0,
            "strict multi-hop follow-up retrieves original evidence without passing old answers");
        var natural=Questions.Build(cfg with {Project=document},reading.Question,"",lookup.Lookup);
        Verify(natural.Facts.Contains("92") && !natural.Facts.Contains("77777"),"history cannot supply project measurements");
        var reports=ProjectLibrary.Create([
            new ProjectDocument("商城项目.txt",[new("测试","订单查询压测的 P95 响应时间从 430 毫秒降至 92 毫秒。")]),
            new ProjectDocument("报表项目.txt",[new("测试","报表查询压测的 P95 响应时间从 300 毫秒降至 130 毫秒。")])],"",default)!;
        var original=direct with {Project=reports with {Strict=true}};
        Prompt FollowReport(string question)
        {
            var thread=ConversationMemory.Select([new("它的局限呢？",""),new("商城项目.txt 的 P95 有改进吗？","")],question,"",false);
            return Questions.Build(original,question,"",thread?.Lookup);
        }
        var report=FollowReport("那它的 P95 响应时间降低了多少？");
        Verify(report.Direct.Contains("338") && !report.Reference.Contains("报表项目") &&
            FollowReport("它的 P99 响应时间是多少？").NoEvidence,
            "an implicit subject stays in the right document without overriding a new percentile");

        var retry=new Turn(pending.Question,"重新生成","",cfg,false);
        var retryHistory=ConversationMemory.Snapshot([start,pending,next,retry],retry,pending);
        Verify(retryHistory is [{Question:var q}] && q==start.Question &&
            ConversationMemory.Snapshot([retry],retry).Length==0 &&
            ConversationMemory.Snapshot([start,next,retry],retry,Done("","",cfg with {Scope=1})).Length==0,
            "regeneration honors the selected point in history, cleared chats and service boundaries");
        var external=new Turn("它呢？","手动提问","",cfg with {Remote=true},false);
        Verify(ConversationMemory.Snapshot([start,external],external).Length==0,"a new API request cannot inherit a local-only turn");
        var remoteAnswer=Done("之前的技术问题","旧服务答复",cfg with {Remote=true});
        var guarded=Done("先前的验收指标","未核实的数据");
        guarded.MissingFigure=true;
        var recalled=ConversationMemory.Snapshot([remoteAnswer,guarded,Done("接口历史","<think>内部文字</think>结果"),pending],pending);
        Verify(recalled.Length==3 && recalled.All(x=>x.Answer==""),"restored provider replies, unverified numbers and private reasoning stay out of history");

        var longHistory=Enumerable.Range(1,24).Select(n=>new Prior($"第 {n} 步的检验方法是什么？",$"第 {n} 步先做基线测试。"+new string('答',400))).ToArray();
        foreach(bool remote in new[]{false,true})
        {
            var many=ConversationMemory.Select(longHistory,"总结刚才的问答。","",remote)!;
            var request=many.Attach(new Prompt("规则","本次问题：总结刚才的问答。"),cfg with {Remote=remote},out int rounds);
            Verify(rounds>(remote?6:4) && request.User.Contains("较早对话要点") && request.User.Length<=(remote?4700:1800) &&
                request.User.EndsWith("总结刚才的问答。"),"adaptive compression includes more than the legacy turn cap and keeps the current question");
            var full=new Prompt("规则",new string('文',remote?9500:3200));
            Verify(many.Attach(full,cfg with {Remote=remote},out int skipped)==full && skipped==0,"history never displaces a long current prompt");
        }
        var first=Done("订单结果存在 Redis 里，原来缓存 5 分钟。","旧回答说五分钟。");
        var edit=Done("更正一下，改成 20 秒。","已改。");
        var filler=Enumerable.Range(1,124).Select(n=>Done($"第 {n} 个无关话题：索引如何设计？","这是别的表。")).ToList();
        var again=new Turn("回到之前的 Redis，订单缓存多久？","手动提问","",cfg,false);
        var all=ConversationMemory.Snapshot([first,edit,..filler,again],again);
        var old=ConversationMemory.Select(all,again.Question,"",false);
        var recap=old?.Attach(new("规则",again.Question),cfg,out _);
        Verify(recap!=null && recap.User.Contains("较早对话要点") && recap.User.Contains("订单结果") &&
            recap.User.Contains("20 秒") && !recap.User.Contains("五分钟") && !recap.User.Contains("别的表"),
            "recall a remote subject and its adjacent implicit correction across unrelated turns");
        var remoteCfg=cfg with {Remote=true};
        var baseText=new Prompt("约束","本次问题：总结之前的问答。","原文位置","原文证据");
        var concise=Enumerable.Range(1,15).Select(n=>new Prior($"缓存条件{n}是什么？",$"第{n}组。")).ToArray();
        var keep=ConversationMemory.Select(concise,"总结之前的问答。","",false)!.Pack(baseText,cfg);
        Verify(keep.Used==15 && keep.Condensed==0 && keep.Excerpts.Contains("第15组") && keep.Excerpts.Contains("第1组"),
            "small turns fit without compaction, no fixed turn cap");
        var recalledTopic=ConversationMemory.Select(all,"回到最早的 Redis 缓存，存什么、多久过期？只说这两个信息。","",true)!;
        var selected=recalledTopic.Pack(baseText,remoteCfg);
        Verify(selected.Condensed==2 && !selected.Excerpts.Contains("别的表") && selected.Excerpts.Contains("20 秒") &&
            selected.Request.Facts==baseText.Facts && selected.Request.Reference==baseText.Reference,
            "an explicit topic takes precedence over a collective phrase without displacing project evidence");

        var intro=new Prior("决定采用分批放量，上限是 8 台设备。","需要观察异常。");
        var open=new Prior("待办：灰度结束后还要验证跨区容灾。","没有完成。");
        var buried=new Prior(new string('前',680)+"。我负责订单结算服务，必须在月底交付。"+new string('后',690),
            "设计有两套备选方案。");
        var response=new Prior("本次实验怎样做对照？",new string('甲',680)+"。先用 ByteTrack 做对照，第二组改变匹配阈值。"+new string('乙',680));
        Prior[] past=[response,..filler.Select(t=>new Prior(t.Question,t.Answer)),open,buried,intro];
        var overview=ConversationMemory.Select(past,"回顾一下我们聊过的重点。","",false)!;
        var summary=overview.Pack(baseText,cfg);
        Verify(summary is {Condensed:>0} && summary.Excerpts.Contains("8 台设备") && summary.Excerpts.Contains("跨区容灾") &&
            summary.Excerpts.Contains("负责订单结算服务") && !summary.Excerpts.Contains(new string('前',200)) &&
            summary.Request.User.EndsWith(baseText.User),"condense decisions, constraints, pending work and middle-of-turn details");
        var smaller=overview.Shorter(baseText,cfg,summary,default);
        Verify(smaller.Request.User.Length<summary.Request.User.Length && smaller.Excerpts.Contains("8 台设备") &&
            smaller.Request.User.EndsWith(baseText.User) && smaller.Request.Reference==baseText.Reference &&
            smaller.Request.Facts==baseText.Facts,"smaller retry protects the question and its evidence");
        var query=ConversationMemory.Select(past,"回到刚才提到的 ByteTrack，拿它怎么做实验？","",false)!;
        Verify(query.Pack(baseText,cfg).Excerpts.Contains("改变匹配阈值"),"recall a relevant phrase in the middle of an older reply");
        var duties=ConversationMemory.Select(past,"我之前说自己负责什么？","",false)?.Pack(baseText,cfg);
        Verify(duties?.Excerpts.Contains("负责订单结算服务")==true && !duties.Value.Excerpts.Contains("别的表"),
            "a responsibility can be recalled by intent, even when the user omits the project name");
        var tasks=ConversationMemory.Select(past,"之前还有哪些待办没解决？","",false)?.Pack(baseText,cfg);
        Verify(tasks?.Excerpts.Contains("跨区容灾")==true && !tasks.Value.Excerpts.Contains("别的表"),
            "an explicit backlog question should not carry unrelated chats");
        var privateTopic=ConversationMemory.Select([new("Kafka 缓存查询的结果是什么？","消息数据"),intro],
            "那 Redis 缓存查询的结果是什么？","",false);
        Verify(privateTopic==null,"a shared generic description cannot link two different named subjects");
        var repeated=ConversationMemory.Select(Enumerable.Repeat(intro,180).ToArray(),"回顾之前的问答。","",false)!;
        Verify(repeated.Pack(baseText,cfg).Used==1,"exact repetitions consume one slot");
        var limited=overview.Pack(baseText with {NoEvidence=true},cfg);
        Verify(limited.Used==0 && limited.Excerpts.Length==0 &&
            overview.Pack(baseText with {Direct="直引"},cfg).Used==0 && overview.Pack(baseText,direct).Used==0,
            "summarization cannot turn model history into evidence in original-only mode");
        using var stopped=new CancellationTokenSource();
        stopped.Cancel();
        bool canceled=false;
        try { ConversationMemory.Select(past,"总结全部问答。","",false,stopped.Token); }
        catch(OperationCanceledException) { canceled=true; }
        Verify(canceled,"stop, chat switch and clear can cancel selection");
        Prior[] alongside=[new("风控 API 如何授权？","风控权限"),new("Redis API 缓存多久？","缓存 20 秒。"),
            new("Kafka API 的授权是什么？","消息权限")];
        var namedOnly=ConversationMemory.Select(alongside,"回到 Redis API，缓存多久？","",true)!;
        Verify(namedOnly.Rounds.SequenceEqual([alongside[1]]),"a common API suffix must not pull in different named topics");
        Verify(ConversationMemory.Select(alongside,"只总结刚才两轮问答。","",true)?.Rounds.SequenceEqual([alongside[1],alongside[0]])==true &&
            ConversationMemory.Select(alongside,"请只回顾上一轮问答。","",true)?.Rounds.SequenceEqual([alongside[0]])==true,
            "the user's explicit recap range overrides the general summary intent");
        Verify(ConversationMemory.Select([alongside[1]],"那如何设计数据库索引？","",false)==null &&
            ConversationMemory.Select([alongside[1]],"为什么选目标检测？","",true)==null &&
            ConversationMemory.Select([alongside[1]],"那如何改进它？","",false)!=null,
            "a new Chinese topic with a conversational prefix is not a reference");
        var selective=ConversationMemory.Select([
            new("本轮讨论了什么？",new string('近',172)),
            new("更正，决定预算 100 万元，待办事项有"+new string('中',210),"短答"),
            new("乙轮决定 90 万元预算"+new string('乙',165),"短答"),
            new("老轮是否确定"+new string('老',154),"短答")],"总结之前的聊天。","",true)!;
        var minimalSpace=new Prompt("规则",new string('文',7954));
        var initial=selective.Pack(minimalSpace,remoteCfg);
        var reduced=selective.Shorter(minimalSpace,remoteCfg,initial,default);
        Verify(!initial.Excerpts.Contains("老轮") && !reduced.Excerpts.Contains("老轮") &&
            reduced.Request.User.Length<initial.Request.User.Length,"a retry cannot introduce new parts of the conversation");
        var clock=System.Diagnostics.Stopwatch.StartNew();
        Prior[] stress=[..Enumerable.Range(1,9999).Select(i=>new Prior($"第 {i} 个索引性能问题。","使用查询计划。")),alongside[1]];
        var deep=ConversationMemory.Select(stress,"回到之前的 Redis API，缓存多久？","",true)?.Pack(baseText,remoteCfg);
        Verify(deep is {Used:1,Condensed:1} && deep.Value.Excerpts.Contains("20 秒"),"reach an older match even at archive capacity");
        log($"PASS 10000-turn selective recall in {clock.ElapsedMilliseconds} ms");
        log($"PASS long context, short pairs {keep.Used}, overview {summary.Used}, excerpts {summary.Condensed}, reduced retry {smaller.Used}");
        log("PASS chat context across follow-ups, corrections and retries, scoped recall and original-only project evidence");
    }
}
#endif
