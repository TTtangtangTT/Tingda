using System.Buffers;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace EchoDesk;

internal sealed record Evidence(string File, string Location, string Text);

/// <summary>
/// Immutable, in-memory passage index. Evidence is always a contiguous excerpt
/// of one original document part, never a generated summary or a merged quote.
/// </summary>
internal sealed class ProjectIndex
{
    [Flags]
    private enum Topic
    {
        None = 0, Goal = 1, Work = 2, Method = 4, Stack = 8, Result = 16, Limit = 32,
        Speed = 64, Throughput = 128, Accuracy = 256, Cost = 512, Data = 1024,
        Evaluation = 2048, Novelty = 4096, Difficulty = 8192, Profile = 16384
    }

    // Question wording need not be the same as the wording in a report.
    // Separate cue sets keep e.g. a named technology from matching every
    // paragraph that happens to mention a different item of the tech stack.
    private sealed class Cue(Topic topic, string body, string ask)
    {
        public readonly Topic Tag = topic;
        public readonly SearchValues<string> Body = Terms(body);
        public readonly SearchValues<string> Ask = Terms(ask);
        public readonly string[] Aliases = ask.Split('|');
    }

    private static SearchValues<string> Terms(string text) =>
        SearchValues.Create(text.Split('|'), StringComparison.Ordinal);

    private static readonly Cue[] Cues = [
        new(Topic.Goal,
            "项目目标|项目背景|研究目标|研究背景|项目简介|项目概述|项目旨在|旨在|为了解决|主要解决|致力于|要解决|目标是|目标：|目标:|背景：|背景:|面向|痛点|针对|为解决|需求是|研究目的|设计目的|本项目|本课题|本研究|本文提出|objective|our goal|aims to|we aim|the goal|designed to|overview|purpose|problem statement|we built",
            "目标|目的|解决了什么|解决什么|做了什么|做什么的|做的什么|做的是什么|做什么用|干什么的|为什么做|项目背景|研究背景|选题背景|痛点|意义|动机|需求|objective|goal|purpose|problem did|aim of|motivation|project do"),
        new(Topic.Work,
            "本人|我负责|我主要|我承担|我担任|我独立|我完成|我主导|我参与|由我|职责|分工|具体贡献|个人贡献|我的工作|个人工作|主要任务|工作内容|负责|承担|任务分配|独立完成|独立实现|主要负责|主要承担|主导开发|担任|牵头|岗位|responsib|my role|my contribution|i led|i built|i owned|i handled|i developed|i designed|i implemented|i was|i worked|i managed|owned the",
            "负责|职责|分工|角色|承担|个人贡献|个人的贡献|你的贡献|你的主要工作|你做了|你干了|你具体做|你做过什么|做了哪些工作|你参与|你实现|你主导|亲自|自己做|独立完成|哪一部分|哪部分|哪一块|哪块|岗位|your role|your part|your work|your contribution|what did you do|your responsibilities|your tasks|in charge of|which part did you|responsib|you personally|you own|you handle|you implement|you contribute|you work on"),
        new(Topic.Method,
            "采用|选用|运用|使用了|算法|方法|技术方案|研究方案|技术路线|架构设计|实现方式|解决方案|通过|引入|设计了|构建了|提出了|基于|利用|开发了|实现了|建模|模型训练|处理流程|approach|method|algorithm|solution|implemented|we use|we chose|using |based on|designed a",
            "方法|方案|技术路线|怎么做的|如何做的|怎么实现|如何实现|实现过程|实现思路|设计思路|怎么解决|如何解决|怎么完成|核心算法|采用什么|为什么选用|为什么选择|approach|method|solution|how did you implement|how did you solve"),
        new(Topic.Stack,
            "技术栈|技术选型|架构|框架|前端|后端|数据库|编程语言|开发工具|开发环境|部署环境|微服务|运行环境|tech stack|architecture|framework|backend|frontend|python|pytorch|tensorflow|react|spring boot|springboot|vue|mysql|postgresql|redis|kafka|docker|kubernetes|fastapi|sql server|.net|golang|java|c++|c#",
            "技术栈|技术选型|用了什么技术|用了哪些技术|哪些技术|什么技术|什么框架|哪些框架|系统架构|项目架构|技术架构|开发工具|开发环境|编程语言|tech stack|technologies|architecture|which framework|what framework|programming language"),
        new(Topic.Result,
            "实验结果|结果表明|研究发现|研究结果|结果显示|实验表明|测试结果|项目成果|项目成效|项目收益|最终|结论|上线后|上线运行|完成了|提升|降低|缩短|提高|下降|减少|增长|节省|准确率|召回率|性能指标|达到|降至|增至|优化后|实测|改善|压测|outcome|result|achieved|improved|reduced|decreased|increased|saved |delivered|impact|measured",
            "成果|结果|效果|成效|收益|结论|指标|提升多少|降低多少|降了多少|提高多少|改善多少|提升了|降低了|提高了|缩短了|减少了|量化|实验结果|测试结果|有什么变化|性能如何|表现如何|上线后|result|outcome|impact|improvement|metrics|benefit|how much"),
        new(Topic.Limit,
            "局限|不足|限制|缺点|欠缺|缺陷|改进方向|有待|仍需|仍有|还需|尚未|尚不|不适用|受限|只覆盖|仅覆盖|仍未|未来工作|未来研究|后续工作|后续改进|后续计划|下一步|展望|待优化|待解决|仍然存在|存在问题|未覆盖|无法覆盖|风险点|泛化能力有限|limitation|weakness|drawback|future work|not yet|remaining issue|still need|does not support|limited to|room for improvement",
            "不足|局限|缺点|缺陷|限制|改进空间|哪些改进|待改进|如何改进|怎么改进|还可以改|可以改进|还需改|有待|未来|后续|下一步|展望|优缺点|短板|问题还没|存在什么问题|有哪些问题|风险|边界|limitation|weakness|drawback|future work|next step|could be improved|would you improve|remaining issues"),
        new(Topic.Speed,
            "延迟|时延|延时|耗时|响应时间|响应速度|响应时长|处理时间|等待时间|加载时间|首字时间|首包时间|推理时间|毫秒|latency|response time|processing time|load time|p95|p99|p50",
            "时延|延迟|延时|耗时|响应时间|响应速度|响应时长|处理时间|等待时间|加载时间|推理时间|毫秒|快了多少|latency|response time|delay|processing time|p95|p99|p50"),
        new(Topic.Throughput,
            "吞吐|并发|每秒请求|每秒处理|每秒交易|每秒查询|throughput|requests per second|concurrency|qps|tps|rps",
            "吞吐|并发|每秒请求|每秒处理|throughput|requests per second|concurrency|qps|tps|rps"),
        new(Topic.Accuracy,
            "精度|准确率|正确率|召回率|误差|准确度|识别率|查准率|查全率|命中率|误报率|准确性|accuracy|precision|recall|f1|auc|rmse|mae |iou|error rate",
            "精度|准确率|正确率|召回率|误差|准确度|识别率|查准率|查全率|命中率|误报率|准确性|accuracy|precision|recall|f1|auc|rmse|mae|iou|error rate"),
        new(Topic.Cost,
            "成本|预算|费用|开销|节约|节省|经费|cost |budget|expenditure|savings",
            "成本|预算|费用|开销|节省|经费|cost|budget|savings"),
        new(Topic.Data,
            "数据来源|数据集|样本量|样本数|样本来源|数据采集|样本规模|训练样本|收集了|采集了|标注了|数据来自|训练集|测试集|验证集|样本来自|原始数据|总样本|dataset|data set|data source|sample size|training data|test set|samples",
            "数据来源|数据集|样本规模|数据从|数据怎么来|数据哪里|哪里获取|多少数据|多少样本|样本|训练数据|dataset|data set|data source|sample size|samples|training data"),
        new(Topic.Evaluation,
            "验证|评估|评测|对照实验|消融实验|对比实验|测试方案|测试方法|实验设计|实验设置|实验条件|基线模型|交叉验证|评判标准|evaluation|validation|baseline|ablation|benchmark|tested on",
            "验证|评估|评测|对照实验|消融|对比实验|实验设计|实验设置|实验条件|测试方法|基线|可靠性|有效性|如何测试|怎么测试|evaluate|validation|validate|baseline|ablation|benchmark"),
        new(Topic.Novelty,
            "创新|首次|改进了|提出了|特色|新颖|不同于|区别于|新方法|原创|主要贡献|核心贡献|novel|innovation|contribution|first time",
            "创新|新颖|特色|独特|区别于|主要贡献|核心贡献|novel|innovation|original contribution"),
        new(Topic.Difficulty,
            "难点|困难|挑战|瓶颈|障碍|痛点|棘手|难题|困境|问题在于|挑战在于|challenge|difficulty|bottleneck|obstacle",
            "难点|困难|挑战|瓶颈|障碍|棘手|难题|遇到的问题|遇到什么问题|challenge|difficulty|bottleneck|obstacle"),
        new(Topic.Profile,
            "姓名|我叫|就读|毕业于|应届生|专业|学历|硕士|本科|博士|教育背景|工作经历|实习经历|任职|求职意向|个人简介|自我介绍|education|graduated|bachelor|master's|my name|work experience|internship",
            "自我介绍|介绍你自己|介绍一下自己|介绍一下你自己|个人情况|个人经历|教育背景|你的背景|你的专业|毕业|什么专业|学历|实习经历|工作经历|tell me about yourself|introduce yourself|your background|your education|your experience")
    ];

    private const Topic Metrics = Topic.Speed | Topic.Throughput | Topic.Accuracy | Topic.Cost;
    private static readonly SearchValues<string> Personal = Terms("本人|我负责|我主要|我的|我独立|我承担|由我|我参与|我担任|我主导|个人贡献|个人职责|my role|i led|i built|i owned|i was|i designed|i implemented|i developed|i managed");
    private static readonly SearchValues<string> Others = Terms("其他人|其他同事|供应商|外包|其他部门|其他成员|由他|由她|团队负责|团队承担|teammate|vendor|contractor|another team|colleague");
    private static readonly SearchValues<string> GroupQuery = Terms("团队|谁|分工|同事|其他人|供应商|外包|team|who |vendor|contractor");
    private static readonly SearchValues<string> ClearGoal = Terms("项目目标|项目简介|项目概述|项目背景|研究目标|研究目的|本项目|本课题|旨在|目标是|为了解决|objective|goal of|our goal|aims to|project overview");
    private static readonly SearchValues<string> ClearMethod = Terms("采用|算法|方案|技术路线|方法|架构设计|引入|提出|建模|模型训练|approach|method|algorithm|solution|we chose");
    private static readonly Regex AppliedMethod = new(@"(?:使用|借助|选取|选择|引入)[^。；，\n]{1,36}(?:进行|实现|识别|优化|分类|评估|建模|训练|预测|分析|检测|处理|解决|构建|作为|来做|计算|提取)",RegexOptions.NonBacktracking);
    private static readonly SearchValues<string> ClearStack = Terms("技术栈|开发环境|技术选型|开发工具|架构|tech stack|architecture|technologies|frameworks");
    private static readonly SearchValues<string> Observed = Terms("测试结果|压测结果|实际结果|实测|验收|上线后|优化后|最终|达到|测得|统计显示|性能测试|测试记录|observed|production|measured|after deployment|achieved");
    private static readonly SearchValues<string> Planned = Terms("目标|预计|预期|计划|争取|有望|需求|假设|估算|希望|should|target|planned|expected");
    private static readonly SearchValues<string> Quantitative = Terms("多少|具体值|数据|变化|提升了|提高了|降低了|优化前后|how much|how many|by what");
    private static readonly Regex PersonalQuestion = new(@"(?:你|您|我)(?:在|对|个人).{0,16}(?:做了|做过|干了|贡献|负责|承担|分工|具体工作|实现了)|your (?:main |personal |specific )?(?:role|tasks?|contributions?)\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly SearchValues<string> Comparison = Terms("降至|下降|降低|减少|缩短|减至|增长|提高|提升|优化后|降到|从原|相比|对比|节省|提升至|reduced|decreased|improved|increased|from |→|->");
    private static readonly SearchValues<string> ProjectWords = Terms("项目|课题|论文|本系统|研究|毕业设计|project|thesis|research|this system");
    private static readonly SearchValues<string> OverviewWords = Terms("介绍|简介|整体|概述|概览|背景|总结|概括|讲讲|说说|做了什么|做的是什么|做什么|干什么|简单谈|主要内容|主要功能|overview|summarize|summarise|tell me about|walk me through|describe|about your project");
    private static readonly SearchValues<string> Noise = Terms("参考文献|目录页|致谢|版权所有|保留所有权利|免责声明|无关内容|页眉|页脚|table of contents|all rights reserved|bibliography|references|copyright");
    private static readonly Regex Page = new(@"第\s*(?<n>\d{1,4})\s*(?:页|张幻灯片)|(?:page|slide|幻灯片)\s*(?<n>\d{1,4})\b", RegexOptions.CultureInvariant);
    // Bare .js is ambiguous (Node.js, Next.js, ...). Only treat it as a
    // missing source file inside quotes; known names still match directly.
    private static readonly Regex DocumentSuffix = new(@"(?<=[\p{L}\p{N}_)\]-])\.(?:pdf|docx?|pptx?|xlsx?|csv|txt|md|markdown|cs|py|ts|java|cpp|c|h|go|rs|m|sql|r)(?![a-z0-9_])", RegexOptions.CultureInvariant);
    private static readonly Regex QuotedFile = new(@"[《“""](?<file>[^《“""》”\r\n]{1,300}\.[a-z]{1,8})[》”""]", RegexOptions.CultureInvariant);
    private static readonly Regex NamedSystem = new(@"(?<name>[\u3400-\u9fff]{2,20}?)(?:系统|平台|业务线|模块|项目)", RegexOptions.CultureInvariant);
    private static readonly SearchValues<string> PercentileHints = Terms("p|分位");
    private static readonly Regex Percentile = new(
        @"(?<![a-z0-9.])(?:t?p[ _-]*(?<n>\d{1,3}(?:\.\d+)?)|(?:第\s*)?(?<n>\d{1,3}(?:\.\d+)?)\s*%?\s*(?:百分位|分位|(?:th\s*)?percentile))(?!\d|\.\d)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex Figure = new(@"[+\-−]?(?:\d+(?:,\d{3})*(?:\.\d+)?|\.\d+)(?:e[+\-−]?\d+)?(?:\s*[%‰])?", RegexOptions.CultureInvariant);
    private static readonly Regex Generic = new(
        @"你们|我们|这个|那个|这些|这里|什么|哪些|哪种|怎么|怎样|如何|是否|多少|几种|哪个|哪一|能够|可以|一下|一个|项目|论文|课题|研究|系统|细节|详细|具体|简单|介绍|请问|解释|说明|展开|讲讲|谈谈|说说|有关|关于|通过|使用|采用|应用|原理|主要|自己|个人|部分|方面|贡献|负责|内容|问题|实际|涉及|有什么|做过|降低|提升|减少|提高|优化|改善|缩短|实现|下降|变化|做了|之前|以后|相关|结果|分别|其中|为什么|是不是|还有|有哪些|根据|报告|文档|材料|文件|里面|提到|情况|分析|总结|概括|体现|简介|概述|概览|背景|简述|简要|总体|整体|一句话|最大|地方|表现|目前|现在|已有|存在|最初|关键|核心|还能|仍然|进一步|有待|具体的|平均|究竟|到底|做到|需要|未来|这次|说了|谈一谈|讲一讲|[了的是在里中有哪些怎么我您你们请用和与给能吗呢]|" +
        @"\b(?:the|a|an|to|of|as|be|is|are|was|were|will|would|could|can|have|has|did|do|does|for|on|about|your|you|it|me|we|our|i|in|at|by|with|and|or|that|this|these|there|how|what|why|which|when|where|who|please|much|many|give|describe|tell|talk|explain|summari[sz]e|project|system|research|thesis|improve[d]?|reduce[d]?|decrease[d]?|increase[d]?|work|own|personally|use[d]?)\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private sealed record Passage(int Doc, string Location, string Text, string Folded, Topic Tags, string[] Percentiles,
        bool Measured, bool FirstPerson, bool Chinese, int ResultQuality, int Quality);
    private readonly record struct QuoteKey(string Body, string Figures);
    private sealed record Source(string Name, string Full, string Stem);
    private sealed record Subject(HashSet<int> Documents, SearchValues<string> Terms);
    private readonly record struct Ranked(int Id, double Score);
    private readonly Source[] files;
    private readonly List<Passage> passages = [];
    // A posting packs the passage index and a capped term frequency. Ordinal
    // span lookup avoids allocating a new string for every repeated bigram.
    private readonly Dictionary<string, List<int>> words = new(StringComparer.Ordinal);
    private readonly List<int> leaders = [];

    private ProjectIndex(int count) => files = new Source[count];

    public static ProjectIndex Create(IReadOnlyList<ProjectDocument> documents, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var index = new ProjectIndex(documents.Count);
        var terms = index.words.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int docId = 0; docId < documents.Count; docId++)
        {
            ct.ThrowIfCancellationRequested();
            var doc = documents[docId];
            string full = Fold(doc.Name);
            index.files[docId] = new Source(doc.Name, full, Path.GetFileNameWithoutExtension(full));
            var best = new Dictionary<Topic, Ranked>();
            int ordinal = 0;
            bool table = Path.GetExtension(full) is ".csv" or ".xlsx";
            foreach (var part in doc.Parts)
            {
                ct.ThrowIfCancellationRequested();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string raw in Split(part.Text, table))
                {
                    ct.ThrowIfCancellationRequested();
                    string body = Fold(raw);
                    if (body.Length < 2 || !seen.Add(body) || !body.Any(char.IsLetterOrDigit)) continue;
                    var span = body.AsSpan();
                    Topic tags = Topic.None;
                    foreach (var cue in Cues) if (span.ContainsAny(cue.Body)) tags |= cue.Tag;
                    if((tags & Topic.Method)==0 && AppliedMethod.IsMatch(body)) tags |= Topic.Method;
                    var percentiles = Percentiles(body);
                    if (percentiles.Length > 0) tags |= Topic.Speed;
                    bool measured = body.Any(char.IsDigit);
                    bool compared = span.ContainsAny(Comparison);
                    bool first = span.ContainsAny(Personal);
                    if (measured && ((tags & Metrics) != 0 || compared || body.Contains('%'))) tags |= Topic.Result;
                    int quality = (body.Length >= 14 ? 2 : -2) + (body.Length >= 35 ? 1 : 0)
                        + (ordinal++ == 0 ? 1 : 0) - (span.ContainsAny(Noise) ? 7 : 0);
                    int id = index.passages.Count;
                    int outcome = compared ? 5 : 0;
                    if (measured && (tags & (Topic.Result | Metrics)) != 0)
                        outcome += span.ContainsAny(Observed) ? 5 : span.ContainsAny(Planned) ? -5 : 0;
                    var item = new Passage(docId, part.Location, raw, body, tags, percentiles, measured, first, body.Any(Han), outcome, quality);
                    index.passages.Add(item);
                    foreach (var (start, length) in Tokens(body))
                    {
                        var token = span.Slice(start, length);
                        if (!terms.TryGetValue(token, out var list)) terms.TryAdd(token, list = []);
                        if (list.Count == 0 || (list[^1] >> 5) != id) list.Add((id << 5) | 1);
                        else if ((list[^1] & 31) < 31) list[^1]++;
                    }
                    // Keep a short, per-file pool for fast diverse overviews.
                    void Consider(Topic tag, double score)
                    {
                        if (!best.TryGetValue(tag, out var old) || score > old.Score) best[tag] = new(id, score);
                    }
                    Consider(Topic.None, quality);
                    foreach (var cue in Cues)
                        if ((tags & cue.Tag) != 0) Consider(cue.Tag, quality + Bonus(item, cue.Tag));
                }
            }
            index.leaders.AddRange(best.Values.Select(x => x.Id).Distinct());
        }
        ct.ThrowIfCancellationRequested();
        return index;
    }

    private static bool Han(char c) => c is >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff';
    private static string Fold(string s)
    {
        try { s = s.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { }
        s = s.ToLowerInvariant();
        // PDF text extractors sometimes put spaces between individual Han glyphs.
        if (s.AsSpan().IndexOfAny(" \r\n\t") < 0 || !s.Any(Han)) return s;
        var b = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                if (b.Length > 0 && b[^1] != ' ') b.Append(' ');
                continue;
            }
            if (Han(c) && b.Length > 1 && b[^1] == ' ' && Han(b[^2])) b.Length--;
            b.Append(c);
        }
        return b.ToString();
    }

    private static IEnumerable<(int Start, int Length)> Tokens(string text)
    {
        for (int i = 0; i < text.Length;)
        {
            if (Han(text[i]))
            {
                if (i + 1 < text.Length && Han(text[i + 1])) yield return (i, 2);
                i++;
            }
            else if (char.IsLetterOrDigit(text[i]))
            {
                int start = i++;
                while (i < text.Length && !Han(text[i]) && (char.IsLetterOrDigit(text[i]) || text[i] is '#' or '+')) i++;
                if (i - start is >= 2 and <= 64) yield return (start, i - start);
            }
            else i++;
        }
    }

    private static IEnumerable<string> Split(string text, bool table)
    {
        if (table && text.Length <= 260)
        {
            yield return text.Trim(); // retain the header and units with this row group
            yield break;
        }
        // A hard cut only occurs for very long unpunctuated text. Overlap then
        // keeps identifiers and numeric comparisons searchable across the cut.
        for (int start = 0; start < text.Length;)
        {
            while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
            if (start == text.Length) yield break;
            int edge = Math.Min(text.Length, start + 234);
            int stop = 0;
            for (int i = start; i < edge; i++)
            {
                char c = text[i];
                if (c is '\r' or '\n' or '。' or '！' or '？' or '；' or ';' or '!' or '?' ||
                    (c == '.' && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1]))))
                {
                    stop = i + 1;
                    if (stop - start >= (c is '\n' or '\r' ? 38 : 88)) break;
                }
            }
            bool split = stop - start < 30 && edge < text.Length;
            int end = split || stop - start < 30 ? edge : stop;
            if (end < text.Length && char.IsLowSurrogate(text[end])) end--;
            if (text.Length - end <= 18) end = text.Length;
            yield return text[start..end].Trim();
            start = split && end < text.Length ? end - 24 : end;
            if (start < text.Length && char.IsLowSurrogate(text[start])) start++;
        }
    }

    private static double Bonus(Passage p, Topic interest)
    {
        double score = 0;
        var body = p.Folded.AsSpan();
        if ((interest & Topic.Goal) != 0 && body.ContainsAny(ClearGoal)) score += 8;
        if ((interest & Topic.Work) != 0 && p.FirstPerson) score += 9;
        if ((interest & (Topic.Result | Metrics | Topic.Data)) != 0 && p.Measured) score += 6;
        if ((interest & (Topic.Result | Metrics)) != 0) score += p.ResultQuality;
        if ((interest & Topic.Method) != 0 && body.ContainsAny(ClearMethod)) score += 8;
        if ((interest & Topic.Stack) != 0 && body.ContainsAny(ClearStack)) score += 8;
        return score;
    }

    public Evidence[] Overview(int maxChars, int maxHits) => Overview(maxChars, maxHits, null);

    private Evidence[] Overview(int maxChars, int maxHits, HashSet<int>? only)
    {
        if (maxChars <= 0 || maxHits <= 0 || leaders.Count == 0) return [];
        var pool = leaders.Where(id => only == null || only.Contains(passages[id].Doc)).ToList();
        var output = new List<Evidence>();
        var used = new HashSet<int>();
        var excerpts = new List<QuoteKey>();
        Topic[] sequence = [Topic.Goal, Topic.Work, Topic.Method, Topic.Result, Topic.Stack, Topic.Limit,
            Topic.Novelty, Topic.Data, Topic.Evaluation, Topic.Difficulty, Topic.Profile, Topic.None];
        foreach (var desired in sequence)
        {
            while (maxChars > 0 && output.Count < maxHits)
            {
                int id = -1;
                double best = double.NegativeInfinity;
                foreach (int candidate in pool)
                {
                    var p = passages[candidate];
                    if (desired != Topic.None && (p.Tags & desired) == 0) continue;
                    if (desired == Topic.None && used.Contains(p.Doc)) continue;
                    double score = p.Quality + Bonus(p, desired) + (used.Contains(p.Doc) ? 0 : 5);
                    if (desired == Topic.None && p.Quality <= 0 && output.Count != 0) continue;
                    if (score > best) { best = score; id = candidate; }
                }
                if (id < 0) break;
                pool.Remove(id);
                var chosen = passages[id];
                int room = Math.Min(maxChars, Math.Clamp(maxChars / Math.Min(6, maxHits - output.Count), 28, 260) + 12);
                string excerpt = Excerpt(chosen, room, desired, []);
                if (excerpt.Length == 0 || Repeated(excerpt, excerpts)) continue;
                output.Add(new(files[chosen.Doc].Name, chosen.Location, excerpt));
                used.Add(chosen.Doc);
                maxChars -= excerpt.Length;
                if (desired != Topic.None) break;
            }
        }
        return output.ToArray();
    }

    public Evidence[] Search(string question, int maxChars, int maxHits)
    {
        if (maxChars <= 0 || maxHits <= 0 || passages.Count == 0 || string.IsNullOrWhiteSpace(question)) return [];
        string q = Fold(question.Length <= 1800 ? question : question[..900] + " " + question[^900..]);
        HashSet<int>? only = null;
        // Consume actual names before checking for unavailable documents. A
        // Chinese question can touch a filename, and a name may contain spaces.
        if (q.Contains('.'))
        {
            foreach (Match quoted in QuotedFile.Matches(q))
            {
                string file = quoted.Groups["file"].Value.Trim();
                if ((DocumentSuffix.IsMatch(file) || file.EndsWith(".js", StringComparison.Ordinal))
                    && !files.Any(f => f.Full == file)) return [];
            }
            foreach (int i in Enumerable.Range(0, files.Length).OrderByDescending(i => files[i].Full.Length))
            {
                string name = files[i].Full;
                if (name.Length < 2 || !Mentions(q, name)) continue;
                (only ??= []).Add(i);
                q = q.Replace(name, " ");
            }
            if (DocumentSuffix.IsMatch(q)) return [];
        }
        if (only == null)
        {
            foreach (int i in Enumerable.Range(0, files.Length).OrderByDescending(i => files[i].Stem.Length))
            {
                string stem = files[i].Stem;
                if (stem.Length < 2 || stem is "项目" or "系统" or "论文" or "报告" or "项目背景" or "概述" or "测试" or "项目介绍" or "项目总结" ||
                    stem.All(char.IsDigit) || !Mentions(q, stem) || Percentile.IsMatch(stem) ||
                    (only != null && only.Any(n => files[n].Stem.Length > stem.Length && files[n].Stem.Contains(stem)))) continue;
                (only ??= []).Add(i);
            }
            if (only != null)
                foreach (int i in only) q = q.Replace(files[i].Stem, " ");
        }
        var page = Page.Match(q);
        string? number = page.Success ? page.Groups["n"].Value : null;
        if (number != null) q = Page.Replace(q, " ");
        bool InScope(Passage p)
        {
            if (only != null && !only.Contains(p.Doc)) return false;
            if (number == null) return true;
            string location = p.Location.Replace(" ", "").ToLowerInvariant();
            return location == $"第{number}页" || location == $"第{number}张幻灯片" ||
                location == $"p.{number}" || location == $"page{number}" || location == $"slide{number}";
        }
        var span = q.AsSpan();
        bool project = span.ContainsAny(ProjectWords);
        bool overview = span.ContainsAny(OverviewWords);
        Topic intent = Topic.None;
        foreach (var cue in Cues) if (span.ContainsAny(cue.Ask)) intent |= cue.Tag;
        var requested = Percentiles(q);
        if (requested.Length > 0) intent |= Topic.Speed;
        if (PersonalQuestion.IsMatch(q)) intent |= Topic.Work;
        Topic recognized = intent;
        if ((intent & Metrics) != 0) intent &= ~Topic.Result;
        if ((intent & Topic.Work) != 0) intent &= ~Topic.Goal;
        if ((intent & Topic.Limit) != 0) intent &= ~(Topic.Result | Topic.Method | Topic.Goal);

        string residue = requested.Length > 0 ? Percentile.Replace(q, " ") : q;
        foreach (var cue in Cues)
            if ((recognized & cue.Tag) != 0)
                foreach (var alias in cue.Aliases) residue = residue.Replace(alias, " ");
        var subjects = (intent & Metrics) != 0 ? NamedDocuments(residue) : null;
        if (subjects is { Documents.Count: 0 }) return [];
        var topicWords = Lexical(Generic.Replace(residue, " "));
        var all = Lexical(q).Where(w => words.ContainsKey(w) && !Generic.IsMatch(w))
            .OrderBy(w => words[w].Count).Take(32).ToArray();
        var known = topicWords.Where(words.ContainsKey).OrderBy(w => words[w].Count).Take(24).ToArray();
        if (known.Length == 0 && topicWords.Count < 2)
        {
            if (number != null && intent == Topic.None)
            {
                var pageHits = new List<Evidence>();
                foreach (var p in passages.Where(InScope).Take(maxHits))
                {
                    string text = Excerpt(p, maxChars, Topic.None, []);
                    if (text.Length > 0) pageHits.Add(new(files[p.Doc].Name, p.Location, text));
                    maxChars -= text.Length;
                    if (maxChars <= 0) break;
                }
                return pageHits.ToArray();
            }
            if ((only != null && intent == Topic.None) ||
                (project && overview && intent is Topic.None or Topic.Goal))
                return Overview(maxChars, maxHits, only);
        }
        if (intent == Topic.None && known.Length == 0) return [];
        if (subjects == null && known.Length == 0 && topicWords.Count >= 2 &&
            ((intent & (Topic.Work | Topic.Profile | Metrics)) == 0 || topicWords.Count >= 4)) return [];

        var scores = new double[passages.Count];
        var direct = new byte[passages.Count];
        foreach (var term in known.Concat(all).Distinct(StringComparer.Ordinal))
        {
            var list = words[term];
            bool focus = topicWords.Contains(term);
            double idf = Math.Clamp(Math.Log(1 + (passages.Count + .5) / (list.Count + .5)), .8, 5);
            foreach (int value in list)
            {
                int id = value >> 5;
                int tf = value & 31;
                scores[id] += idf * (focus ? 1.35 : .7) * 2.1 * tf / (tf + .65 + passages[id].Text.Length / 220.0);
                if (focus) direct[id]++;
            }
        }
        var ranked = new List<Ranked>();
        bool english = !q.Any(Han) && q.Any(char.IsAsciiLetter);
        bool askIndividual = intent == Topic.Work && !span.ContainsAny(GroupQuery);
        for (int i = 0; i < passages.Count; i++)
        {
            var p = passages[i];
            if (!InScope(p) || (requested.Length > 0 && (p.Percentiles.Length == 0 || !p.Percentiles.Any(requested.Contains)))) continue;
            var matched = p.Tags & intent;
            if (matched == Topic.None && direct[i] == 0) continue;
            if (askIndividual && !p.FirstPerson && p.Folded.AsSpan().ContainsAny(Others)) continue;
            if ((intent & Metrics) != 0 && (matched & Metrics) == 0) continue;
            if (known.Length > 0 && direct[i] == 0 && (intent & (Topic.Work | Metrics | Topic.Profile)) == 0) continue;
            if (intent == Topic.None && direct[i] * 4 < Math.Min(topicWords.Count, 15)) continue;
            double score = scores[i] + p.Quality * .65 + Bonus(p, matched);
            if (english != p.Chinese) score += 2.5;
            if (matched != Topic.None) score += 10 + 2.5 * System.Numerics.BitOperations.PopCount((uint)matched);
            if (direct[i] != 0) score += 5.0 * direct[i] / known.Length;
            if (score > 0) ranked.Add(new(i, score));
        }
        if (ranked.Count == 0) return [];
        if (subjects != null)
        {
            // Prefer the named passage, then its source. A separate results
            // sheet may omit the subject already named in the design report.
            bool Specific(Ranked r) => passages[r.Id].Folded.AsSpan().ContainsAny(subjects.Terms);
            if (ranked.Any(Specific)) ranked.RemoveAll(r => !Specific(r));
            else if (ranked.Any(r => subjects.Documents.Contains(passages[r.Id].Doc)))
                ranked.RemoveAll(r => !subjects.Documents.Contains(passages[r.Id].Doc));
        }
        if ((intent & Metrics) != 0 && span.ContainsAny(Quantitative) && ranked.Any(r => passages[r.Id].Measured))
            ranked.RemoveAll(r => !passages[r.Id].Measured);
        var best = ranked.Max(x => x.Score);
        var ordered = ranked.Where(r => r.Score >= best * .40).DistinctBy(x => passages[x.Id].Folded)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Id).Take(Math.Clamp(maxHits, 96, 768)).ToList();
        var result = new List<Evidence>();
        var excerpts = new List<QuoteKey>();
        var used = new HashSet<int>();
        while (ordered.Count > 0 && maxChars > 0 && result.Count < maxHits)
        {
            int n = 0;
            if (used.Count > 0)
            {
                int other = ordered.FindIndex(row => !used.Contains(passages[row.Id].Doc));
                if (other >= 0 && ordered[other].Score >= ordered[0].Score * .84) n = other;
            }
            var p = passages[ordered[n].Id];
            ordered.RemoveAt(n);
            string text = Excerpt(p, maxChars, intent, known, requested);
            if (requested.Length > 0 && text.Length < p.Text.Length && !Percentiles(Fold(text)).Any(requested.Contains)) continue;
            if (text.Length == 0 || Repeated(text, excerpts)) continue;
            result.Add(new(files[p.Doc].Name, p.Location, text));
            used.Add(p.Doc);
            maxChars -= text.Length;
            if (maxChars < 12) break;
        }
        return result.ToArray();
    }

    private static string[] Percentiles(string text) => text.AsSpan().ContainsAny(PercentileHints)
        ? Percentile.Matches(text).Select(m => m.Groups["n"].Value).Distinct().ToArray() : [];

    // A named system is more specific than a generic performance question.
    // Do not require free-form paraphrases such as "订单查询的时延" to match.
    private Subject? NamedDocuments(string question)
    {
        var terms = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in NamedSystem.Matches(question))
        {
            string name = Generic.Replace(match.Groups["name"].Value, " ").Trim().Split(' ')[^1];
            if (name.Length < 2 || name is "当前" or "整个" or "这套" or "那套" or "本次" or "上个" or "业务" or "线上" or "线下" or "生产" or "测试" or "前端" or "后端" or "查询" or "毕业设计") continue;
            terms.UnionWith(Lexical(name));
        }
        if (terms.Count == 0) return null;
        var docs = new HashSet<int>();
        var hints = SearchValues.Create(terms.ToArray(), StringComparison.Ordinal);
        for (int i = 0; i < files.Length; i++)
            if (files[i].Stem.AsSpan().ContainsAny(hints)) docs.Add(i);
        foreach (string term in terms)
            if (words.TryGetValue(term, out var postings))
                foreach (int value in postings) docs.Add(passages[value >> 5].Doc);
        return new(docs, hints);
    }

    private static bool Mentions(string text, string name)
    {
        // Avoid treating "ai.md" as a reference in "training". Chinese text
        // can touch a filename directly without spaces on either side.
        for (int at = 0; (at = text.IndexOf(name, at, StringComparison.Ordinal)) >= 0; at++)
        {
            int end = at + name.Length;
            if (at > 0 && char.IsAsciiLetterOrDigit(name[0]) && char.IsAsciiLetterOrDigit(text[at - 1])) continue;
            if (end < text.Length && char.IsAsciiLetterOrDigit(name[^1]) && char.IsAsciiLetterOrDigit(text[end])) continue;
            return true;
        }
        return false;
    }

    private static HashSet<string> Lexical(string text)
    {
        var terms = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (pos, length) in Tokens(text)) terms.Add(text.Substring(pos, length));
        return terms;
    }

    private static string Excerpt(Passage p, int budget, Topic intent, string[] terms, string[]? requested = null)
    {
        string s = p.Text;
        if (s.Length <= budget) return s;
        int focus = -1;
        if (requested is { Length: > 0 })
            foreach (Match m in Percentile.Matches(s))
                if (requested.Contains(m.Groups["n"].Value)) { focus = m.Index; break; }
        if (focus < 0)
        {
            foreach (string term in terms)
            {
                focus = s.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (focus >= 0) break;
            }
        }
        if (focus < 0)
        {
            string lower = s.ToLowerInvariant();
            foreach (var cue in Cues)
                if ((intent & cue.Tag & p.Tags) != 0 && (focus = lower.AsSpan().IndexOfAny(cue.Body)) >= 0) break;
        }
        int begin = Math.Clamp(focus - budget / 4, 0, s.Length - budget);
        if (char.IsLowSurrogate(s[begin])) begin++;
        int end = Math.Min(s.Length, begin + budget);
        if (end < s.Length && char.IsLowSurrogate(s[end])) end--;
        return end > begin ? s[begin..end].Trim() : "";
    }

    private static bool Repeated(string text, List<QuoteKey> previous)
    {
        string folded = Fold(text);
        string clean = new(folded.Where(char.IsLetterOrDigit).ToArray());
        if (clean.Length == 0) return true;
        // Never fold away a conflicting numeric fact such as 1.20 vs 12.0,
        // +5% vs -5%, or even 1 / 23 vs 12 / 3.
        string figures = string.Join('|', Figure.Matches(folded).Select(m => m.Value.Replace(" ", "")));
        foreach (var (other, numbers) in previous)
        {
            if (figures != numbers) continue;
            if (other == clean) return true;
            var (a, b) = clean.Length <= other.Length ? (clean, other) : (other, clean);
            if (a.Length < 9) continue;
            if (b.Contains(a, StringComparison.Ordinal)) return true;
            if (a.Length * 1.3 < b.Length) continue;
            int overlap = 0, count = 0;
            for (int i = 0; i + 4 <= a.Length; i += 4)
            {
                count++;
                if (b.AsSpan().Contains(a.AsSpan(i, 4), StringComparison.Ordinal)) overlap++;
            }
            if (count >= 5 && overlap >= count * .85) return true;
        }
        previous.Add(new(clean, figures));
        return false;
    }
}
