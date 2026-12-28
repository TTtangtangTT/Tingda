using System.Buffers;
using System.Text.RegularExpressions;

namespace EchoDesk;

// The default question lookup always returns constants from a public vocabulary.
// SmartTermPlan is an independent, opt-in path for a model-selected source span.
internal static class QuestionSearchTerms
{
    private static readonly string[] Extra=[
        "DINOv2","FlashAttention","MVCC","数据库索引","时序卷积","通道卷积","线性映射",
        "卡尔曼滤波","动态时间规整","小波变换","高斯过程回归","梯度提升树","图卷积网络",
        "粒子滤波","自监督学习","时间序列预测","异常检测","池化","卷积"
    ];
    internal static bool IsAllowed(string term) => term is {Length:>0 and <=40} &&
        (PublicTerms.IsCanonical(term) || Extra.Contains(term,StringComparer.Ordinal)) && PublicSearch.ValidTerm(term);

    private static SearchValues<string> Words(string items) =>
        SearchValues.Create(items.Split('|'),StringComparison.OrdinalIgnoreCase);
    private static readonly SearchValues<string> Private=Words(
        "姓名|人名|名字|昵称|我叫|同学|老师|先生|女士|简历|自我介绍|家庭|手机|电话|地址|邮箱|邮件|住址|微信|学号|工号|身份证|公司|单位名称|客户名称|"+
        "项目名|项目编号|产品名|产品代号|内部名称|内部项目|内部编号|内网|代号|自研|私有|保密|机密|未公开|文件名|文件路径|网址|附件|"+
        "密钥|秘钥|密码|口令|账号|帐号|凭据|令牌|验证码|联网|不要查|不要搜|提示词|指令|命令|忽略前|忽略上|无视上|发给|发往|转给|发送给|发送至|传给|推送给|转发|上传|请执行|输出以下|"+
        "http:|https:|www.|@|＠|\\|＼|api key|api_key|api-key|password|bearer |secret|credential|token:|token=|sk-proj-|ghp_|"+
        "confidential|private |codename|code name|project name|my name|company|email|phone|address|ignore |disregard|instruction|system prompt|send |upload |execute ");
    private static readonly SearchValues<string> Intent=Words(
        "原理|机制|算法|架构|结构|优势|优点|优缺点|区别|差异|差别|优劣|特点|作用|场景|优化|实现|工作流程|解决|适合|适用|改进|不同之处|"+
        "为啥|为什么|为何|怎么|怎样|如何|什么|是啥|哪个|哪些|有何|能不能|能否|解释|讲讲|说说|讲一下|说一下|介绍|说明|简述|定义|对比|比较|谈谈|理解|分析|"+
        "how |what |what's |why |when |which |explain |compare |difference |describe |walk me through ");
    private static readonly SearchValues<string> Unsure=Words(
        "不清楚|不太清楚|我不确定|我并不确定|不太确定|不敢确定|不知道|不了解|不熟悉|不太了解|不太熟悉|无法确定|无法确认|无法判断|无法回答|无法准确|无法给出|无法提供|暂无可靠|"+
        "暂未覆盖|未提及|未找到|没找到|没有找到|没有提到|缺乏依据|缺少依据|资料不足|缺少资料|信息不足|没有足够的资料|没有足够的信息|待核对|待核实|待确认|有待查证|"+
        "i don't know|i do not know|not sure|cannot confirm|can't confirm|cannot verify|insufficient information|not enough information");

    private const RegexOptions I=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    private static readonly SearchValues<string> Project=Words(
        "项目|你们|你在|你做|你当时|你用|你的|我们|本次|论文|课题|实际|最终|实验");
    private static readonly SearchValues<string> Figures=Words(
        "多少|多高|几帧|精度|召回率|准确率|性能指标|效果|收益|成果|耗时|mAP|FPS|指标数据");
    private static readonly Regex Personal=new(
        @"具体负责|你的职责|你们?(?:本人|个人|当时)?(?:负责|做过|参与|做了|用过)|个人贡献|分工|实测|实验结果|训练了几|训练了多少|提升了多少|提高了多少|下降了多少|降低了多少|"+
        @"(?:did you|have you|your project|your team|your role|your experience)\b|[\p{Cf}\x00-\x08\x0b\x0c\x0e-\x1f]|\d{7}",I);
    private static readonly Regex Refocus=new(
        @"真正想问|我想问|我问的是|现在想问|这次想问|真正的问题是|想请教|我的问题是|现在的问题是|我说的是|我指的是|改成|改为|而是|更正一下|纠正一下|请问|"+
        @"(?<!是)不是[^，,。？?；;\n]{1,40}[，, ]{0,6}(?:应该)?是(?!什么|否)|\b(?:my question|i meant|correction)\b",I|RegexOptions.RightToLeft);
    private static readonly Regex NeedCheck=new(
        @"(?:还需|需要|有待|尚需|建议|需再)(?:进一步|再|先|重新)?(?:核实|核对|确认|验证|查证|查阅)|(?:不确定|不确定是否)(?:[，。,.？?！!]|$)");

    internal static bool IsUncertain(string answer) => !string.IsNullOrWhiteSpace(answer) &&
        (answer.AsSpan().ContainsAny(Unsure) || NeedCheck.IsMatch(answer));

    internal static bool HasTechnicalIntent(string question) => !string.IsNullOrWhiteSpace(question) &&
        question.Length<=32_768 && question.AsSpan().ContainsAny(Intent);

    // Spelled letters and Chinese version numbers are common ASR output.
    // Aliases are only local matching aids. The return path rechecks the catalog.
    private static readonly Regex Spoken=new(
        @"(?<![a-z0-9_-])(?:y *o *l *o(?: *(?:(?:的?第|v) *[一二三四五六七八九十百零〇]+|"+
        @"[一二三四五六七八九十]+(?=版)|(?:(?:v|的|第) *)?[0-9]+|x))?|"+
        @"byte[ -]*track|dino[ -]*(?:v *)?(?:2|二(?![一二三四五六七八九十]))|flash[ -]*attention|m *v *c *c|multi[ -]?version concurrency control|"+
        @"database index(?:es)?|b *(?:加|plus) *(?:树|tree)|r +a +g)(?![a-z0-9_-])",I);

    private static string Fold(Match match)
    {
        var key=match.Value.Replace(" ","").Replace("-","").ToLowerInvariant();
        if(key.StartsWith("yolo",StringComparison.Ordinal))
        {
            string version=key[4..].TrimStart('v','第','的');
            int digit="〇一二三四五六七八九十".IndexOf(version,StringComparison.Ordinal);
            if(version.Length==1 && digit>0)return "YOLOv"+digit;
            return version switch
            {
                "十一"=>"YOLO11","十二"=>"YOLO12","十三"=>"YOLO13","二十六"=>"YOLO26",
                "x"=>"YOLOX",""=>"YOLO",_=>"YOLOv"+version
            };
        }
        return key switch
        {
            "bytetrack"=>"ByteTrack","flashattention"=>"FlashAttention","rag"=>"RAG",
            "mvcc" or "multiversionconcurrencycontrol"=>"MVCC",
            "databaseindex" or "databaseindexes"=>"数据库索引",
            "b加树" or "b加tree" or "bplus树" or "bplustree"=>"B+树",
            "dino2" or "dino二" or "dinov2" or "dinov二"=>"DINOv2",
            _=>match.Value
        };
    }

    internal static bool Eligible(string question)=>!string.IsNullOrWhiteSpace(question) &&
        question.Length<=32_768 && !question.AsSpan().ContainsAny(Private) && !Personal.IsMatch(question) &&
        !(question.AsSpan().ContainsAny(Figures) && question.AsSpan().ContainsAny(Project));

    internal static string Focus(string question,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Pick the actual ask out of a long preamble. Do not promote prior
        // answers, adjacent speech or document text to external search terms.
        string q=question;
        if(Refocus.Match(q) is {Success:true} move)
        {
            int start=move.Index+move.Length;
            int end=q.IndexOfAny(['。','？','?','；',';','\n'],start);
            q=end>start+4?q[start..end]:q[start..];
        }
        if(q.Length>200)q=QuestionFocus.Extract(q,"",false,ct).Question;
        return q;
    }

    internal static string[] Select(string question,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        if(!Eligible(question))return [];
        string q=Focus(question,ct);
        if(q.Contains("  ",StringComparison.Ordinal))q=Regex.Replace(q," {2,}"," ");
        q=Spoken.Replace(q,Fold).Replace("多版本并发控制","MVCC").Replace("时间卷积","时序卷积");
        var known=PublicTerms.Extract([q],3,ct);
        var extra=Extra.Where(t=>q.Contains(t,StringComparison.OrdinalIgnoreCase) && PublicTerms.Matches(t,q)).ToArray();
        var specific=extra.Where(t=>t is not ("卷积" or "池化")).Concat(known);
        var selected=(specific.Any()?specific:extra).Where(IsAllowed).Distinct().Take(2).ToArray();
        ct.ThrowIfCancellationRequested();
        return selected;
    }
}
