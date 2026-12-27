using System.Text.RegularExpressions;

namespace EchoDesk;

// Bound the input to a model pass. This is also the local fallback when
// model calls are unavailable or a chat is restricted to original evidence.
internal sealed record QuestionFocus(string Question,string Context,bool Long)
{
    private static Regex Rule(string pattern)=>new(pattern,RegexOptions.NonBacktracking|
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);

    private static readonly Regex Topic=Rule(
        @"先(?:介绍|说|讲)|背景|前提|补充|具体情况|场景|我的问题|真正想问|请问|想请教|第[一二三]个问题|\b(?:context|background|my question)\b");
    private static readonly Regex NewAsk=Rule(
        @"我(?:们)?(?:真正|其实|现在|这次|今天|具体|主要|更|最)?想(?:问|请教|了解)|(?:这次|真正|具体|现在)(?:的)?问题是|(?:这次|现在|今天)(?:重点|更)?想(?:知道|问|了解)|希望[你您]|(?:那|那么)(?:请|你能|你会)|\b(?:my question|what i want|but now)\b");
    private static readonly Regex Request=Rule(
        @"真正(?:想问|的问题)|我(?:们)?(?:其实|主要|想|具体|更想|还想)?问(?:的|一下|下|个)|我的问题|第[一二三四五\d]个问题|还有个问题|请问|请教|想请[你您]|想知道|想了解|你会|你能否|能给个|最想听|希望听到|请(?:你|您|结合|对比|比较|分析|设计|说明|解释|给|讲|谈|说|描述|介绍|列|写|推导|判断|回答|分别)|麻烦[你您]|(?:说一?说|谈一?谈|讲一?讲|举例|举一?个例子|解释一下)|\b(?:my question|please|explain|compare|describe|discuss|tell me|walk me through)\b");
    private static readonly Regex Query=Rule(
        @"为什么|为何|怎么|怎样|如何|什么|哪[些一个种几里项类]|几种|多久|多大|多少|多长时间|谁来|何时|能否|可否|是否|会不会|有没有|能不能|是不是|有何|能[做用]到吗|[吗呢么][？?。！!]?$|\b(?:how|why|what|which|where|who|when|could you|would you|can you|did you)\b");
    private static readonly Regex Revision=Rule(
        @"更正|改口|说错|纠正|我说的是|我的意思是|准确[地的]说|改成|改为|换成|应当是|而是|以.{1,12}为准|\b(?:correction|actually|i meant|instead of|changed to)\b");
    private static readonly Regex Constraint=Rule(
        @"必须|只(?:能|有|用|允许|限)|至少|至多|最多|最低|最少|高于|低于|不(?:超过|许|得|能|可|允许|考虑|依赖|改变|增加|少于)|上限|下限|要求|条件|限制|预算|目标|前提|假设|如果|补充|同时|[≤≥<>]|\b(?:must|cannot|without|budget|limit|at most|at least|only|no more than|required|assume|given)\b");
    // A numbered list can fill the whole context with spurious measurements.
    // Remove its ordinal for scoring only. Keep actual quantities and source text.
    private static readonly Regex Ordinal=Rule(@"第\s*[\d〇零一二两三四五六七八九十百千]+\s*[个次组轮条批段页]");
    private static readonly Regex Detail=Rule(
        @"(?:[0-9]+[.,:/\-])*[0-9]+\s*(?:[万亿秒天时分毫帧倍个元人台条次字年周月%％]|ms|gb|mb|tb|fps|qps|kHz|s\b)|[一二两三四五六七八九十]+(?:毫秒|秒|天|分钟|台|个|万元|帧|倍)|\b(?:SLA|QPS|P\d\d)\b");
    private static readonly Regex ObjectName=Rule(
        @"采用|使用|负责|研究对象|我们(?:用|做|打算)|系统是|场景是|用的是|[a-z][a-z0-9_+#.\-]{2,}");
    private static readonly Regex Aside=Rule(
        @"只是背景|先不(?:用回答|考虑|讨论|问)|不是我的问题|不必回答|仅作参考|\b(?:rhetorical|ignore this question)\b");
    private static readonly Regex Quoted=Rule(
        @"曾经问|之前问过|当时问|有人问|用户问|同学问|我先举个例子|\bpreviously asked\b");

    private sealed record Piece(int Order,string Text,int Ask,int Value,bool Revised);

    internal static QuestionFocus Extract(string question,string context,bool remote,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        if(question.Length<=200 && context.Length<=240 &&
            (question.Length<60 || !Topic.IsMatch(question) &&
                question.Count(c=>c is '。' or '？' or '?' or '\n' or '；')<3))
            return new(question,context,false);

        int budget=remote?2200:800;
        int questionBudget=remote?700:390;
        int width=remote?265:155;
        var pieces=new List<Piece>();
        Add(context,false);
        int first=pieces.Count;
        Add(question,true);
        if(first==pieces.Count)
            return new(question.Trim(),Choose(pieces.OrderByDescending(x=>x.Value),budget).Text,true);

        var current=pieces.Skip(first).ToArray();
        var asks=current.Where(p=>p.Ask>0).ToArray();
        int endAsk=asks.Length==0?first:asks[^1].Order;
        var primary=asks.OrderByDescending(p=>p.Ask).ThenByDescending(p=>p.Order).FirstOrDefault();
        var direct=current.Where(p=>p.Ask>0 || p.Revised && p.Order>endAsk)
            .OrderByDescending(p=>p==primary?int.MaxValue:p.Ask>0?p.Ask:82).ThenByDescending(p=>p.Order);
        // A direct short question should survive an arbitrarily long setup.
        var chosen=question.Length<60?(Text:question,Parts:current):
            Choose(asks.Length==0?current.OrderByDescending(p=>p.Value+(p==current[^1]?35:0)):direct,questionBudget);
        var used=chosen.Parts.Select(p=>p.Order).ToHashSet();
        var askedText=chosen.Parts.Select(p=>p.Text).ToHashSet(StringComparer.Ordinal);
        var names=ObjectName.Matches(chosen.Text).Select(m=>m.Value).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
        int Weight(Piece p)
        {
            int position=p.Order;
            // A premise immediately before the question often has no
            // interrogative, number or explicit name of its own.
            int near=used.Contains(position+1)?96:used.Contains(position-1)?56:0;
            int name=names.Any(n=>p.Text.Contains(n,StringComparison.OrdinalIgnoreCase))?24:0;
            return p.Value+near+name+(position==0?20:0)+(position==pieces.Count-1?18:0);
        }
        var related=pieces.Where(p=>!askedText.Contains(p.Text)).OrderByDescending(Weight).ThenByDescending(p=>p.Order);
        var notes=Choose(related,budget-chosen.Text.Length);
        return new(chosen.Text,notes.Text,true);

        (string Text,Piece[] Parts) Choose(IEnumerable<Piece> candidates,int remaining)
        {
            var lines=new List<Piece>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var candidate in candidates)
            {
                ct.ThrowIfCancellationRequested();
                int cost=candidate.Text.Length+(lines.Count==0?0:1);
                if(cost>remaining || !seen.Add(candidate.Text))continue;
                lines.Add(candidate);
                remaining-=cost;
                if(remaining<=1)break;
            }
            var ordered=lines.OrderBy(x=>x.Order).ToArray();
            var result=new System.Text.StringBuilder();
            for(int i=0;i<ordered.Length;i++)
            {
                if(i>0)result.Append(ordered[i].Order==ordered[i-1].Order+1?' ':'…');
                result.Append(ordered[i].Text);
            }
            return (result.ToString(),ordered);
        }

        void Add(string input,bool live)
        {
            int start=0;
            for(int i=0;i<input.Length;i++)
            {
                if(input[i] is not ('。' or '？' or '?' or '!' or '！' or '\n' or '\r' or '；' or ';') &&
                    !(input[i]=='.' && i+1<input.Length && char.IsWhiteSpace(input[i+1])) && i+1!=input.Length)continue;
                int end=i+1;
                while(start<end)
                {
                    ct.ThrowIfCancellationRequested();
                    int stop=end-start<=width?end:Boundary(input,start,end,width);
                    var span=input[start..stop];
                    // Spoken quotes and the real question may share the
                    // same run of text. Suppress only the quoted part.
                    if(live && Aside.Matches(span).LastOrDefault() is {} aside)
                        stop=start+aside.Index+aside.Length;
                    else if(live && Quoted.IsMatch(span) && NewAsk.Match(span) is {Success:true,Index:>0} next)
                        stop=start+next.Index;
                    string line=input[start..stop].Trim();
                    start=stop;
                    if(line.Length==0)continue;
                    bool revised=Revision.IsMatch(line);
                    int ask=(NewAsk.IsMatch(line)?75:0)+(Request.IsMatch(line)?64:0)+(Query.IsMatch(line)?48:0)+
                        (line.EndsWith('？') || line.EndsWith('?')?42:0);
                    if(ask>0 && (line.Length<2 || Aside.IsMatch(line) || Quoted.IsMatch(line)))ask=0;
                    int value=(revised?160:0)+(Constraint.IsMatch(line)?60:0)+(Detail.IsMatch(line.Contains('第')?Ordinal.Replace(line," "):line)?48:0)+
                        (ObjectName.IsMatch(line)?25:0)+(ask>0?18:0);
                    pieces.Add(new(pieces.Count,line,live?ask:0,value,revised));
                }
            }
        }
    }

    // Speech recognition may emit a single sentence of several thousand
    // characters. Leave space for both sides of an interrogative or revision
    // around a proposed cut. Never split a UTF-16 surrogate pair.
    private static int Boundary(string input,int start,int end,int width)
    {
        var window=input.Substring(start,Math.Min(end-start,width+32));
        int cut=width;
        var strong=NewAsk.Match(window);
        var request=Request.Match(window);
        var query=Query.Match(window);
        int pivot=strong.Success?strong.Index:request.Success?request.Index:query.Success?query.Index:int.MaxValue;
        if(pivot>=width/2)
        {
            if(pivot<int.MaxValue)cut=pivot-width/5;
            else foreach(var rule in new[]{Revision,Constraint,Detail})
            {
                var cue=rule.Match(window,width*2/3);
                if(cue.Success) { cut=cue.Index-width/5; break; }
            }
            int comma=window.LastIndexOfAny(['，',',','：',':','、'],cut-1);
            if(comma>=cut*2/3 && !(char.IsDigit(window[comma-1]) && char.IsDigit(window[comma+1])))
                cut=comma+1;
        }
        if(char.IsAsciiLetterOrDigit(window[cut]) && char.IsAsciiLetterOrDigit(window[cut-1]))
        {
            int from=cut;
            while(from>0 && char.IsAsciiLetterOrDigit(window[from-1]))from--;
            if(from>cut/2)cut=from;
        }
        if(char.IsLowSurrogate(input[start+cut]))cut--;
        return start+cut;
    }
}
