using System.Text.RegularExpressions;

namespace EchoDesk;

/// <summary>
/// Decide whether a new, already-finalized phrase completes the preceding one.
/// The pause is measured to speech onset. A long second clause and a slow model
/// must not shorten the opportunity to correct a question.
/// </summary>
internal static class QuestionContinuation
{
    internal const int MaxGapMs = 30_000;
    private const int MaxJoinedLength = 12_000;
    private static Regex Rule(string pattern) => new(pattern,
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    private static readonly Regex Filler = Rule(
        @"^(?:嗯+|啊+|呃+|唔+|哦+|那个|这个|好的?|是的|对+|行|知道了|明白了|谢谢(?:你|您)?|没问题|好谢谢|没事|可以了|明白|收到|噪音|音乐|掌声|笑声|静音|杂音|ok(?:ay)?|uh+|um+|hmm+|right|yes|thanks?|thankyou|music|noise|silence|laughter)+$");
    private static readonly Regex Boundary = Rule(
        @"^(?:好的?[，, ]*)?(?:下(?:一)?(?:个|道)?(?:问题|题)|第[二三四五六七八九十\d]+(?:个|道)?(?:问题|题)|另(?:一(?:个|道)|外)|还有一个问题|再问(?:一|个|你|您)|我(?:还想|再)问|换(?:一)?个(?:话题|问题)|我们(?:再看|接下来|继续|换)|先到这里|接下来|面试结束|谢谢|请(?:打开|关闭|稍等)|能听(?:到|见)|听得见|能看到|(?:next question|one more question|on another note|moving on|let's move on|can you hear me|thank you)\b)");
    // A direct request for a new topic should not be attached to an abandoned start.
    private static readonly Regex FreshRequest = Rule(
        @"^(?:请(?:问|你|您|介绍|简述|解释|谈谈|举|设计|描述|说明)|我想问(?:下|一下|个)|能(?:否|不能)再|能举个例子|举个例子|再(?:讲|谈|举|说)|为什么$|然后呢$|具体呢$|还有呢$|(?:could you|can you|please|tell me|give me|what else|why$)\b)");
    private static readonly Regex Incomplete = Rule(
        @"(?:关于|对于|刚才提到|刚才说的|部门的|问题是|想问的是|请问|能不能|能否|可不可以|如何|为什么|为何|怎样|怎么|认为|你觉得|比如说|包括|介绍一下|讲一下|说一下|举例说明|是如何|的时候|过程中|相比|前提下|情况下|如果|假设|的|和|把|以及|或者|(?:\bif|\bmy question is|\btell me|\bhow would you|\bi(?:'d| would)? like to know))$");
    private static readonly Regex Setup = Rule(
        @"(?:请问|我想|我想请教|我的问题|刚才|之前提到|关于|对于|针对|假[如设]|如果|假定|考虑到|结合|在.{1,42}(?:时|之后|期间|里|上|中|方面)|你们|您|如何|怎么|怎样|为什|为何|能不能|请|介绍|解释|讲讲|说说|说一下|举例|谈谈|具体|包括|^(?:if|suppose|assuming|given|what|which|could|how|can|i |please|tell|describe)\b)");
    private static readonly Regex Clarification = Rule(
        @"^(?:我(?:是|这里|刚才|具体|主要|其实)?(?:想问的是|说的是|指的是|指|问的是|的意思是|想说的是)|意思是|也就是说|换句话说|换个说法|也就是|补充(?:一点|一下|一条|一个|个|说明|条件|要求|背景)|我(?:再)?补充|再补充|再加(?:个|上|一)|给(?:你)?加(?:个|一)|还有(?:一个|个)(?:要求|前提|条件|限制)|还(?:要求|需要|得|必须)|要求是|前提(?:条件)?是|限制(?:条件)?是|条件是|具体(?:来说|来讲|一点|说说|讲讲|指|是)|指的是|准确(?:地)?说|尤其(?:是)?|特别是|重点(?:是|在|说|讲|谈|介绍|说明|分析|放在|解释|考虑|关注)|(?:主要|只)(?:是|讲|说|考虑|看|针对|谈|关注)|更正|修正一下|纠正|(?:我|刚才|刚刚|前面|不好意思|抱歉|这儿).{0,8}(?:说错|口误|更正)|不是.{1,32}(?:而是|是|应[该当]|改成)|而不是|而且|并且|同时(?:要|还|不能|需要|考虑)|最好(?:能|是|用)|(?:请)?(?:结合|以.{1,18}为例)|(?:请)?(?:不要|不能|不允许|不考虑|不使用|不包括|只用|必须|只需要)|(?:i mean|i meant|what i mean is|specifically|especially|to clarify|to be clear|in particular|for example|one (?:more|additional) (?:constraint|condition|requirement)|assume (?:that )?|rather than|instead of|provided that|without using|sorry,? i meant|correction)\b)");
    private static readonly Regex Qualifier = Rule(
        @"^(?:(?:在|当|对于|针对|假设|如果|限定|只限|就|用|从|不依赖|不允许).{1,48}(?:场景|前提下|情况|条件下|限制下|范围内|里面|时|中|里|下|为例|方面|角度|来说|的话|情况下|为主)(?:呢|的)?|比如.{1,62}|(?:要|用|以内|限定在).{1,38}(?:以内|以下|以上|为准|为例|解决|实现)|(?:in|under|during|with|without|for|assuming|given|using|when|if|on)\b.{1,82})$");
    private static readonly Regex Relative = Rule(
        @"^(?:的|而不是|而且|以及|或者|这个部分|这一块|在|是怎么|是如何|为什么|如何|怎么|(?:that|which|when|where|you|for|in|with|under|without|rather than|instead of|and|of|during|from|on|to|using|at)\b)");
    private static readonly Regex FollowQuestion = Rule(
        @"^(?:那|再|另外|如果|你|您|为什么|如何|怎么|请|能不能|能否|有没有|什么|这个|谁|哪个|可不可以|可以|是否|(?:what|who|how|can|do|did|would|why|could|where|which|when|tell|please|is|are|will|have)\b)");
    private static readonly Regex ChangeOfTopic = Rule(
        @"^(?:这个先|这题先|刚才的先|先不|算了|换[个道一]|跳过|先跳|顺便问|还有个问题|还有一题|我再请教|我再提|先问另|下面.{0,4}问题|forget that|never mind|let's switch|a different question)|(?:换(?:道|个|一个|一道)(?:题|问题|话题)|再问(?:一)?(?:个|道)(?:问题|题)|先跳过|下一个问题)");
    private static readonly Regex Conditional = Rule(
        @"(?:假[如设定]|如果|要是|万一|当.{1,40}(?:时|后|时候)|刚才.{0,5}提到|(?:你们?|您|我)[在再].{0,20}(?:项目|工作|实习|研究|课题|论文|实验|团队)(?:里|中|期间)|^(?:if|suppose|assuming|given|in case|when)\b)");
    private static readonly Regex AdditionalClause = Rule(
        @"^(?:有(?:一个|个)(?:前提|限制|要求|条件)|还有一点|再加上|就?(?:拿|用).{1,34}(?:为例|举.{0,3}例|来说明)|(?:还|也)?包括|以及|或者(?:说|是)|还是说|我的问题其实是|我想问的其实是|这里(?:说的|指的)|(?:就|举个例子)?比如(?:说)?|我希望|再具体|(?:请)?(?:着重|侧重)|我再强调|同时(?:请|说|谈|讲|分析)|(?:and (?:how|why|whether|what|if|when)|or (?:rather|if)|for instance|more precisely)\b)");
    private static readonly Regex Constraint = Rule(
        @"^要求(?:你|每|不能|不允许|必须|需要|不超过|只能)|^.{0,16}(?:不能超过|不超过|不低于|至少要|只能用|只能使用|最多(?:是|只能|用|有|为|允许|能|[0-9])|不得超过|上限是|限制在|预算是|必须在|不能再|不可以用|需要控制在|不能依赖|不准用|at most|no more than|must not|can only|has to|must be)");

    private static readonly Regex Asking = Rule(
        @"(?:为什么|怎么|如何|怎样|哪[些个里一]|什么|多少|几年|多长|多久|有何|是否|[吗呢]$|^(?:what|how|why|would|will|do|is|can|did|which|who|when|please)\b)");
    // "你们怎么处理？" can be a complete question by itself. Reopen it only
    // if the next words plausibly supply a missing object or subordinate clause.
    private static readonly Regex VerbAtEnd = Rule(
        @"(?:(?:怎么|怎样|如何|为何|为什么|是用什么方法|是通过什么方式).{0,9}(?:保证|解决|满足|确保|避免|改进|实施|使用|处理|考虑|分析|完成|开发|选择|搭建|看待|应对|解决掉|设计|解释|区分|提高|预防|验证|实[践现]|评价|采用)|\b(?:guarantee|ensure|prevent|address|explain|solve|improve|achieve|implement|handle|resolve|choose))$");
    private static readonly Regex FillerPrefix = Rule(@"^(?:(?:嗯+|呃+|啊+|唔+|哦+|uh+\b|um+\b)[，,、。.…\s]*)+");

    private static readonly char[] EndMarks = [' ', '。','？','?','!','！','，',',','：',':','、','；',';','…','.'];
    private static string Core(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    internal static bool IsFiller(string text)
    {
        var word = Core(text);
        return word.Length==0 || Filler.IsMatch(word);
    }

    // Trim repeated boundary words, never a shared syllable or half an English word.
    private static int Overlap(string a, string b)
    {
        for (int count=Math.Min(96,Math.Min(a.Length,b.Length)); count>=2; count--)
        {
            if (!a.AsSpan(a.Length-count).Equals(b.AsSpan(0,count),StringComparison.OrdinalIgnoreCase)) continue;
            if (char.IsAsciiLetterOrDigit(b[0]) && count<a.Length && char.IsAsciiLetterOrDigit(a[^(count+1)])) continue;
            if (count<b.Length && char.IsAsciiLetterOrDigit(b[count-1]) && char.IsAsciiLetterOrDigit(b[count])) continue;
            if (Core(b[..count]).Length>=2) return count;
        }
        return 0;
    }

    internal static string? TryJoin(string earlier, string next, int gapMs, bool sameSentence=false)
    {
        if (gapMs is <0 or >MaxGapMs || earlier.Length+next.Length>MaxJoinedLength+96) return null;
        string a=earlier.Trim().TrimEnd(EndMarks), tail=next.Trim().TrimStart(EndMarks);
        tail=FillerPrefix.Replace(tail,"").TrimStart(EndMarks);
        string b=tail.TrimEnd(EndMarks);
        if (a.Length==0 || b.Length==0 || IsFiller(a) || IsFiller(b) || Core(a)==Core(b) ||
            Boundary.IsMatch(b) || ChangeOfTopic.IsMatch(b) || PhraseTiming.StartsNewTopic(b)) return null;
        int overlap=Overlap(a,b);
        bool repeats=overlap>0 && (overlap==a.Length || Relative.IsMatch(b[overlap..].TrimStart(EndMarks)));
        if (overlap==b.Length) return null;
        if (repeats) { tail=tail[overlap..].TrimStart(EndMarks); b=tail.TrimEnd(EndMarks); }
        // A native ASR safety cut can break an uninterrupted explanation in
        // the middle of a constraint, with no "补充…" marker on its tail.
        bool extra=(sameSentence && gapMs<=200 && !FreshRequest.IsMatch(b) && !Asking.IsMatch(b)) ||
            Clarification.IsMatch(b) || AdditionalClause.IsMatch(b) ||
            (Constraint.IsMatch(b) && !FreshRequest.IsMatch(b) && !Asking.IsMatch(b));
        int wait=PhraseTiming.WaitMs(earlier);
        bool conditional=wait>=3000 && Conditional.IsMatch(a);
        bool implicitObject=gapMs<=18000 && VerbAtEnd.IsMatch(a) && !Asking.IsMatch(b) && !FreshRequest.IsMatch(b);
        bool open=implicitObject || conditional || (wait>=3500 &&
            (Setup.IsMatch(a) || Incomplete.IsMatch(a) || earlier.TrimEnd().EndsWith('，') || earlier.TrimEnd().EndsWith(',')));
        if (!extra && !repeats)
        {
            if (FreshRequest.IsMatch(b) && !(conditional && b.StartsWith("请问"))) return null;
            if (!open && !(gapMs<=15000 && Qualifier.IsMatch(b) && !PhraseTiming.Separate(earlier,tail))) return null;
            if (open && !Incomplete.IsMatch(a) && FollowQuestion.IsMatch(b) && gapMs>20000) return null;
        }

        bool english = char.IsAsciiLetterOrDigit(a[^1]) && char.IsAsciiLetterOrDigit(tail[0]);
        string divider=english ? " " : "";
        if (extra && !open && !repeats)
        {
            var left=earlier.TrimEnd();
            divider=left[^1] is '？' or '?' or '。' or '.' or '！' or '!' ? left[^1].ToString() : english ? ",":"，";
            if (english) divider+=" ";
        }
        else if (!repeats && (earlier.TrimEnd().EndsWith('，') || earlier.TrimEnd().EndsWith(',')))
            divider=english ? ", " : "，";
        else if (open && !implicitObject && !repeats && (a.EndsWith("的时候") || a.EndsWith("相比") || conditional && !Incomplete.IsMatch(a)
            || a.StartsWith("关于") && FollowQuestion.IsMatch(b)))
            divider=english ? ", " : "，";
        if (english && !extra && tail.Length>1 && char.IsUpper(tail[0]) && char.IsLower(tail[1]))
            tail=char.ToLowerInvariant(tail[0])+tail[1..];
        // ASR often invents a question mark for the first half, and a period for the second.
        if (open && earlier.TrimEnd().EndsWith('？') && !extra && tail.EndsWith('。')) tail=tail[..^1]+"？";
        if (open && earlier.TrimEnd().EndsWith('?') && !extra && tail.EndsWith('.')) tail=tail[..^1]+"?";
        var result=a+divider+tail;
        return result.Length<=MaxJoinedLength && Core(result)!=Core(a) ? result : null;
    }
}
