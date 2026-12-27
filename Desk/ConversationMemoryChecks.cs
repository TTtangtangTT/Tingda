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

        var longHistory=Enumerable.Range(1,24).Select(n=>new Prior($"第 {n} 步的检验方法是什么？",new string('答',400))).ToArray();
        foreach(bool remote in new[]{false,true})
        {
            var many=ConversationMemory.Select(longHistory,"总结刚才的问答。","",remote)!;
            var request=many.Attach(new Prompt("规则","本次问题：总结刚才的问答。"),cfg with {Remote=remote},out int rounds);
            Verify(rounds==(remote?6:4) && request.User.Length<=(remote?1490:670) &&
                request.User.EndsWith("总结刚才的问答。"),"bounded excerpts leave the current question intact");
            var full=new Prompt("规则",new string('文',remote?9500:3200));
            Verify(many.Attach(full,cfg with {Remote=remote},out int skipped)==full && skipped==0,"history never displaces a long current prompt");
        }
        log("PASS chat context across follow-ups, corrections and retries, scoped recall and original-only project evidence");
    }
}
#endif
