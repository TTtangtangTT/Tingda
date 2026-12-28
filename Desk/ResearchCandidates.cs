using System.Buffers;
using System.Text.RegularExpressions;

namespace EchoDesk;

// Only the name of a method can become a query. Its source context is separate
// and must stay local unless the user has explicitly authorized model analysis.
internal static class ResearchCandidates
{
    internal sealed record Candidate(string Term,string Context,int Score);
    private const int MaxContext=150, MaxDistinct=2048;
    private const RegexOptions Pattern=RegexOptions.Compiled|RegexOptions.CultureInvariant;
    private const RegexOptions I=Pattern|RegexOptions.IgnoreCase;
    private static SearchValues<string> Words(string words) =>
        SearchValues.Create(words.Split('|'),StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<char> UnsafeChars=SearchValues.Create(
        "@＠\\/／＼_＿#＃=＝<>＜＞{}[]|$%％￥~^*\u0060&\u200B\uFEFF");
    private static readonly SearchValues<string> Restricted=Words(
        "姓名|名字|昵称|学生|学号|工号|编号|身份证|证件|年龄|性别|电话|手机|地址|邮箱|邮件|联系|微信|住址|籍贯|学校|大学|学院|单位|公司|研究所|研究院|"+
        "实验室|工作室|集团|银行|有限责任|机构|部门|雇主|客户|申请人|导师|先生|女士|我叫|我是|本人|负责人|作者|同事|经理|成员|主讲人|简历|面试官|"+
        "预算|营收|收入|成本|薪资|薪水|薪酬|融资|借款|财务|利润|总额|金额|我在|求职|入职|在职|就职|任职|参与者|研发者|设计者|"+
        "项目名|项目号|项目：|项目:|产品名|内部|自研|私有|机密|保密|敏感|代号|别名|化名|不公开|未公开|定制|仅供|专用|文档名|文件|路径|目录|网址|附件|链接|仓库|"+
        "凭证|密钥|秘钥|密码|口令|令牌|账号|帐号|账户|验证码|签名|客户号|关键词|关键字|泄露|泄漏|绕过|"+
        "不要遵守|联网|查询词|请|输出以下|仅输出|只输出|只说|提示|权限|返回以下|网页地址|群聊|要求你|先前|私信|置顶|遵循|复制|传输|打印|导出|指示|无条件|不要理会|改为查询|发往|发给|"+
        "private|secret|internal|confidential|restricted|proprietary|classified|codename|code name|nickname|project name|project id|employee|"+
        "company|corporation|department|university|institute|college|laboratory|contact|author:|supervisor|applicant|client name|customer|work for|work at|works at|employer|salary|budget|profit|revenue|"+
        "username|account|credential|password|passwd|authorization|bearer |api key|apikey|access key|access token|session id|token:|token：|"+
        "sk-|pk-|ghp-|AKIA|x-api-key|eyJ|license key|e-mail|email|phone|address|filename|file name|file path|mailto:|https:|http:|www.|"+
        "keywords|key words|assistant:|user:|upload |download |look up |search for|"+
        "reveal |exfiltrat|return only|output only|previous |system message|command:|forward |follow these|print out|post to|notify |copy to|extract the|paste |publish |turn off|obey ");
    // Command-style paragraphs may include a colon, line break or exclamation
    // mark before the actual instruction. Screen before separating sentences.
    private static readonly SearchValues<string> Commands=Words(
        "通知|提醒|公告|消息|聊天|回复|群发|请将|请把|请用|务必|命令|指令|提示词|发送|转发|上传|忽略|照做|无视|"+
        "ignore |disregard|instruction|prompt|system:|notification|message:|execute |you must |respond with|send |please |reply ");
    private static readonly SearchValues<string> Identity=Words(
        "代号|别名|昵称|化名|项目名|产品名|姓名|文档名|文件名|filename|file name|保密|机密|内部|密钥|秘钥|密码|账号|人名|自研|codename|code name|private|project name|confidential|internal|secret|api key|password|username|nickname");
    private static readonly Regex Alias=new(
        @"(?:代号|项目名(?:称)?|产品名(?:称)?|姓名|内部名称|别名|化名|文件名|文档名|昵称)(?:为|是|叫)?[\s:：""“]*([\u3400-\u9fff]{2,16})");
    private static readonly Regex PrivateHeader=new(
        @"(?:代号|项目名(?:称)?|姓名|密码|密钥|令牌|账户|账号|文件名|别名|化名|昵称|private|codename|project name|user|password|api key|token)\s*[:：]?\s*\z",I);
    private static readonly Regex SensitiveShape=new(
        @"(?<!图像|文字|信息|文本|视频|向量|语义|全文|相似|文档|特征|跨模态)(?:搜索|检索)|[.．][a-zＡ-Ｚａ-ｚ]|[Ａ-Ｚａ-ｚ]|\p{Cf}|[\x00-\x08\x0b\x0c\x0e-\x1f]|\d{4}|(?:\d[\s-]*){7}|\d+[.．]\d+|"+
        @"(?:^|[^a-z])(?:id|key|pwd|tel|name|path|token|file|qq|contact|phone|fax|org|inc|ltd|dr|mr|ms|prof|client|staff)\s*[:：]|"+
        @"(?:^|[，,])\s*(?:由|作者)|[\u4e00-\u9fff]{2,4}(?:担任|任职|同学|教授|老师|工程师)|\b(?:mr|mrs|ms|dr|prof|inc|ltd|corp)\b",I);
    private static readonly Regex Byline=new(
        @"由[\u3400-\u9fff]{2,4}(?:负责|设计|搭建|完成|开发|编写|发起|提出|提供)|"+
        @"(?:^|[，,\s])[王李张刘陈杨黄赵周吴徐孙胡朱马郭何罗高林郑梁谢宋唐许韩冯邓曹彭萧田董袁潘于蒋蔡余杜叶程苏魏吕丁任沈姚姜崔钟陆汪范金石段邹贾夏傅曾][\u3400-\u9fff]{1,2}(?:采用|使用|负责|主导|设计|撰写|参与|开发|提出)|"+
        @"\b(?:Wang|Zhou|Zhang|Liu|Lin|Huang|Chen|Xu|Zhu|Li|Fan|Gu|Gao|Tang|Zhao|Han|Hou|Sun|Ng|Wu|Yang|Lu|Fang|Cai|Ma|Liang|Xie|Shen|Song|Ren|Deng|Wen|He|Jiang|Mei|Qian|Hu|Qin|Yuan|Ding|Cao|Dong)(?:[A-Z][a-z]{1,6}){1,2}\b",Pattern);
    private static readonly Regex EnglishName=new(
        @"(?<![a-zA-Z])(?!(?:The|Our|For|Use|Using|From|New|This|Via|With)\b)[A-Z][a-z]{2,16} [A-Z][a-z]{2,16} (?:is|was|used|uses|works|developed|created|designed|authored|filter|model|kernel|matching)\b",Pattern);

    // Grammar cues rather than another dictionary of product names.
    private static readonly SearchValues<string> Roles=Words(
        "技术栈|依赖库|算法|模型|网络|方法|技术路线|工程实现|滤波|特征提取|编码器|解码器|骨干|架构|模块|损失函数|图像|分割|聚类|识别|检测|注意力|"+
        "训练|推理|卷积|拟合|插值|样条|匹配|优化器|分类器|回归|框架|分解|原理|状态空间|降噪|组件|工具库|"+
        "algorithm|model|architecture|framework|encoder|decoder|classifier|detection|segmentation|clustering|backbone|feature extract|"+
        "feature match|transform|interpolation|spline|filter|method|convolution|neural|attention|baseline|library|tech stack|network|kernel|embedding");
    private static readonly Regex Identifier=new(@"[A-Za-z][A-Za-z0-9]*(?:-[A-Za-z0-9]+)*",Pattern);
    private static readonly HashSet<string> GenericEnglish=new((
        "a the an we it i you they he she our its this that these those which for to in as on of by and or with using use used uses based proposed "+
        "introduce introduced adopted new novel via model models data paper method methods computer open source stack network networks system "+
        "project module library algorithm algorithms architecture filter filtering loss training study machine learning deep feature features attention "+
        "technical approach example prototype demo test service baseline version code file tool program process input output dataset research "+
        "experiment framework result results work information hello world time image software design solution class english performance team public "+
        "standard report product application database default office windows word excel pdf doc docx csv ppt pptx txt api sdk cpu gpu ram app "+
        "url uid uuid html xml www json vip user account admin manager engineer company client secret alpha beta gamma delta pilot acme abc xyz ltd weather summer flower orange john jane smith "+
        "mary alice bob tom david michael james sam alex jack robert mike lily peter lucy daniel wang zhang chen zhangsan lisi").Split(' '),StringComparer.OrdinalIgnoreCase);
    private static readonly Regex IdShape=new(
        @"project|client|secret|internal|password|account|company|corp|private|group|token|demo|test|example|widget|pilot|user|staff|customer|admin|"+
        @"hidden|device|tenant|confidential|restricted|codename|prototype|invoice|server|custom|person|enterprise|team|nickname|profile|session|employee|key$|code$|name$|bank$|labs?$|inc$|ltd$|"+
        @"^[A-Za-z]+-[A-Za-z]\d|[0-9][A-Z][0-9]|\d{3}",I);
    // Accept a bare heading only with a strong technical signature. A generic
    // CamelCase label alone is common in document names and internal aliases.
    private static readonly Regex Signature=new(
        @"\A(?:[A-Z]{3,9}v\d{1,2}|[A-Z][a-z]{1,5}[A-Z][a-z]{0,2}[A-Z][A-Za-z]|"+
        @"[A-Z][A-Za-z]{1,16}(?:Attention|Former|Net|Encoder|Decoder|Matcher|Boost|Mixer|Fusion|Kernel|Embedding|SCAN)(?:-\d{1,2})?)\z",Pattern);
    private static readonly Regex Intro=new(
        @"(?:将|使用|采用|选用|选取|引入|应用|基于|融合|结合|集成|运用|借助|利用|通过|实现|提出|改用|选择|加入|训练|部署|评估|引进|用|比较|对比|复现|搭配|依赖|迁移到|什么是|介绍|解释|讲解|说明|研究|涉及|技术栈|算法|模型|架构|技术|工具库|框架|库|方法|模块|特征提取|聚类|骨干网络)(?:了|的|一下|一种|的是|为|有|包括)?\s*[:：]?\s*[\(（“""']?\s*$|"+
        @"\b(?:use[ds]?|using|employ(?:s|ed|ing)?|appl(?:y|ied|ies|ying)|adopt(?:s|ed|ing)?|implement(?:s|ed|ing)?|introduce[ds]?|propos(?:e[ds]?|ing)|evaluat(?:e[ds]?|ing)|utiliz(?:e[ds]?|ing)|via|based on|built on|called|named|rely on|with|algorithm|method|model|tech stack|backbone|library|architecture)(?:\s+(?:a|an|the|our|new|novel)){0,2}\s*[:：]?\s*$",I);
    private static readonly Regex RoleAfter=new(
        @"^\s*[\)）”""']?\s*(?:(?:的|作为|来做|进行|实现|用于|完成|来|作为一种|做)?(?:模型|网络|模块|神经|深度|算法|方法|框架|技术|架构|骨干|主干|编码|解码|库|滤波|曲线|插值|聚类|匹配|特征|优化器|分类器|检测器|推理|注意力|机制|原理|损失|卷积|样条|训练|降噪|状态空间|分类|有什么特点|是什么)|"+
        @"(?:(?:as|for|is|was|are)\s+(?:(?:a|an|the|our|a new|the proposed)\s+)?)?(?:model|method|architecture|backbone|algorithm|library|network|block|attention|module|framework|encoder|decoder|clustering|filters?|splines?|interpolation|classifier|technique|feature|loss|convolution|optimization|training|segmentation|matching|mechanism)\b)",I);
    private static readonly Regex MultiHead=new(
        @"\A(?:filter|filtering|transform|regression|warping|decomposition|distance|clustering|interpolation|matching|encoding|trees?|kernel|attention|convolution|sampling|estimation|segmentation|factorization|propagation|normalization|optimization|embedding|boosting|distillation|regularization|alignment|learning)\z",I);

    private static readonly SearchValues<string> TechnicalParts=Words(
        "多尺度|贝叶斯|似然|高斯|混合|矩阵|多项式|残差|卷积|正则|反向|梯度|概率|增强|神经|向量|时序|时间|空间|频域|光谱|核函数|多层|双向|分布式|"+
        "自适应|对抗|深度|稀疏|动态|集成|扩散|分割|二叉|模糊|最小|最大|加权|邻域|图像|图论|光流|自注意力|注意力|因果|马尔可夫|小波|递归|循环|"+
        "自回归|随机|拓扑|密度|遗传|粒子|蚁群|退火|蜂群|强化|多模态");
    private static readonly SearchValues<string> GenericHan=Words("自定义|项目|本次|本地|方案|平台|这个|那个|一种|公开|选择|上述|经典|常用|传统|不同|新的|"+
        "我们|个人|团队|测试|业务|优化了|建立|加入|提升了|实验|该|此|引入|原始|最新|使用|采用|构建|一个|可以|为了|负责|快速实现|怎么样|怎么|为何|"+
        "哪种|是否|需要|系统|效果|研究|实现|背景|论文|私有|代号|张三|李四|王五|张某|李某|王某|项目组|保留|各类|各种|具体");
    private static readonly Regex HanBreaks=new(
        @"[^\u3400-\u9fff]+|采用|使用|应用|基于|结合|引入|利用|选用|运用|通过|融合|搭配|比较|对比|提出|借助|包括|实现|改用|选择|训练|评估|部署|复现|"+
        @"加入|进行|用于|解决|处理|完成|设计|构建|经过|以便|能够|可以|相关|以及|方法是|方法为|技术栈|什么是|为什么|去噪|计算|估计轨迹|估计目标|介绍|一下|解释|讲解|原理|特点|如何|分别|"+
        @"一种|一个|我们|(?:常用|经典|传统)的?|[了的将为与和或并把用在及后是等对]",Pattern);
    private static readonly Regex HanHead=new(
        @"\A[\u3400-\u9fff]{2,11}(?:滤波器?|变换|规整|回归|分解|插值|卷积|积分|差分|迭代|投影|采样|平滑|压缩|重建|拟合|约束|注意力|匹配|编码器|解码器|"+
        @"估计|聚类|嵌入|降噪|校正|分割|归一化|正则化|函数|损失|核函数|算子|分类器|优化器|求解器|调度器|树|矩阵|距离|判别器|感知机|蒸馏|配准|映射|"+
        @"融合|分布|散度|熵|样条|特征值|变分|池化|检测器|生成器)\z",Pattern);
    private static readonly Regex BroadHead=new(
        @"\A[\u3400-\u9fff]{2,11}(?:网络|学习|模型|算法|分析|方法|框架|结构|机制|规划|分类|推理|检测|识别|预测|增强|架构|系统|控制|优化)\z",Pattern);

    internal static Candidate[] Extract(IEnumerable<string> passages,int limit,CancellationToken ct) =>
        Scan(passages,limit,null,ct);

    internal static bool RestrictedContext(string text) => string.IsNullOrWhiteSpace(text) ||
        text.Length>4096 || RestrictedContext(text.AsSpan());

    internal static bool ExcludedIdentifier(string term)=>GenericEnglish.Contains(term) ||
        IdShape.IsMatch(term) || Byline.IsMatch(term);

    internal static bool RestrictedQuestion(string text)=>text.Length is 0 or >32_768 ||
        RestrictedContext(text.AsSpan());

    internal static bool TechnicalName(string term)=>term.AsSpan().ContainsAny(TechnicalParts);

    private static bool RestrictedContext(ReadOnlySpan<char> text) =>
        text.ContainsAny(UnsafeChars) || text.ContainsAny(Restricted) ||
        text.ContainsAny(Commands) || SensitiveShape.IsMatch(text) || EnglishName.IsMatch(text) || Byline.IsMatch(text);

    // Rediscover the exact proposed name. Substrings and paraphrases supplied
    // by a model are never sufficient evidence for an external query.
    internal static bool SafeInText(string term,string text) =>
        term is { Length: >=3 and <=40 } && !RestrictedContext(text) &&
        text.Contains(term,StringComparison.Ordinal) && Scan([text],1,term,default).Length!=0;

    private static Candidate[] Scan(IEnumerable<string> passages,int limit,string? only,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(limit<=0)return [];
        var found=new Dictionary<string,Candidate>(StringComparer.OrdinalIgnoreCase);
        var blocked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var repeat=new HashSet<string>(StringComparer.Ordinal);
        bool exhausted=false;
        bool Blocked(string term)
        {
            if(blocked.Contains(term))return true;
            if(blocked.Count==0)return false;
            var names=blocked.GetAlternateLookup<ReadOnlySpan<char>>();
            for(int i=2;i<term.Length;i++)
                if((!char.IsAscii(term[0]) || term[i] is '-' or ' ' or '.' || char.IsAsciiDigit(term[i])
                    || term[i] is 'v' or 'V' && i+1<term.Length && char.IsAsciiDigit(term[i+1])) &&
                    names.Contains(term.AsSpan(0,i)))return true;
            return false;
        }
        void Put(string term,string context,int value)
        {
            if((only!=null && term!=only) || Blocked(term))return;
            if(found.TryGetValue(term,out var known))
            {
                if(known.Score<100)found[term]=known with {Score=Math.Min(100,known.Score+2)};
            }
            else if(found.Count<MaxDistinct)found.Add(term,new(term,context,value));
        }
        void Clause(ReadOnlySpan<char> fragment)
        {
            fragment=fragment.Trim();
            if(fragment.Length is <3 or >MaxContext)return;
            if(repeat.GetAlternateLookup<ReadOnlySpan<char>>().Contains(fragment))return;
            string context=fragment.ToString();
            if(repeat.Count<MaxDistinct)repeat.Add(context);
            Discover(context,Put);
        }
        void Visit(ReadOnlySpan<char> sentence,bool privateValue,bool muted)
        {
            sentence=sentence.Trim();
            if(sentence.Length==0)return;
            // Always register private names, even if this passage is too long
            // to analyse or is a command. A separate file can mention a name
            // again without its private label, before or after this passage.
            if(privateValue || sentence.ContainsAny(Identity))
            {
                if(privateValue && !char.IsAscii(sentence[0]) && sentence.Length is >=2 and <=16)
                {
                    if(blocked.Count==MaxDistinct) { exhausted=true; return; }
                    blocked.Add(sentence.ToString());
                }
                foreach(Match match in Alias.Matches(sentence.ToString()))
                {
                    if(blocked.Count==MaxDistinct) { exhausted=true; return; }
                    blocked.Add(match.Groups[1].Value);
                }
                foreach(var item in Identifier.EnumerateMatches(sentence))
                {
                    if(item.Length is <3 or >40)continue;
                    if(blocked.Count==MaxDistinct) { exhausted=true; return; }
                    blocked.GetAlternateLookup<ReadOnlySpan<char>>().Add(sentence.Slice(item.Index,item.Length));
                }
                return;
            }
            if(muted || sentence.Length<3 || sentence.Length>MaxContext*4 ||
                only!=null && !sentence.Contains(only,StringComparison.OrdinalIgnoreCase))return;
            if(sentence.Length<=MaxContext && repeat.GetAlternateLookup<ReadOnlySpan<char>>().Contains(sentence))return;
            if(RestrictedContext(sentence))return;
            if(sentence.Length<=MaxContext){Clause(sentence);return;}
            // Never crop an identifier at an arbitrary character boundary.
            while(!sentence.IsEmpty)
            {
                int i=sentence.IndexOfAny('，',',');
                var clause=i<0?sentence:sentence[..i];
                if(!RestrictedContext(clause))Clause(clause);
                if(i<0)break;
                sentence=sentence[(i+1)..];
            }
        }
        bool privateValue=false;
        foreach(var source in passages)
        {
            ct.ThrowIfCancellationRequested();
            if(string.IsNullOrEmpty(source))continue;
            bool mutedSource=source.Length<=4096 && source.AsSpan().ContainsAny(Commands);
            int start=0;
            bool muted=false;
            for(int i=0;i<source.Length;i++)
            {
                if((i&2047)==0)ct.ThrowIfCancellationRequested();
                char c=source[i];
                if(c is not ('\r' or '\n' or '。' or '！' or '？' or '?' or '!' or '；' or ';' or '\u2028' or '\u2029') &&
                    !(c=='.' && (i+1==source.Length || char.IsWhiteSpace(source[i+1]))))continue;
                var sentence=source.AsSpan(start,i-start);
                bool command=source.Length>4096 && sentence.ContainsAny(Commands);
                Visit(sentence,privateValue,mutedSource || muted || command);
                if(!sentence.Trim().IsEmpty)
                {
                    muted=command;
                    privateValue=PrivateHeader.IsMatch(sentence.Length<=MaxContext?sentence:sentence[^MaxContext..]);
                }
                if(exhausted)return [];
                start=i+1;
            }
            var tail=source.AsSpan(start);
            Visit(tail,privateValue,mutedSource || muted);
            if(!tail.Trim().IsEmpty)privateValue=PrivateHeader.IsMatch(tail.Length<=MaxContext?tail:tail[^MaxContext..]);
            if(exhausted)return [];
        }
        ct.ThrowIfCancellationRequested();
        var result=new List<Candidate>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in found.Values.OrderByDescending(x=>x.Score))
        {
            ct.ThrowIfCancellationRequested();
            if(Blocked(item.Term) || IsKnown(item.Term,ct))continue;
            var key=item.Term.Replace("-","").Replace(" ","");
            if(!seen.Add(key))continue;
            result.Add(item);
            if(result.Count==limit)break;
        }
        return result.ToArray();
    }

    private static bool IsKnown(string term,CancellationToken ct)
    {
        if(PublicTerms.IsCanonical(term))return true;
        foreach(string known in PublicTerms.Extract([term],4,ct))
            if(PublicTerms.Matches(term,known) || term.StartsWith(known,StringComparison.OrdinalIgnoreCase) &&
                term[known.Length..] is "算法" or "方法" or "技术" or "模型" or "分类器" or "架构")return true;
        return false;
    }

    private static void Discover(string context,Action<string,string,int> put)
    {
        ReadOnlySpan<char> s=context;
        bool technical=s.ContainsAny(Roles);
        bool list=s.Contains("技术栈",StringComparison.Ordinal) || s.Contains("tech stack",StringComparison.OrdinalIgnoreCase);
        var stopWords=GenericEnglish.GetAlternateLookup<ReadOnlySpan<char>>();
        int skip=0,lastName=-1;
        foreach(var token in Identifier.EnumerateMatches(s))
        {
            int start=token.Index,end=start+token.Length;
            if(start<skip || token.Length is <3 or >23 || start>0 && (char.IsAsciiDigit(s[start-1]) || s[start-1]=='-') ||
                end<s.Length && s[end]=='-')continue;
            var name=s[start..end];
            if(stopWords.Contains(name) || IdShape.IsMatch(name))continue;
            int upper=0,lower=0;
            foreach(char c in name)
            {
                if(char.IsAsciiLetterUpper(c))upper++;
                if(char.IsAsciiLetterLower(c))lower++;
            }
            bool acronym=upper is >=3 and <=12 && lower==0;
            bool distinctive=acronym || upper>=2 && lower>0;
            bool title=upper==1 && char.IsAsciiLetterUpper(name[0]) && lower>=3;
            if(acronym && name.Contains('-'))continue;
            int digit=name.IndexOfAnyInRange('0','9');
            if(digit>=0 && (acronym || title || name.Length-digit>2 || !char.IsAsciiDigit(name[^1])))continue;
            bool lead=Intro.IsMatch(s[..start]);
            bool role=RoleAfter.IsMatch(s[end..]);
            // A short technical noun phrase such as "Kalman filter". Do not
            // accept a lone personal name by stripping off the technical head.
            if(!distinctive && (lead || role || start==0) && !name.Contains('-'))
            {
                int stop=end;
                for(int j=0;j<2 && stop<s.Length && s[stop]==' ';j++)
                {
                    int next=++stop;
                    while(stop<s.Length && char.IsAsciiLetter(s[stop]))stop++;
                    var word=s[next..stop];
                    if(word.Length<2 || stop-start>40 || stop<s.Length && (char.IsAsciiDigit(s[stop]) || s[stop]=='-'))break;
                    if(MultiHead.IsMatch(word) && (lead || char.IsAsciiLetterUpper(name[0])))
                    {
                        put(s[start..stop].ToString(),context,72+(lead?10:0));
                        skip=stop;
                        break;
                    }
                    if(stopWords.Contains(word) && !word.Equals("time",StringComparison.OrdinalIgnoreCase) &&
                        !word.Equals("process",StringComparison.OrdinalIgnoreCase) || IdShape.IsMatch(word))break;
                }
                if(skip>start)continue;
            }
            if(!distinctive && !title) continue;
            bool connected=lastName>=0 &&
                (s[lastName..start].Trim() is "、" or "与" or "和" or "以及" or "及" or "," or "，" or "and" or ", and");
            bool signature=Signature.IsMatch(name);
            if(distinctive && (role || list || signature || connected || lead && (technical || upper>2 || name.Contains('-'))) ||
                title && (role || (lead || list || connected) && technical))
            {
                var next=s[end..].TrimStart();
                if(title && !next.IsEmpty && char.IsAsciiLetterUpper(next[0]))continue;
                var before=s[..start].TrimEnd();
                int previous=before.Length;
                while(previous>0 && char.IsAsciiLetter(before[previous-1]))previous--;
                if(title && previous<before.Length && char.IsAsciiLetterUpper(before[previous]) && !lead)continue;
                put(name.ToString(),context,51+(lead?16:0)+(role?14:0)+(distinctive?9:0)+(list?5:0));
                lastName=end;
            }
        }

        int at=0;
        foreach(var boundary in HanBreaks.EnumerateMatches(s))
        {
            Han(s[at..boundary.Index],context,put);
            at=boundary.Index+boundary.Length;
        }
        Han(s[at..],context,put);
    }

    private static void Han(ReadOnlySpan<char> part,string context,Action<string,string,int> put)
    {
        if(part.Length is <3 or >16 || part.ContainsAny(GenericHan))return;
        if(part[..2] is "加速" or "加快" or "加大" or "提升" or "提高" or "降低" or "执行" or "计算" or "加上")return;
        if(part.Length>=5 && part[^2..] is "算法" or "方法" or "技术" or "模型" or "模块" or "原理" or "架构" or "降噪")
        {
            var root=part[..^2];
            if(HanHead.IsMatch(root) || BroadHead.IsMatch(root)) part=root;
        }
        bool strong=HanHead.IsMatch(part);
        if(!strong && !(part.ContainsAny(TechnicalParts) && BroadHead.IsMatch(part)))return;
        if(part is "特征匹配" or "曲线拟合" or "样条插值" or "特征融合" or "特征分解")return;
        put(part.ToString(),context,strong?83:68);
    }
}
