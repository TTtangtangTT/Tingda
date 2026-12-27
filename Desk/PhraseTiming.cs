using System.Text.RegularExpressions;

namespace EchoDesk;

/// <summary>Estimates a conversational endpoint from recognized words, not
/// the recognizer's punctuation alone. All delays include the VAD's silence.</summary>
internal static class PhraseTiming
{
    private static Regex Rule(string expression) => new(expression,
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex Spaces = Rule(@"\s+");
    // A stage transition must split the acoustic phrase too. Otherwise a new
    // topic may already have been glued to the setup by the time it reaches
    // the transcript. "另外一个条件" and "接下来请结合…" still belong to it.
    private static readonly Regex TopicChange = Rule(
        @"^(?:(?:好的?|那么|现在|我们?|咱们|那我们|接下来)[，, ]*)*(?:换(?:一)?(?:个|道)?(?:问题|话题|题目)|下(?:一)?(?:个|道)?(?:问题|话题|题)|另(?:一|外一)(?:个|道)(?:问题|话题|题)|(?:还想问|再问|还有)(?:你|您)?一?(?:个|道)(?:问题|题)|第\s*[二三四五六七八九十\d]+\s*(?:个|道)?(?:问题|题)|跳过(?:这个|刚才|前面)|刚才的先不谈|先不谈|到此为止|面试结束|(?:next question|new topic|on another note|moving on|let's switch|a different question)\b)");
    internal static bool StartsNewTopic(string text) => TopicChange.IsMatch(text.TrimStart());
    private static readonly Regex OpenEnd = Rule(
        @"(?:请问|我想问|想了解|想请教|我想说|你刚才说|你提到|关于|对于|比方说|比如说|举个例子|具体来说|换句话说|也就是说|首先|另外|接下来|还有一个问题|主要是|问题是|原因是|假如|假设|如果|那么|因为|所以|但是|或者|然后|同时|以及|也就是|通过|针对|结合|考虑到|包括|采用|使用|选择|需要|负责|如何|你为什么|您为什么|能不能|能否|可不可以|是不是|有没有|请你|请您|能否请你|能否请您|可以|怎么|怎样|是怎么|用了什么|是什么样的|在这个项目中|在这个项目里|这个项目的|[的把将和与给及让]|(?:你|您|们|是|如何|怎么|怎样|为什么|尝试|需要|能否|会|可以|请|要|再|然后|先|当时|通常)(?:在|从|对|向|用|想|能))(?:一下|点|呢|啊|呃|嗯)*$");
    private static readonly Regex OpenStart = Rule(
        @"^(?:(?:好|那|那么|我|想|还想|再|请|您|你|能不能|可以|先|问|请教|一下|个问题|简单|介绍|讲讲|描述|具体|解释|就是|刚才|关于|有关|这个问题|我这边|一个问题|最后|第二个问题)+)$");
    private static readonly Regex IncompleteVerb = Rule(
        @"(?:为什么|为何|怎么|怎样|如何)(?:呢|会|能|要|才|去|需|可|需要|可以|能够|才能|还要|应该|选择|实现|保证|处理|解决|提高|提升|支持|避免|进行|设计|验证|使用|优化|降低|决定|判断|理解|管理|衡量|评估|控制|确保|防止|考虑|看待|说明|解释|区分|减少|做到|完成|部署|应对|通过|来|做|对|把|将|用|去做|能做|想做){0,3}[提优设解保避选处改降缓增实减进验管应支判防控需可使为]?$");
    private static readonly Regex MissingObject = Rule(
        @"(?:介绍一下|介绍下|谈一?谈|说一?说|讲一?讲|描述一下|解释一下|谈一下|说一下|讲一下|你觉得|你认为|您认为|你们认为|当时要|你们要|为什么要|主要包括|你的工作是|我的问题是|哪些方面的|这个问题的|你们在|你会如何|你们当时|你们能|我想了解一下|(?:为什么|为何)(?:不|没|没有)(?:用|选|使用|采用|选择|考虑)|(?:与|跟|和|比).{1,23}相比)$");
    private static readonly Regex CompleteForm = Rule(
        @"(?:(?:是|当时|最初|你们|你|您)?(?:怎么|怎样|如何|哪[里个种])[^，。？！,!?]{1,30}的|什么(?:作用|用|功能|应用)|有什么不同|怎么(?:做|解决|处理|应对|保证|验证|选择|优化)|如何(?:处理|应对|解决)|为什么这么做|为什么这样做|有什么建议|为什么选它)$");
    private static readonly Regex Setup = Rule(
        @"(?:如果|假设|假如|比如|关于|对于|针对|结合|从你的|从您的|你刚才|你刚刚|前面提到|我想问|我看到|我注意到|看你|简历上|在.{1,28}(?:里|中|上|时|时候|方面|过程中))");
    private static readonly Regex Question = Rule(
        @"(?:为什么|为何|怎么|怎样|如何|什么|哪[些种个一几里块项部分位类]|有何|是否|能否|能不能|有没有|是不是|会不会|多少|多大|多长|多久|谁来|何时|区别|优缺点|原因|有什么|[吗嘛呢]$)");
    private static readonly Regex Imperative = Rule(
        @"(?:请|麻烦|能否|能不能|可不可以|可以|你|您|来|再|先|简要|简单|具体|详细|分别|大致)*(?:介绍|说说|谈谈|讲讲|解释|说明|描述|分析|比较|分享|讲一下|说一下|谈一下|设计|举个|举例|总结|阐述|简述|实现|演示|写一).{3,}");
    private static readonly Regex NewQuestion = Rule(
        @"^(?:请问|那请问|我再问|再问|下一个问题|还有一个问题|第二个问题|接下来|另外|再来|请介绍|请解释|请说|请谈|请给|请你|请您|如何|为什么|怎么|如果|你们是|你在|你能|能不能|可以再|那你|再讲|具体呢|然后呢|还有呢|举个例子)");
    private static readonly Regex EnglishOpen = Rule(
        @"(?:\b(?:if|whether|when|because|then|so|about|for|in|the|that|to|of|and|or|you|your|a|an|is|are|can|did|would|using|like|with|explain|describe|tell me|could you|how do you|how would you)|(?:let me ask|my question is))$");
    private static readonly Regex EnglishComplete = Rule(
        @"^(?:why|how so|where|what else|can you elaborate|could you elaborate|what .+ (?:used? (?:it|this|that)|used) for|who .+ with)$");
    // A question can introduce a noun phrase, then resume with a relative
    // clause, e.g. "What were the main difficulties ... you faced at work?"
    private static readonly Regex EnglishNounPhrase = Rule(
        @"^(?:what|which) (?:is|are|were|was) (?:the|your|some) (?:main|biggest|key|primary|major|most important|greatest|hardest|principal) [a-z-]+$");
    private static readonly Regex IndirectQuery = Rule(
        @"^(?:i(?:'d|’d| would)? (?:like|want) to (?:know|understand|ask)|i was wondering|i wonder|my question is)[,: ]+(?:how|why|what|when|where|whether|if|which|who)\s+\S+ \S+");
    public static bool IsIndirectEnglish(string text) => IndirectQuery.IsMatch(text.Trim());
    private static readonly Regex EnglishQuery = Rule(
        @"^(?:(?:well|so|and|please)\s+)*(?:how|why|what|where|when|which|who|can|could|would|will|did|do|does|is|are|have|has|tell|explain|describe|introduce|design|compare|discuss|show|write|summarize|define)\b");

    private static string Clean(string text) => Spaces.Replace(text.Trim(), " ")
        .TrimEnd(' ', '，', ',', '？', '?', '!', '！', '。', '.', '：', ':', '…', '、', '；', ';', '”', '’');

    // Examples: "请问数据库索引。" is still a topic, while "请问数据库
    // 索引为什么能提高查询速度？" is sufficiently complete for a quick reply.
    public static int WaitMs(string text)
    {
        string value = Clean(text);
        if (value.Length == 0) return 3000;
        if (value is "为什么" or "为何" or "还有呢" or "为什么呢" or "具体呢" or "然后呢" or "怎么说" or "比如呢" or "举例" or "举个例子")
            return 1850;
        if (text.TrimEnd().EndsWith('，') || text.TrimEnd().EndsWith(',') || text.TrimEnd().EndsWith('：')) return 4100;
        if (value.EndsWith("是为什么") || value.EndsWith("是为何") || EnglishComplete.IsMatch(value)) return 1500;
        if (CompleteForm.IsMatch(value)) return 1650;
        if (MissingObject.IsMatch(value)) return 5300;
        if (value.Length>3 && IncompleteVerb.IsMatch(value)) return 5150;
        if (OpenEnd.IsMatch(value) || OpenStart.IsMatch(value) || EnglishOpen.IsMatch(value)) return 5600;
        bool question = Question.IsMatch(value);
        if (EnglishNounPhrase.IsMatch(value)) return 3550;
        if (IsIndirectEnglish(value)) return 1650;
        if (EnglishQuery.IsMatch(value))
            return value.Contains(' ') && (value.Split(' ').Length >= 4 || text.TrimEnd().EndsWith('?')) ? 1550 : 3900;
        var directive = Imperative.Match(value);
        if (directive.Success && directive.Index == 0) return 1650;
        if (!question && (Setup.IsMatch(value) || value.StartsWith("请问"))) return 5000;
        if (value.EndsWith("吗") || value.EndsWith("呢") || value.EndsWith("么样") || value.EndsWith("多少") ||
            value.EndsWith("是什么") || value.EndsWith("区别") || value.EndsWith("怎么办")) return 1400;
        if ((question && value.Length>=4) || directive.Success) return 1650;
        if (value.Length<7) return 5000;
        if (text.IndexOfAny(['?','？']) >= 0) return 2200;
        return 3200;
    }

    public static bool Separate(string earlier, string next)
    {
        if (StartsNewTopic(next)) return true;
        string start=Clean(next);
        if (start.Length == 0 || WaitMs(earlier)>2200 || WaitMs(next)>2200) return false;
        return NewQuestion.IsMatch(start) || EnglishQuery.IsMatch(start) ||
            (Question.IsMatch(start) && (Question.IsMatch(Clean(earlier)) || Imperative.IsMatch(Clean(earlier))
                 || earlier.TrimEnd().EndsWith('？') || earlier.TrimEnd().EndsWith('?')));
    }
}
