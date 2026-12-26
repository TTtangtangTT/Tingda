using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Diagnostics;
using EchoDesk;

// Synthetic transcripts only. Gaps are supplied in milliseconds, not slept.
Console.OutputEncoding = Encoding.UTF8;
int checks = 0, failures = 0;
void Report(string reason, string earlier, string next, int gapMs, string? actual)
{
    failures++;
    Console.WriteLine($"FAIL #{checks} {reason} [{gapMs} ms] {earlier} | {next} => {actual ?? "<null>"}");
}

// Allow different punctuation and spacing. English words must retain their
// boundaries, so "difficultiesyou" cannot pass as "difficulties you".
string Flat(string s) => new(s.Normalize(NormalizationForm.FormKC).ToLowerInvariant()
    .Where(char.IsLetterOrDigit).ToArray());
bool Has(string s, string term) => term.All(c => char.IsAsciiLetter(c) || c==' ')
    ? Regex.IsMatch(s, @"(?<![a-z])" + Regex.Escape(term).Replace(@"\ ", @"\s+") + @"(?![a-z])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)
    : Flat(s).Contains(Flat(term),StringComparison.Ordinal);
void Join(string earlier, string next, int gapMs, string[] keep, bool oneSentence = true, string? overlap = null)
{
    checks++;
    string? joined = QuestionContinuation.TryJoin(earlier,next,gapMs);
    if (string.IsNullOrWhiteSpace(joined))
    {
        Report("应合并",earlier,next,gapMs,joined);
        return;
    }
    var lost = keep.Where(t => !Has(joined,t)).ToArray();
    string flat = Flat(joined);
    if (lost.Length != 0)
        Report("缺少关键词或英文词粘连 " + string.Join("/",lost),earlier,next,gapMs,joined);
    else if (overlap != null && flat.IndexOf(Flat(overlap),StringComparison.Ordinal) != flat.LastIndexOf(Flat(overlap),StringComparison.Ordinal))
        Report("重叠词重复 " + overlap,earlier,next,gapMs,joined);
    else if (oneSentence && Regex.IsMatch(joined,@"[?？。]\s*[\p{L}\p{N}]"))
        Report("半句中间保留了错误的终止标点",earlier,next,gapMs,joined);
    else if (Regex.IsMatch(joined,@"[?？,，。]\s*[?？,，。]"))
        Report("拼接后出现连续标点",earlier,next,gapMs,joined);
}
void Apart(string earlier, string next, int gapMs)
{
    checks++;
    var joined = QuestionContinuation.TryJoin(earlier,next,gapMs);
    if (joined != null) Report("不应合并",earlier,next,gapMs,joined);
}

// The original question timer may already have expired before the speaker
// supplies the predicate, object or main clause. ASR punctuation is unreliable.
Join("请介绍一下？", "你的毕业设计和你负责的模块。", 6000, ["介绍","毕业设计","负责的模块"]);
Join("关于你刚才介绍的订单系统？", "在流量翻十倍时，如何避免重复扣款？", 8100, ["订单系统","流量翻十倍","重复扣款"]);
Join("我想问的是你负责的？", "支付模块上线之后，失败率降低了多少？", 9500, ["负责","支付模块","失败率","多少"]);
Join("假设并发请求量突然增加十倍。", "你会怎么调整限流策略？", 12000, ["并发请求量","十倍","限流策略"]);
Join("你们在划分训练集和测试集的时候，", "是怎么避免数据泄漏的？", 15000, ["训练集","测试集","数据泄漏"]);
Join("为什么你认为？", "分层抽样比简单随机抽样更适合这个实验？", 7800, ["为什么","分层抽样","随机抽样","实验"]);
Join("你们是如何把", "订单查询的 P95 延迟降到 80 毫秒的？", 10500, ["如何","订单查询","P95","80 毫秒"]);
Join("在你刚才介绍的这个项目里？", "你主要负责哪一部分？", 6500, ["项目","负责","哪一部分"]);
Join("   请问你刚才提到的 Redis？   ", "  在这个项目里起什么作用？  ", 11200, ["Redis","项目","什么作用"]);

// A complete initial question can receive a strict constraint after a pause.
// It is fine to keep that question mark when the addition is a new sentence.
Join("请设计一个短链接服务。", "补充一个条件，所有链接都要保留五年。", 9000, ["短链接","保留五年"],false);
Join("你会如何保证订单幂等？", "前提是不能使用 Redis，也不允许新增数据库表。", 15000, ["订单幂等","不能使用","Redis","不允许新增数据库表"],false);
Join("这两个模型的准确率相差多少？", "我是指只看夜间采集的那部分样本。", 7200, ["准确率","夜间","样本"],false);
Join("请介绍一下你的项目经历。", "具体来说，只讲你独立完成的部分。", 10500, ["项目经历","独立完成"],false);
Join("优化前后 P95 响应时间相差多少？", "刚才说错了，我问的是 P99。", 6300, ["响应时间","P99"],false);
Join("请解释为什么选了 MySQL。", "更正一下，是 PostgreSQL。", 11000, ["为什么","PostgreSQL"],false);
Join("请比较两个算法在一万条样本上的表现？", "不是一万条，是十万条。", 13400, ["两个算法","十万条"],false);

// A repeated suffix at a recognizer boundary should survive exactly once.
Join("请介绍一下你负责的订单模块？", "订单模块的异常回滚流程。", 6700, ["介绍","订单模块","异常回滚流程"],overlap:"订单模块");
Join("你们在做性能压测的时候，", "性能压测的时候如何统计 P99 响应时间？", 8650, ["你们","性能压测的时候","P99","响应时间"],overlap:"性能压测的时候");
Join("为什么你们在这个项目里选择了 Redis？", "Redis 而不是 Memcached？", 10200, ["为什么","Redis","Memcached"],overlap:"Redis");
Join("What were the main difficulties?", "you faced at work?", 8600, ["main difficulties","you faced","work"]);
Join("Could you tell me about the?", "project you led last summer?", 12000, ["tell me","project","last summer"]);
Join("How would you handle a sudden increase in", "traffic without adding more servers?", 6800, ["sudden increase","traffic","without adding","servers"]);
Join("I would like to know whether?", "your model still works with noisy labels.", 14500, ["whether","your model","noisy labels"]);
Join("How would you design a cache?", "One more constraint: it must fit in 256 MB.", 7200, ["design","cache","256 MB"],false);
Join("How did you choose the sampling rate?", "the sampling rate for the second experiment?", 9900, ["choose","sampling rate","second experiment"],overlap:"sampling rate");
Join("请问数据库索引为什么？","能提高查询速度。",9300,["数据库索引为什么能提高查询速度"]);
Join("在这次压测中你们是如何解决？","订单高峰期响应超时的问题？",12300,["如何解决订单高峰期","超时"]);
Join("你们在项目里是怎么处理？","并发提交导致的重复订单的？",7600,["怎么处理并发","重复订单"]);
Join("请问你为什么决定采用？","这种分阶段的训练方法？",9200,["采用这种","训练方法"]);
Join("你们怎么保证数据一致性？","嗯，主要是想问多个服务并发写入的时候。",8800,["数据一致性","并发写入"],false);
Join("这个系统有哪些性能瓶颈？","以及你是怎么解决这些瓶颈的？",14000,["性能瓶颈","怎么解决"],false);
Join("请简单说一下你的项目。","呃，特别是你自己完成的部分。",8900,["项目","你自己完成"],false);
Join("如果线上服务突然宕机？","请问你会怎么恢复？",12500,["线上服务","恢复"]);
Join("你会如何设计缓存？","要求不能使用外部服务。",10700,["缓存","不能使用"],false);
Join("请问你刚才提到的？","那个时序预测模型具体怎么训练？",25900,["刚才提到的","时序预测模型","怎么训练"]);
Join("How do you guarantee?","that no requests are lost?",8000,["guarantee","no requests"]);
Join("Tell me about your project.","To clarify, focus on your own role.",16000,["project","own role"],false);

// Same subject does not make two complete questions one question.
Apart("你在项目中承担了什么职责？","你们为什么选择 PostgreSQL？",6000);
Apart("这个模型的准确率是多少？","训练集一共有多少条样本？",9000);
Apart("这个项目的目标是什么？","你在这个项目中具体负责什么？",12200);
Apart("请介绍一下你的毕业设计。","第二个问题，什么是数据库事务？",15000);
Apart("如何避免超卖？","换个话题，你对未来三年的职业规划是什么？",6500);
Apart("你们目前线上有几台服务器？","请解释一下 TCP 三次握手。",10400);
Apart("What did you build?","How did you test it?",8500);
Apart("How was the training set collected?","What is your biggest strength?",13000);
Apart("为什么选择 Redis？","What is a database transaction?",7100);
Apart("为什么选择 Redis？","Redis 还有哪些数据类型？",7900);
Apart("请问你刚才提到的？","算了，我们换一道题，为什么想来我们公司？",6900);
Apart("你会怎么解决？","为什么不用数据库锁？",9600);
Apart("这个需求最难的部分是什么？","举个例子。",8900);
Apart("为什么要这么做？","具体呢？",6800);
Apart("请介绍一下项目？","那你刚才讲的内容有什么依据？",10500);
Apart("你觉得这个方法怎么样？","第二个问题，模型必须在本地运行吗？",9300);
Apart("订单为什么会失败？","用户最多能下多少单？",9000);
Apart("如何处理缓存雪崩？","假如数据库也出故障了怎么办？",16000);
Apart("Why did you choose it?","How would you handle a production failure?",9500);
Apart("如果机器断网。","顺便问一下，你还会哪些语言？",8200);
Apart("请介绍一下你的论文。","我想再问一个问题，内存最多能用多少？",7500);
Apart("如何设计支付平台？","请设计一个完全独立的评论系统。",8000);
Apart("请简单介绍一下。","刚才那题先跳过，下一个问题是模型的优势是什么？",8200);
Apart("你能介绍一下？","业务范围。",-1);

// Joining must never turn an echo or a non-speech tag into another prompt.
foreach (var noise in new[]{"","  ","……","嗯嗯。","好的。","谢谢。","[音乐]","[noise]"})
    Apart("请介绍一下？",noise,7800);
Apart("", "请介绍一下你的项目。",6000);
Apart("你在这个项目里负责什么？","你在这个项目里负责什么？",7200);
Apart("请介绍一下？","请介绍一下。",6500);
Apart("How did you test it?","how did you test it.",8900);
Apart("假设并发量增长十倍，","你会怎么扩容？",31000);
Apart("请介绍一下？","你的毕业设计和你负责的部分。",45000);
Apart("What were the main difficulties?","you faced at work?",61000);

// These can be a fresh follow-up, a repair, or the end of a sentence.
// Report the policy without penalizing either interpretation.
foreach (var (first,next,gap) in new[]{
    ("请讲一下这个项目。","主要是技术方面。",8500),
    ("方案为什么这样设计？","能举个例子吗？",10500),
    ("你们的模型效果怎么样？","那召回率呢？",9000),
    ("你负责过支付系统吗？","为什么？",6900),
    ("假设服务突然宕机。","那么，恢复后呢？",29500),
    ("How did you test it?","In production?",8000)})
    Console.WriteLine($"OBS [{gap} ms] {first} | {next} => {QuestionContinuation.TryJoin(first,next,gap) ?? "<null>"}");

Console.WriteLine($"Cases {checks}, failures {failures}");
var examples=JsonSerializer.Deserialize<VoicePair[]>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"VoicePairs.json")))!;
var clock=Stopwatch.StartNew();
int before=failures;
foreach (var item in examples)
{
    checks++;
    string? current=QuestionContinuation.TryJoin(item.first,item.second,item.gapMs);
    if ((current!=null)!=item.expectedJoin) Report("合成音频断句回归",item.first,item.second,item.gapMs,current);
}
Console.WriteLine($"Voice-pair replay {examples.Length-(failures-before)}/{examples.Length} in {clock.Elapsed.TotalMilliseconds:F1} ms");
Console.WriteLine($"Total {checks}, failures {failures}");
return failures==0 ? 0 : 1;
internal sealed record VoicePair(string first, string second, int gapMs, bool expectedJoin);
