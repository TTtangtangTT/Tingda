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
