using System.Text;
using System.Text.RegularExpressions;

namespace EchoDesk;

/// <summary>Flags unsupported numeric strings in personal and research answers.
/// This is a literal check against the actual excerpt, not fact verification.</summary>
internal sealed partial class CheckFigures
{
    private const string Placeholder = "〔数值待核对〕";
    private readonly HashSet<string> supplied;
    [GeneratedRegex(@"(?<![a-zA-Z0-9_])\d+(?:[,，]\d{3})*(?:[.．]\d+)?(?:[ \t]*(?:[%％‰]|个百分点|倍|万元|亿元|毫秒|分钟|小时|个月|周|天|月|日|年|岁|秒|人|次|家|元|万|亿|份|个|条|项|篇|例|米|ms\b|km\b|kg\b|GB\b|MB\b))?|(?:百分之|千分之)[零〇一二三四五六七八九十百点]+|[二三四五六七八九十百千][零〇一二三四五六七八九十百千点]*(?:年|个月|倍|万元|人|次|天)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Numeric();

    public static bool Applies(Options config, string question) =>
        config.Scene == Scene.Defence || Questions.IsIntroduction(question) ||
        Regex.IsMatch(question, "论文|简历|你.{0,10}(经验|负责|项目|成绩|工作|学历|实习|贡献|经历|参加|担任|绩效|收益|业绩|成果|实验|研究|提升了|指标)|你的.{0,10}(毕业|学位|年限)|个人业绩|之前的公司|自我介绍") ||
        (config.Project != null && config.Scene == Scene.Interview && Regex.IsMatch(question, "绩效|年限|任职|薪资|贡献|项目成果|工作了多久|提升了多少|降了多少|用了多久"));
    private static string Canonical(string value) =>
        value.Normalize(NormalizationForm.FormKC).Replace(",", "").Replace(" ", "").Replace("\t", "").ToLowerInvariant();
    internal CheckFigures(string excerpt) => supplied = Numeric().Matches(excerpt).Select(m => Canonical(m.Value)).ToHashSet();

    // A published benchmark is never a substitute for this project's own
    // measurement. Check before invoking either model, including on follow-ups.
    internal static string? MissingProjectResult(string question,string facts)
    {
        if(!Regex.IsMatch(question,@"项目|本次|实验|论文|你们?|实测|实际|最终|最后|我们的|测试集|验证集|这次") ||
           !Regex.IsMatch(question,@"多少|多高|多大|几个点|到几|几帧|具体数值|实际数值") ||
           Regex.IsMatch(question,@"怎么计算|如何计算|如何定义|举个例子|假如|假设|如果|通常|一般能|预期|设定|多少合适"))return null;
        var metric=Regex.Match(question,@"准确率|正确率|精确率|精度|召回率|查全率|查准率|识别率|误检率|漏检率|检测率|mAP(?:@?0?[.]?5(?:[0]|:0?[.]?95)?)?|F1(?:分数|得分|值)?|IoU|帧率|FPS|每秒帧数|accuracy|recall|precision",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        if(!metric.Success)return null;
        string names=metric.Value.ToLowerInvariant() switch {
            "准确率" or "正确率" or "accuracy"=>"准确率|正确率|accuracy",
            "精确率" or "查准率" or "precision"=>"精确率|查准率|precision",
            "召回率" or "查全率" or "recall"=>"召回率|查全率|recall",
            "帧率" or "fps" or "每秒帧数"=>"帧率|fps|每秒帧数|帧/秒",
            var s when s.StartsWith("f1")=>"F1",
            _=>Regex.Escape(metric.Value)
        };
        // Associate a result with the named metric. A sample count, a model
        // version, or an adjacent recall value is not evidence of accuracy.
        const string value=@"(?:\d+(?:[.．]\d+)?(?:\s*[%％])?(?![\d.．A-Za-z张个次份年月日])|百分之[零〇一二三四五六七八九十点]+)";
        string measured=@"(?:"+names+@")(?![\d@A-Za-z])(?:\s|[=:：为约达至有~≈，,|]|实测|测得|最终|平均|达到|可达|结果|分别|大约|提高|提升|稳定在|在|是|最高|最低|超过|等于){0,14}"+value;
        string before=@"(?:\d+(?:[.．]\d+)?\s*[%％]|百分之[零〇一二三四五六七八九十点]+)\s*的\s*(?:"+names+@")(?![\d@A-Za-z])";
        if(names.StartsWith("帧率"))before=@"\d+(?:[.．]\d+)?\s*(?:fps|帧/秒|帧每秒)";
        foreach(string line in Regex.Split(facts,@"[。！？；;，,\r\n]+"))
        {
            if(Regex.IsMatch(line,"计划|目标为|预期|争取|假设|尚未|暂未|未提供|基准示例|未记录|没有记录|未测|未验证"))continue;
            if(Regex.IsMatch(line,measured+"|"+before,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return null;
        }
        return $"当前资料中没有查到项目的实测{metric.Value}，需要核对评估记录后再给出具体数值。";
    }

    // For an open technical question, keep standards, codes and complexity
    // expressions. Only intervene on a claimed measurement with no support.
    private static readonly Regex Reported = new(
        @"实测|实际测试|测试(?:中|后|发现|表明|结果|显示)|压测|实验(?:中|结果|表明|显示)|上线后|投产后|我们(?:曾|的项目|团队)|我(?:曾经|之前|在项目中)|(?:we |our )(?:measured|tested|achieved|experiment|benchmark)|in production",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    private static readonly Regex Clause = new(@"[^。！？；\n\r]+[。！？；]?",RegexOptions.CultureInvariant);
    internal string GuardMeasurements(string text,out bool missing)
    {
        bool masked=false;
        string output=Clause.Replace(text,m=>
        {
            if(!Reported.IsMatch(m.Value)) return m.Value;
            Display(m.Value,out bool unsupported);
            if(!unsupported) return m.Value;
            masked=true;
            return "具体效果需要用实测数据核对。";
        });
        missing=masked;
        return output;
    }

    internal string Display(string text, out bool missing)
    {
        bool flagged = false;
        var visible = Numeric().Replace(text, m =>
        {
            var number = Canonical(m.Value);
            if (supplied.Contains(number)) return m.Value;
            int end = m.Index + m.Length;
            // Preserve ordered-list markers such as "2. ...".
            if (number.Length == 1 && end < text.Length && text[end] is '.' or '、' or ')' or '）'
                && (m.Index == 0 || text[m.Index-1] is '\n' or '（' or '(')) return m.Value;
            flagged = true;
            return Placeholder;
        });
        missing = flagged;
        return visible;
    }
}
