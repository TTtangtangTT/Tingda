using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace EchoDesk;

// This is a per-library set of shortcuts into ProjectIndex, not a second
// knowledge base. Neither observed questions nor credentials are cached here.
internal sealed class LocalTopics
{
    private static readonly Regex Tokens = new(
        @"(?:关键词|关键字|技术栈|核心技术|研究方向|研究方法|项目名称|项目名|方法名|keywords?|tech stack)\s*[:：]\s*(?<list>[^\r\n。；;]{2,150})|(?<cn>[\u3400-\u9fff]{0,10}?(?:神经网络|随机森林|机器学习|深度学习|时序分析|回归分析|交叉验证|消融实验|目标检测|语义分割|遥感影像|变化检测|特征提取|负载均衡|倒排索引|联合索引|消息队列|关系数据库|推荐系统|数据仓库|分布式锁|自然语言处理|向量检索|多模态|知识图谱|大语言模型|微服务|高并发|数据库|缓存|聚类|算法|模型|系统|平台|架构|识别|预测|分类|检索|监测|分析|检测))|(?<![a-zA-Z0-9@_./-])(?<en>[A-Za-z][A-Za-z0-9]*(?:[.+#-][A-Za-z0-9+#]+)*)(?![a-zA-Z0-9@_./-])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex Prefix = new(
        @"^.*(?:我负责|负责|实现了?|我们|提出了?|构建了?|建立了?|选取了?|新增了?|添加了?|设计了?|完成了?|主要|引入了?|改进了?|进行|搭建了?|应用了?|通过|基于|采用了?|使用了?|利用了?|结合了?|选择了?|开发了?|优化了?|使用|例如|以及|本项目|包括|利用|围绕|关于|项目中|支持|的|为|与|和|用|在|是|对|从|将|及|或|由|做|并|了|到|把|以|有|该|本|各|等|后|前|向|借助|提供)",
        RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Ignore = new(
        ("系统 平台 研究 项目 分析 技术 设计 实现 模型 方法 内容 过程 结果 项目名称 技术栈 关键词 技术方案 开发 主要工作 数据 识别 分类 预测 " +
         "this that these those with from for the and our was were have has where when using used use how who what why about their into " +
         "project study based approach introduction results work research method methods data title name page figure text table " +
         "https http www com org pdf doc docx txt pptx xlsx cn email file test section new all more can are each one two chapter " +
         "but also both they than been number between there its different model which your you his hers her here the by it of is as to in on at an we my or be").Split(' '),
        StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Query, bool Remote, bool Strict),Evidence[]> ready = new();
    internal readonly string[] Words;
    // Catalog matches are one source of candidate terms. Words may contain
    // names from a CV and must never be used to construct a web request.
    internal readonly string[] Public;

    internal LocalTopics(ProjectDocument[] files, string notes, Evidence[] highlights, CancellationToken ct)
    {
        var rank=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        void Add(string s,int score)
        {
            if(s.Length is <2 or >24 || Ignore.Contains(s) || s.StartsWith("sk-",StringComparison.OrdinalIgnoreCase)
                || !char.IsLetter(s[0]) || s.Count(char.IsDigit)>4
                || s.Any(c=>!(char.IsLetterOrDigit(c)||c is '+' or '#' or '-' or '.' or ' '))) return;
            rank[s]=rank.GetValueOrDefault(s)+score;
        }
        void Visit(string text,int weight)
        {
            ct.ThrowIfCancellationRequested();
            foreach(Match m in Tokens.Matches(text))
            {
                if(m.Groups["list"].Success)
                {
                    foreach(var part in m.Groups["list"].Value.Split(['、',',','，','|','/','；',';','·'],StringSplitOptions.TrimEntries))
                        Add(part,weight*6);
                }
                else if(m.Groups["cn"].Success)
                {
                    var word=Prefix.Replace(m.Value,"");
                    if(word.Length<=10) Add(word,weight*2);
                }
                else if(m.Length>1)
                {
                    bool acronym=m.Value.Skip(1).Any(c=>char.IsUpper(c)||char.IsDigit(c));
                    if(acronym||m.Length>=3) Add(m.Value,acronym?weight*3:weight);
                }
            }
        }
        foreach(var hit in highlights) Visit(hit.Text,3);
        if(notes.Length!=0) Visit(Questions.Limit(notes,4096),2);
        // Give short documents a chance even when one huge file dominates the overview.
        foreach(var file in files)
        {
            int remaining=100_000/Math.Max(files.Length,1);
            foreach(var part in file.Parts)
            {
                if(remaining<=0) break;
                Visit(Questions.Limit(part.Text,remaining),1);
                remaining-=part.Text.Length;
            }
        }
        var best=new List<string>();
        foreach(var pair in rank.Where(x=>x.Value>=3).OrderByDescending(x=>x.Value))
        {
            if(best.Any(s=>s.Contains(pair.Key,StringComparison.OrdinalIgnoreCase)||pair.Key.Contains(s,StringComparison.OrdinalIgnoreCase))) continue;
            best.Add(pair.Key);
            if(best.Count==8) break;
        }
        Words=best.ToArray();
        Public=PublicTerms.Extract(files.SelectMany(f=>f.Parts.Select(p=>p.Text)).Prepend(notes),12,ct);
    }

    internal string[] Samples(Scene scene) =>
    [
        scene==Scene.Defence?"这项研究要解决什么问题？":"请简要介绍这个项目。",
        scene==Scene.Defence?"你是怎么验证研究结果的？":"你在项目中具体负责什么？",
        Words.Length>0?$"请结合资料谈谈{Words[0]}。": "项目用了哪些方法，效果如何？"
    ];

    internal bool TryGet(string question, bool remote, bool strict, out Evidence[]? result) =>
        ready.TryGetValue((question,remote,strict),out result);

    internal void Prepare(ProjectLibrary library, Scene scene, bool remote, CancellationToken ct)
    {
        foreach(string question in Samples(scene).Concat(Words).Concat(["请简单介绍一下你自己。","项目取得了什么结果？","项目的难点是什么？"]))
        {
            ct.ThrowIfCancellationRequested();
            var key=(question,remote,library.Strict);
            if(!ready.ContainsKey(key)) ready.TryAdd(key,library.Select(question,"",remote));
        }
    }
}
