using System.Diagnostics;
using System.IO;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace EchoDesk;

internal sealed partial class PublicSearch
{
    // One connection per index across chats. The arXiv ID and title routes
    // share one gate. Crossref uses the public pool, without user information.
    // https://info.arxiv.org/help/api/tou.html
    // https://www.crossref.org/documentation/retrieve-metadata/rest-api/access-and-authentication/
    private sealed class SourceGate(double intervalSeconds)
    {
        private readonly SemaphoreSlim serial=new(1,1);
        private long last;
        private DateTimeOffset retryAfter;
        internal void BackOff(RetryConditionHeaderValue? retry)
        {
            var now=DateTimeOffset.UtcNow;
            retryAfter=retry?.Date ?? now+(retry?.Delta ?? TimeSpan.FromSeconds(30));
        }

        internal async Task<string> Read(PublicSearch owner,string url,CancellationToken ct)
        {
            await serial.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if(retryAfter>DateTimeOffset.UtcNow) throw LookupProblem.Limited();
                var wait=TimeSpan.FromSeconds(intervalSeconds)-Stopwatch.GetElapsedTime(last);
                if(last!=0 && wait>TimeSpan.Zero) await Task.Delay(wait,ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                last=Stopwatch.GetTimestamp();
                return await owner.Load(url,ct,this).ConfigureAwait(false);
            }
            finally { serial.Release(); }
        }
    }

    // These are fixed public equivalents. No document or generated question
    // is attached to a query. Keep the original term for the local citation.
    private static string EnglishTerm(string term) => term switch
    {
        "线性映射"=>"linear map","池化"=>"pooling layer","多通道卷积"=>"multi-channel convolution",
        "数据库索引"=>"database index","联合索引"=>"composite index","B+树"=>"B+ tree",
        "MVCC"=>"multiversion concurrency control",
        "时序卷积"=>"temporal convolutional network","卷积"=>"convolution",
        "随机森林"=>"random forest", "支持向量机"=>"support vector machine", "卷积神经网络"=>"convolutional neural network",
        "图神经网络"=>"graph neural network", "生成对抗网络"=>"generative adversarial network",
        "深度学习"=>"deep learning", "机器学习"=>"machine learning", "强化学习"=>"reinforcement learning",
        "计算机视觉"=>"computer vision", "对比学习"=>"contrastive learning", "自注意力机制"=>"self-attention",
        "多头注意力"=>"multi-head attention", "知识蒸馏"=>"knowledge distillation", "数据增强"=>"data augmentation",
        "交叉验证"=>"cross-validation", "非极大值抑制"=>"non-maximum suppression", "目标检测"=>"object detection",
        "小目标检测"=>"small object detection", "语义分割"=>"semantic segmentation", "实例分割"=>"instance segmentation",
        "图像分割"=>"image segmentation", "遥感"=>"remote sensing", "遥感影像"=>"remote sensing imagery",
        "合成孔径雷达"=>"synthetic aperture radar", "检索增强生成"=>"retrieval-augmented generation",
        "大语言模型"=>"large language model", "向量数据库"=>"vector database", "向量检索"=>"vector search",
        "微服务"=>"microservices","负载均衡"=>"load balancing","消息队列"=>"message queue",
        "卡尔曼滤波" or "卡尔曼滤波器"=>"Kalman filter","动态时间规整"=>"dynamic time warping",
        "小波变换"=>"wavelet transform","高斯过程回归"=>"Gaussian process regression",
        "梯度提升树"=>"gradient boosting","图卷积神经网络" or "图卷积网络"=>"graph convolutional network",
        "光流法" or "光流估计"=>"optical flow","粒子滤波"=>"particle filter",
        "主成分分析"=>"principal component analysis","降维"=>"dimensionality reduction",
        "语义检索"=>"semantic search","迁移学习"=>"transfer learning","自监督学习"=>"self-supervised learning",
        "时间序列预测"=>"time series forecasting","特征提取"=>"feature extraction","异常检测"=>"anomaly detection",
        _=>term
    };

    private static bool IsModelName(string word) =>
        Regex.IsMatch(word,"[a-z][A-Z]|[a-zA-Z][0-9]|[A-Z]{2,}[a-z]|[a-zA-Z]-[A-Z]",RegexOptions.CultureInvariant);

    private static bool Unlisted(string term) => !PublicTerms.IsCanonical(term) &&
        EnglishTerm(term)==term && !Docs.ContainsKey(term) && ConceptSource.For(term)==null;

    // An unrelated title can rank first even if the technical article is
    // available. A passing reference to software in a film is not a definition.
    private static bool OtherMeaning(string title,string intro)
    {
        const RegexOptions options=RegexOptions.CultureInvariant|RegexOptions.IgnoreCase;
        const string other=@"(?:songs?|albums?|films?|singers?|actors?|footballers?|venomous snakes?|snakes?|species|genus|fictional characters?)\b";
        const string chinese="(?:歌曲|单曲|专辑|电影|电视剧|歌手|演员|足球运动员|毒蛇|蛇属|物种)";
        return Regex.IsMatch(title,@"[(（]\s*(?:"+other+"|"+chinese+")",options) ||
            Regex.IsMatch(intro.AsSpan(0,Math.Min(intro.Length,124)),
                @"\b(?:is|was|are|were)\s+(?:[\p{L}-]+\s+){0,4}"+other+@"|是[^，。；]{0,18}"+chinese,options);
    }

    private static XElement PaperFeed(string text)
    {
        using var input=new StringReader(text);
        using var reader=XmlReader.Create(input,new XmlReaderSettings {
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=MaxBytes });
        var root=XDocument.Load(reader).Root;
        if(root?.Name!="{http://www.w3.org/2005/Atom}feed")throw new InvalidDataException();
        return root;
    }

    private async Task<WebPage?> SearchPapers(string term,string lookup,CancellationToken ct)
    {
        // Earlier papers are more likely to introduce a new method than
        // comparisons or applications citing the same name in their title.
        string url="https://export.arxiv.org/api/query?search_query="+Uri.EscapeDataString("ti:\""+lookup+"\"")+
            "&start=0&max_results=8&sortBy=submittedDate&sortOrder=ascending";
        var feed=await Papers.Read(this,url,ct).ConfigureAwait(false);
        return FromArxiv(term,lookup,feed);
    }

    internal static WebPage? FromArxiv(string term,string lookup,string feed)
    {
        XNamespace ns="http://www.w3.org/2005/Atom";
        var selection=new PapersForTerm(term,lookup);
        foreach(var entry in PaperFeed(feed).Elements(ns+"entry").Take(8))
        {
            var id=entry.Element(ns+"id")?.Value ?? "";
            var match=Regex.Match(id,@"\Ahttps?://arxiv\.org/abs/((?:[0-9]{4}\.[0-9]{4,5}|[a-z][a-z-]{0,20}(?:\.[A-Z]{2})?/[0-9]{7})(?:v[1-9][0-9]{0,2})?)\z");
            if(!match.Success || entry.Element(ns+"summary") is not {HasElements:false} summary ||
                entry.Element(ns+"title") is not {HasElements:false} title)continue;
            selection.Consider("arXiv","https://arxiv.org/abs/"+match.Groups[1].Value,title.Value,summary.Value);
        }
        return selection.Page;
    }

    private async Task<WebPage?> SearchCrossref(string term,string lookup,CancellationToken ct)
    {
        string url="https://api.crossref.org/works?query.title="+Uri.EscapeDataString(lookup)+
            "&rows=8&select=DOI,title,abstract";
        var json=await Crossref.Read(this,url,ct).ConfigureAwait(false);
        return FromCrossref(term,lookup,json);
    }

    internal static WebPage? FromCrossref(string term,string lookup,string json)
    {
        using var doc=JsonDocument.Parse(json,new JsonDocumentOptions {MaxDepth=15});
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("status",out var status) ||
           status.ValueKind!=JsonValueKind.String || status.GetString()!="ok" ||
           !root.TryGetProperty("message",out var message) || message.ValueKind!=JsonValueKind.Object ||
           !message.TryGetProperty("items",out var items) || items.ValueKind!=JsonValueKind.Array)throw new InvalidDataException();
        var selection=new PapersForTerm(term,lookup);
        foreach(var item in items.EnumerateArray().Take(8))
        {
            if(item.ValueKind!=JsonValueKind.Object || !item.TryGetProperty("DOI",out var key) || key.ValueKind!=JsonValueKind.String ||
               !item.TryGetProperty("title",out var titles) || titles.ValueKind!=JsonValueKind.Array || titles.GetArrayLength()==0 ||
               titles[0].ValueKind!=JsonValueKind.String || !item.TryGetProperty("abstract",out var body) ||
               body.ValueKind!=JsonValueKind.String) continue;
            var doi=key.GetString()!;
            if(!Regex.IsMatch(doi,@"\A10\.[0-9]{4,9}/[0-9A-Za-z][-._;()/:0-9A-Za-z]{0,145}\z") ||
                doi.Contains("..") || doi.Contains("//")) continue;
            // A DOI is a citation only. Never follow publisher-supplied URLs.
            selection.Consider("Crossref","https://doi.org/"+doi,titles[0].GetString()!,body.GetString()!);
        }
        return selection.Page;
    }

    private sealed class PapersForTerm(string term,string lookup)
    {
        private readonly bool unlisted=Unlisted(term);
        private readonly Regex name=new(@"(?<![a-z0-9_])(?<![a-z0-9]-)"+Regex.Escape(lookup).Replace(@"\ ","[ -]")+
            @"(?![a-z0-9_]|-[a-z0-9]|\.\d)",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        internal WebPage? Page {get; private set;}
        private int best;
        private string? primaryTitle;
        private bool ambiguous;

        internal void Consider(string site,string url,string heading,string body)
        {
            if(ambiguous || heading.Length>500 || body.Length>12000)return;
            string title=Clean(heading,160);
            var named=name.Match(title);
            if(!named.Success || Regex.IsMatch(title,@"\b(?:retracted|retraction|withdrawn|erratum|correction to)\b|撤稿",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return;

            // Strip plain JATS formatting and links, never fetch them. Clean
            // rejects other tags and instruction-like text before we excerpt.
            body=Regex.Replace(body,@"</?(?:jats:)?(?:abstract|sec|title|p|bold|italic|sup|sub)\s*>"," ",RegexOptions.IgnoreCase);
            body=Regex.Replace(body,@"(?:https?://|www\.)\S+"," ",RegexOptions.IgnoreCase);
            body=Clean(body,12000);
            int minimum=Regex.IsMatch(body,@"[\u4e00-\u9fff]")?28:55;
            if(body.Length<minimum || unlisted && OtherMeaning(title,body))return;
            var hit=name.Match(body);
            var tail=title[(named.Index+named.Length)..].TrimStart();
            // Both "Full Name (ABC): ..." and "Full Name (ABC)" can be
            // primary matches. In the latter case require evidence in the body.
            bool head=named.Index==0 && (tail.Length==0 || tail[0] is ':' or '：' or '—' or '–' ||
                unlisted && Regex.IsMatch(tail,@"^[(（][A-Z][a-zA-Z0-9-]{1,14}[)）](?:$|\s*[:：—–])"));
            bool expanded=unlisted && named.Index>1 && (title[named.Index-1] is '(' or '（') && (tail is ")" or "）");
            if(!hit.Success && !head)return;

            int focus=hit.Index;
            if(!hit.Success)
            {
                // Some original papers, including visual encoders, name the
                // method only in the heading. Skip introductory boilerplate.
                var method=Regex.Match(body,@"\b(?:this (?:paper|work|study)|we (?:introduce|propose|present|develop|describe|show|train))\b|本文|本研究|我们提出",
                    RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
                if(!method.Success)return;
                focus=method.Index;
            }
            bool defines=false;
            for(var m=hit;m.Success;m=m.NextMatch())
            {
                var before=body.AsSpan(Math.Max(0,m.Index-65),Math.Min(65,m.Index));
                var after=body.AsSpan(m.Index+m.Length);
                if(Regex.IsMatch(before,@"(?:\b(?:introduce|present|propose|describe|develop|called|named)\b|提出|引入).{0,45}$",
                       RegexOptions.IgnoreCase|RegexOptions.CultureInvariant) &&
                    (!unlisted || !Regex.IsMatch(before,@"\b(?:using|based on|with|via)\b|采用|使用|基于",
                       RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) ||
                   Regex.IsMatch(after,@"^\s*(?:[(（][A-Za-z][a-z0-9-]{1,12}(?:,[^()]{1,36})?[)）]\s*)?(?:(?:is|are|uses|combines|leverages|enables|allows)\b|,\s*(?:a|an|the)\b|是|采用|通过|能将)",
                       RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                {
                    defines=true;
                    focus=m.Index;
                    break;
                }
            }
            if(!head && !defines && !expanded)return;
            // Distinct papers can both introduce "Name: ..." for unrelated
            // technologies. The question was not sent, so dates and ranking
            // cannot disambiguate them. Let the next provider try instead.
            if(unlisted && head)
            {
                primaryTitle??=title;
                if(!primaryTitle.Equals(title,StringComparison.OrdinalIgnoreCase))
                {
                    ambiguous=true;
                    Page=null;
                    return;
                }
            }
            int score=(head?20:expanded?16:0)+(defines?12:0)+(named.Index==0?4:0)+(hit.Success?3:0);
            if(score<=best)return;
            if(expanded)focus=hit.Index;
            int start=focus<230?0:body.LastIndexOfAny(['.','!','?','。','！','？'],focus)+1;
            if(focus-start>220)
            {
                start=focus-120;
                if(char.IsLowSurrogate(body[start]))start++;
            }
            string excerpt=Clean(body[start..],535);
            if(excerpt.Length<minimum-10)return;
            best=score;
            Page=new(term,site,title,url,excerpt);
        }
    }
}
