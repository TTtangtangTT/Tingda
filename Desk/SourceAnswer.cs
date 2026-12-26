using System.Globalization;
using System.Text.RegularExpressions;

namespace EchoDesk;

// Strict mode never trusts model-written project details. Use actual lines or
// complete sentences, plus an optional difference between comparable values.
internal sealed record SourceAnswer(string Text, string Calculation)
{
    private static readonly Regex Split = new(@"(?<=[。！？；!?;])|(?<=\.)\s+|[\r\n]+",RegexOptions.CultureInvariant);
    private static readonly Regex MyRole=new("本人|我(主要|具体|独立|亲自|还|也|直接)?(负责|设计|主导|承担|完成|参与|开发|实现|担任)|职责[:：]|个人贡献|my role|i (was|led|built|implemented|designed|managed)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex AskRole=new(@"你.{0,10}(负责|承担|扮演|角色|担任|独立|贡献|具体.{0,3}工作)|个人职责|个人贡献|your role|your responsibility",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex AskMethod=new(@"方法|方案|技术路线|如何实现|怎么实现|采用什么|选择哪|how did you implement|approach|method",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Method=new(@"采用|使用|运用|选择|选用|引入|借助|基于|利用|设计了|构建了|技术路线|实现了|算法|模型训练|建模|通过|method|approach|using |used |we use|implemented",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex AskTest=new(@"验证|评估|评测|检验|可靠性|evaluate|validat|test the",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Evaluated=new(@"验证|评估|评测|对照|消融|基准|检验|实验|测试|validat|baseline|evaluat|test set|ablation",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Timing=new(@"响应(速度|时间|时长)|时延|延迟|延时|耗时|等待时间|latency|response time|p[59][059]|p99",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Target=new(@"p(?:50|90|95|99(?:\.9)?)(?![\da-z.])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Change = new(
        @"(?:从|由)\s*(?<start>[0-9]{1,12}(?:\.[0-9]{1,6})?)\s*(?<unit>毫秒|微秒|秒|ms|us|μs|s)\s*(?<move>降至|降到|下降到|降低到|缩短至|缩短到|减少到|减少至|减至|增至|升至|增加到|上升到|变为|变成|到|至)\s*(?<end>[0-9]{1,12}(?:\.[0-9]{1,6})?)\s*\k<unit>(?![a-z])",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Pending = new("目标|计划|预计|预期|预估|有望|希望|力争|假设|可能|拟将|尚未|未达到|要求|例如|示例|预测|如果|争取|争取在");
    private static readonly Regex RequestChange = new(@"多少|降了|降低|下降|缩短|改善|减[少了]|差值|变化|降幅|提升|快了|how much|difference",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static string Number(decimal n)=>n.ToString("0.######",CultureInfo.InvariantCulture);

    internal static SourceAnswer? Difference(string question, Evidence[] hits)
    {
        if(!Timing.IsMatch(question)||!RequestChange.IsMatch(question))return null;
        var target=Target.Match(question).Value;
        if(Target.Matches(question).Count>1)return null;
        var choices=new Dictionary<(string,decimal,decimal,string),string>();
        foreach(var hit in hits)
        foreach(var sentence in Split.Split(hit.Text))
        foreach(var s in Regex.Split(sentence,"[，,]").Select(x=>x.Trim()))
        {
            if(!Timing.IsMatch(s) || Pending.IsMatch(sentence) || Target.Matches(s).Count>1)continue;
            string measure=Target.Match(s).Value.ToLowerInvariant();
            if(target.Length>0 && !target.Equals(measure,StringComparison.OrdinalIgnoreCase))continue;
            foreach(Match m in Change.Matches(s))
            {
                if(!decimal.TryParse(m.Groups["start"].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var first)||
                   !decimal.TryParse(m.Groups["end"].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var last))continue;
                var direction=m.Groups["move"].Value;
                if((Regex.IsMatch(direction,"降|缩|减") && last>=first) || (Regex.IsMatch(direction,"增|升") && last<=first))continue;
                var unit=m.Groups["unit"].Value;
                choices.TryAdd((measure,first,last,unit),s);
            }
        }
        if(choices.Count!=1)return null;
        var (tag,from,to,u)=choices.First().Key;
        string label=Regex.Match(choices.First().Value,@"响应时间|响应时长|等待时间|时延|延迟|耗时|延时|latency|response time",RegexOptions.IgnoreCase).Value;
        var subject=((tag.Length>0?tag.ToUpperInvariant()+" ":"")+label).Trim();
        if(subject.Length==0)return null;
        var delta=Math.Abs(to-from);
        string change=to<from?"减少":to>from?"增加":"相差";
        var line=$"{subject}从 {Number(from)} {u}{(to<from?"降至":to>from?"增至":"变为")} {Number(to)} {u}，{change} {Number(delta)} {u}";
        var math=$"{Number(Math.Max(from,to))} − {Number(Math.Min(from,to))} = {Number(delta)} {u}";
        if(from>0 && delta>0)
        {
            var percent=Math.Round(delta/from*100,1,MidpointRounding.AwayFromZero);
            if(percent>0)
            {
                line+=$"，{(to<from?"降幅":"增幅")}约 {Number(percent)}%";
                math+=$"\n{Number(delta)} ÷ {Number(from)} × 100% ≈ {Number(percent)}%";
            }
        }
        return new(line+"。",math);
    }

    internal static SourceAnswer Extract(string question,Evidence[] hits,bool detailed)
    {
        if(Difference(question,hits) is {} exact)return exact;
        bool role=AskRole.IsMatch(question);
        bool overview=ProjectLibrary.GeneralProject(question) || Questions.IsIntroduction(question);
        if(!overview && hits[0].Text.Contains(" | ") && hits[0].Text.Contains('\n'))
            return new(string.Join("\n\n",hits.Take(detailed?3:1).Select(h=>h.Text)),"");
        var phrases=hits.SelectMany((h,i)=>Split.Split(h.Text).Select(s=>(Text:s.Trim(),Rank:i)))
            .Where(p=>p.Text.Length>=3).DistinctBy(p=>p.Text).ToArray();
        if(role && phrases.Any(p=>MyRole.IsMatch(p.Text)))
            return new(string.Join("\n",phrases.Where(p=>MyRole.IsMatch(p.Text)).Take(detailed?4:2).Select(p=>p.Text)),"");
        if(Target.Matches(question).Count==1)
        {
            string tag=Target.Match(question).Value;
            var same=phrases.SelectMany(p=>Regex.Split(p.Text,"[，,]"))
                .Where(v=>Target.Matches(v).Any(m=>m.Value.Equals(tag,StringComparison.OrdinalIgnoreCase))).Distinct().Take(5).ToArray();
            if(same.Length>0)return new(string.Join("\n",same),"");
        }
        // A ranked paragraph can cover goal, contribution and method in
        // adjacent sentences. Keep the requested part even when only the
        // opening sentence repeats a generic word such as “研究”.
        if(!overview && !role && !Timing.IsMatch(question))
        {
            var focus=AskTest.IsMatch(question)?Evaluated:AskMethod.IsMatch(question)?Method:null;
            if(focus!=null && phrases.Any(p=>focus.IsMatch(p.Text)))
                phrases=phrases.Where(p=>focus.IsMatch(p.Text)).ToArray();
        }
        int budget=detailed?480:265;
        var picks=new List<string>();
        var candidates=overview ? phrases.OrderBy(p=>p.Rank).AsEnumerable() :
            phrases.OrderByDescending(p=>Score(question,p.Text)-p.Rank*2);
        foreach(var candidate in candidates)
        {
            if(picks.Count>=(detailed?7:4))break;
            if(picks.Count>0 && candidate.Text.Length>budget)continue;
            if(picks.Count>0 && !overview && Score(question,candidate.Text)==0)continue;
            picks.Add(candidate.Text);
            budget-=candidate.Text.Length;
        }
        if(picks.Count==0)return new(hits[0].Text,"");
        return new(string.Join("\n",picks),"");
    }
    private static int Score(string q,string candidate)
    {
        int value=0;
        var text=Questions.Normalize(candidate);
        string term=Questions.Normalize(q);
        for(int i=0;i+1<term.Length;i++)
            if(!char.IsSurrogate(term[i]) && text.Contains(term.Substring(i,2),StringComparison.Ordinal))value++;
        if(Timing.IsMatch(q)&&Timing.IsMatch(candidate))value+=10;
        if(Regex.IsMatch(q,"局限|不足|限制|缺点") && Regex.IsMatch(candidate,"局限|不足|限制|未覆盖|尚未|缺点"))value+=10;
        if(Regex.IsMatch(q,"目标|背景|解决什么|出发点") && Regex.IsMatch(candidate,"目标|背景|旨在|针对|解决"))value+=6;
        if(Regex.IsMatch(q,"成果|效果|指标|结果|压测") && Regex.IsMatch(candidate,"成果|达到|指标|结果|压测|实测"))value+=6;
        return value;
    }
}
