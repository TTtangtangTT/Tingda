using System.Text;
using System.Text.RegularExpressions;

namespace EchoDesk;

// The live answer gets a smaller copy. Keep the original speech, the material
// submitted for analysis and the complete list of questions available to the UI.
internal static class LiveFocus
{
    // Input is already bounded by QuestionFocus. Keep repeated alternatives
    // finite and use the interpreter to avoid compiling a matcher on first speech.
    private static Regex Rule(string pattern)=>new(pattern,RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    private static readonly Regex Revision=Rule(
        @"更正|纠正|改口|说错|准确地说|改成|改为|换成|应当是|而是|最终|以.{1,15}为准|\b(?:correction|actually|i meant|changed to|instead of)\b");
    private static readonly Regex NextCorrection=Rule(
        @"(?:更正|纠正|说错|改口)(?:了|一下)?[，,。！!：:]?$|\b(?:correction|i meant)[:.!]?$");
    private static readonly Regex Requirement=Rule(
        @"必须|务必|禁止|并非|未曾|不(?:能|可|得|许|准|允许|要|超过|低于|少于|高于|使用|依赖|支持|接入|改变|再|是)|无(?:法|需|权)|没有|未(?:能|安装|启用)|只(?:能|有|用|允许|限|让)|至少|至多|最多|最低|最少|上限|下限|限制|要求|前提|条件|预算|唯一|[≤≥<>]|\b(?:no|not|must|without|cannot|only|never|budget|limit|at least|at most|required|[a-z]{1,8}n['’]t)\b");
    private static readonly Regex Premise=Rule(
        @"如果|假设|场景|目前|现在|当前|环境|部署在|运行在|应用于|面向|系统|用户|现有|我(?:们)?(?:负责|用|打算)|有时|采用|使用|需要|计划|原因|目标|补充|意味着|出现|导致|发生|重复|不足|问题是|\b(?:assume|given|suppose|running|using|use|database|server|environment|need|goal|requires?)\b");
    private static readonly Regex Number=Rule(
        @"\d|[一二两三四五六七八九十百千万](?:毫秒|秒|分钟|小时|天|帧|次|台|张|万元|倍|条|个)");
    private static readonly Regex Ordinal=Rule(
        @"^(?:第\s*[\d〇零一二两三四五六七八九十百千]+\s*[个次组轮条批段页家]|[0-9]+[、.]\s+)");
    private static readonly Regex Word=Rule(@"[a-z][a-z0-9_#+.\-]*|[\u3400-\u9fff]+");
    private static readonly Regex Dependent=Rule(@"这种|这个|这样的|它|上述|前面|那样|其中|这里|\b(?:it|this|that|them|these)\b");
    private sealed record Part(int Position,string Text,bool Required);

    internal static QuestionFocus Compact(QuestionFocus focus,bool remote)
    {
        if(!focus.Long || focus.Context.Length<=64 || string.IsNullOrWhiteSpace(focus.Context))return focus;
        var topic=Terms(focus.Question);
        var candidates=new List<(Part Part,string Key,int Weight,bool Protected)>();
        // Group list variants, but never collapse different quantities,
        // corrections or identifiers, even when the wording is identical.
        foreach(var part in Split(focus.Context))
        {
            if(!part.Required && focus.Question.Contains(part.Text,StringComparison.Ordinal))continue;
            var text=Ordinal.Replace(part.Text,"");
            if(text.Length<6)text=part.Text;
            bool keep=part.Required || Revision.IsMatch(text) || Requirement.IsMatch(text) ||
                Number.IsMatch(text) || Identifier(text);
            int weight=keep?0:2*Math.Min(Terms(text).Count(topic.Contains),4)+
                (Premise.IsMatch(text) && !text.Contains("背景")?3:0);
            candidates.Add((part,keep?part.Text:text,weight,keep));
        }

        bool direct=candidates.Any(c=>c.Protected || c.Weight>=6) && !Dependent.IsMatch(focus.Question);
        int target=Math.Max(remote?195:100,(remote?540:235)-focus.Question.Length);
        var selected=new List<Part>();
        int size=0;
        foreach(var group in candidates.OrderByDescending(x=>x.Protected).ThenByDescending(x=>x.Weight)
            .ThenByDescending(x=>x.Part.Position).GroupBy(x=>x.Key,StringComparer.Ordinal))
        {
            var item=group.First();
            var part=item.Part;
            // A sequence of otherwise identical numbered introductions can
            // be discarded. A unique event need not share words with the ask.
            if(direct && !item.Protected && item.Weight==0 && part.Text!=item.Key && group.Skip(1).Any())continue;
            int cost=part.Text.Length+(selected.Count==0?0:1);
            if(!item.Protected && size+cost>target && selected.Count>0)continue;
            selected.Add(part);
            size+=cost;
        }
        var compact=string.Join("\n",selected.OrderBy(x=>x.Position).Select(x=>x.Text));
        return compact.Length<focus.Context.Length?focus with {Context=compact}:focus;
    }

    private static HashSet<string> Terms(string text)
    {
        var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(Match token in Word.Matches(text))
        {
            var word=token.Value;
            if(char.IsAsciiLetter(word[0]))
            {
                if(word.Length>=3)set.Add(word.TrimEnd('.'));
            }
            else for(int i=1;i<word.Length;i++)set.Add(word.Substring(i-1,2));
        }
        return set;
    }

    private static bool Identifier(string text)
    {
        bool cjk=text.Any(c=>c is >= '\u3400' and <= '\u9fff');
        foreach(Match m in Word.Matches(text))
        {
            string word=m.Value.TrimEnd('.');
            if(word.Length<2 || !char.IsAsciiLetter(word[0]))continue;
            if(cjk || word.Skip(1).Any(c=>!char.IsAsciiLetterLower(c)))return true;
        }
        return false;
    }

    private static IEnumerable<Part> Split(string text)
    {
        int position=0;
        bool nextRequired=false;
        var lines=text.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        for(int j=0;j<lines.Length;j++)
        {
            var raw=lines[j];
            // ApplyReview places a one-line interpretation immediately before
            // the source question. Both can contain information the other omits.
            if(raw.StartsWith("原问题片段：",StringComparison.Ordinal) ||
                j+1<lines.Length && lines[j+1].StartsWith("原问题片段：",StringComparison.Ordinal))
            {
                yield return new(position++,raw,true);
                nextRequired=false;
                continue;
            }
            int start=0;
            for(int i=0;i<raw.Length;i++)
            {
                if(i<raw.Length-1 && raw[i] is not ('。' or '？' or '?' or '！' or '!' or '；' or ';' or '…') &&
                    !(raw[i]=='.' && (char.IsWhiteSpace(raw[i+1]) || raw[i+1] is >= '\u3400' and <= '\u9fff')))continue;
                string line=raw[start..(i+1)].Trim().Trim('…').Trim();
                start=i+1;
                if(line.Length==0)continue;
                line=RemoveEcho(line);
                yield return new(position++,line,nextRequired);
                nextRequired=NextCorrection.IsMatch(line);
            }
        }
    }

    // Repeated speech without punctuation often arrives as a single span.
    // Only fold three or more exact runs of ordinary Chinese speech, never
    // digits, punctuation, model names, technical identifiers or short words.
    private static string RemoveEcho(string text)
    {
        if(text.Length<18)return text;
        var output=new StringBuilder();
        int start=0;
        for(int i=0;i+18<=text.Length;i++)
        {
            if(text[i] is <'\u3400' or >'\u9fff')continue;
            for(int n=6;n<=48 && i+3*n<=text.Length;n++)
            {
                var first=text.AsSpan(i,n);
                if(!first.SequenceEqual(text.AsSpan(i+n,n)) || !first.SequenceEqual(text.AsSpan(i+n+n,n)) ||
                    first.ContainsAnyExceptInRange('\u3400','\u9fff'))continue;
                int end=i+3*n;
                while(end+n<=text.Length && first.SequenceEqual(text.AsSpan(end,n)))end+=n;
                output.Append(text,start,i+n-start);
                start=end;
                i=end-1;
                break;
            }
        }
        return start==0?text:output.Append(text,start,text.Length-start).ToString();
    }
}
