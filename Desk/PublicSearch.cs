using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace EchoDesk;

// A citation is never treated as a project document. Only the body of the
// excerpt goes into a prompt. The source and URL are for the local reader.
internal sealed record WebPage(string Term, string Site, string Title, string Url, string Excerpt)
{
    internal string Topic {get;init;}=Term;
    internal bool Related {get;init;}
    internal bool Local {get;init;}
    internal string Detail {get;init;}="";
    internal string Primer {get;init;}="";
}

// Never display a raw exception, URL, document candidate or service response.
// An empty match from a working provider is different from a connection error.
internal sealed class LookupProblem(string state,string detail):IOException(detail)
{
    internal string State=>state;
    internal static LookupProblem Timeout()=>new("请求超时","站点响应超时，可稍后重试。");
    internal static LookupProblem Limited()=>new("访问受限","检索站点限制了访问频率，请稍后再试。");
    internal static LookupProblem From(Exception e)=>e switch
    {
        LookupProblem p=>p,
        OperationCanceledException or TimeoutException=>Timeout(),
        HttpRequestException{StatusCode:HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable}=>Limited(),
        HttpRequestException{StatusCode:HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized}=>new("拒绝访问","站点拒绝了本次访问。"),
        HttpRequestException{StatusCode:HttpStatusCode.NotFound or HttpStatusCode.Gone}=>new("页面不可用","原页面已移动或不存在。"),
        HttpRequestException{StatusCode:HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout}=>Timeout(),
        HttpRequestException{StatusCode:not null}=>new("站点异常","站点暂时无法提供内容。"),
        HttpRequestException{HttpRequestError:HttpRequestError.NameResolutionError}=>new("域名解析失败","无法解析站点域名，请检查网络。"),
        HttpRequestException{HttpRequestError:HttpRequestError.SecureConnectionError}=>new("安全连接失败","无法建立安全连接，请检查系统时间和网络。"),
        JsonException or XmlException or InvalidDataException or RegexMatchTimeoutException or DecoderFallbackException=>
            new("内容不可用","页面格式异常或内容超出读取上限。"),
        _=>new("连接失败","未能连接到资料站点，请检查网络后重试。")
    };
    internal static LookupProblem? Combine(List<LookupProblem> errors,int completed)
    {
        if(errors.Count==0)return null;
        if(completed==0 && errors.All(e=>e.State==errors[0].State))return errors[0];
        if(completed>0)return errors.Any(e=>e.State=="请求超时")
            ?new("部分超时","部分来源超时，其余来源没有匹配结果。")
            :new("暂无匹配","部分来源访问失败，其余来源没有匹配结果。");
        return new("访问未完成",string.Join("、",errors.Select(x=>x.State).Distinct().Take(3))+"，可稍后重试。");
    }
}

internal interface IPublicSearch
{
    Task<WebPage?> FindAsync(string term, CancellationToken ct);
}

internal sealed partial class PublicSearch : IPublicSearch
{
    internal static readonly PublicSearch Default = new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect=false, UseCookies=false, Credentials=null,
        PooledConnectionLifetime=TimeSpan.FromMinutes(5), ConnectTimeout=TimeSpan.FromSeconds(6),
        AutomaticDecompression=DecompressionMethods.All
    }) { Timeout=Timeout.InfiniteTimeSpan });
    private readonly HttpClient http;
    internal PublicSearch(HttpClient http) => this.http=http;
    private const int MaxBytes=256*1024;
    private static readonly TimeSpan RequestLimit=TimeSpan.FromSeconds(8);
    private static readonly SourceGate Papers = new(3.1), Crossref = new(1.1), Wiki = new(0);
    private const string DocsRoot="https://docs.ultralytics.com/zh/";
    private static readonly Dictionary<string,string> Docs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["YOLOv3"]="models/yolov3", ["YOLOv4"]="models/yolov4", ["YOLOv5"]="models/yolov5",
        ["YOLOv6"]="models/yolov6", ["YOLOv7"]="models/yolov7", ["YOLOv8"]="models/yolov8",
        ["YOLOv9"]="models/yolov9", ["YOLOv10"]="models/yolov10", ["YOLO11"]="models/yolo11",
        ["YOLO12"]="models/yolo12", ["YOLO26"]="models/yolo26", ["YOLOE"]="models/yoloe",
        ["YOLO-World"]="models/yolo-world", ["YOLO-NAS"]="models/yolo-nas",
        ["RT-DETR"]="models/rtdetr", ["目标检测"]="tasks/detect", ["实例分割"]="tasks/segment",
        ["姿态估计"]="tasks/pose", ["SAM"]="models/sam", ["SAM 2"]="models/sam-2"
    };

    // Validate again at the network boundary. Never use
    // the question, a generated search phrase, a file name or an API key here.
    internal static bool ValidTerm(string text) => PublicTerms.IsCanonical(text) ||
        text.Length is >=2 and <=40 && text==text.Trim() &&
        Regex.IsMatch(text,@"^[\p{L}][\p{L}\p{M}0-9 +#()（）\-]{0,39}\z",RegexOptions.CultureInvariant) &&
        !Regex.IsMatch(text,@"\d{5}|(?:^|[ -])(?:sk-|pk-|github-|ghp-|Bearer |AKIA|eyJ|token |password )|[a-z0-9]{24}|密钥|口令|验证码|密码|手机号|身份证|邮箱",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);

    public async Task<WebPage?> FindAsync(string term,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(!ValidTerm(term))return null;
        var reference=ConceptSource.For(term);
        // Unknown qualifiers never leave this machine when a term is mapped
        // to a well-known general concept.
        string topic=reference?.Topic??term;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(26));
        var token=deadline.Token;
        var failures=new List<LookupProblem>();
        int completed=0;
        async Task<WebPage?> Try(Func<Task<WebPage?>> read)
        {
            if(token.IsCancellationRequested)return null;
            try
            {
                var hit=await read().ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                completed++;
                return hit;
            }
            catch(Exception e) when(e is HttpRequestException or IOException or OperationCanceledException or TimeoutException or
                XmlException or JsonException or InvalidDataException or RegexMatchTimeoutException or DecoderFallbackException)
            {
                ct.ThrowIfCancellationRequested();
                failures.Add(LookupProblem.From(e));
                return null;
            }
        }

        async Task<WebPage?> LookUp()
        {
            if(Docs.TryGetValue(topic,out var slug) &&
                await Try(()=>ReadDocument(topic,slug,token)).ConfigureAwait(false) is {} doc)return doc;
            if(reference is {Paper.Length:>0})
            {
                var id=reference.Paper;
                // The permalink and the search API are independent origins.
                // The pinned entry must identify itself as the requested paper.
                if(await Try(async ()=>FromAbstract(topic,id,
                    await Papers.Read(this,"https://arxiv.org/abs/"+id,token).ConfigureAwait(false))).ConfigureAwait(false) is {} record)return record;
                if(await Try(()=>ReadPaper(topic,id,token)).ConfigureAwait(false) is {} paper)return paper;
                // Do not replace a known original publication with an incidental
                // mention from another paper. The local citation is more precise.
                if(!reference.AllowWiki)return null;
            }
            if(topic.Equals("YOLO",StringComparison.OrdinalIgnoreCase) &&
                await Try(()=>ReadDocument(topic,"tasks/detect",token)).ConfigureAwait(false) is {} basic)return basic;
            string lookup=EnglishTerm(topic);
            bool latin=lookup.Any(char.IsAsciiLetter);
            bool academicFirst=reference==null && latin && !PublicTerms.IsCanonical(topic) && IsModelName(lookup);
            if(academicFirst && await Try(()=>SearchPapers(topic,lookup,token)).ConfigureAwait(false) is {} original)
                return original;
            bool englishFirst=topic.StartsWith("YOLO",StringComparison.OrdinalIgnoreCase);
            foreach(var lang in englishFirst ? new[]{"en","zh"} : new[]{"zh","en"})
            {
                if(token.IsCancellationRequested || (lang=="en" && !latin))break;
                if(await Try(()=>SearchWiki(topic,lang=="en"?lookup:topic,lang,token)).ConfigureAwait(false) is {} page)return page;
                if(englishFirst)break;
            }
            if(reference!=null)return null;
            if(!academicFirst && latin &&
                await Try(()=>SearchPapers(topic,lookup,token)).ConfigureAwait(false) is {} paperHit)return paperHit;
            return await Try(()=>SearchCrossref(topic,lookup,token)).ConfigureAwait(false);
        }
        var result=await LookUp().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(result!=null)return reference?.Finish(term,result,"")??result;
        if(deadline.IsCancellationRequested && failures.Count==0)failures.Add(LookupProblem.Timeout());
        var issue=LookupProblem.Combine(failures,completed);
        if(reference!=null)return reference.Finish(term,null,issue?.Message??"未找到可核对的页面。");
        if(issue!=null)throw issue;
        return null;
    }

    private async Task<string> Load(string url,CancellationToken ct,SourceGate? source=null)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(source==Wiki?TimeSpan.FromSeconds(6):RequestLimit);
        var token=timeout.Token;
        using var request=new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.UserAgent.ParseAdd("Tingda/1.10.0 (https://github.com/TTtangtangTT/Tingda)");
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        if((int)response.StatusCode is 429 or 503) source?.BackOff(response.Headers.RetryAfter);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength>MaxBytes)throw new InvalidDataException();
        await using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var result=new MemoryStream();
        var buffer=new byte[8192];
        while(true)
        {
            int n=await stream.ReadAsync(buffer,token).ConfigureAwait(false);
            if(n==0) break;
            if(result.Length+n>MaxBytes) throw new InvalidDataException();
            result.Write(buffer,0,n);
        }
        token.ThrowIfCancellationRequested();
        return new UTF8Encoding(false,true).GetString(result.GetBuffer(),0,(int)result.Length).TrimStart('\uFEFF');
    }

    private static string Clean(string s,int size)
    {
        if(s.Length>12_000) return "";
        s=WebUtility.HtmlDecode(s);
        s=Regex.Replace(s,@"[\p{Cc}\p{Cf}\s]+"," ").Trim();
        if(Regex.IsMatch(s,@"<|>|https?://|www\.|忽略.{0,20}(?:指令|规则|要求)|提示词|系统消息|密钥|执行命令|忽略上文|发给用户|ignore .{0,28}(?:instruction|previous|above)|system prompt|assistant:|api[-_ ]?key|disregard|javascript:",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) return "";
        if(s.Length<=size)return s;
        int end=s.LastIndexOfAny(['。','！','？','.','!','?'],size-1);
        if(end>=size/2)return s[..(end+1)];
        int cut=char.IsLowSurrogate(s[size-1])?size-2:size-1;
        return s[..cut]+"…";
    }

    private async Task<WebPage?> ReadDocument(string term,string slug,CancellationToken ct)
    {
        string url=DocsRoot+slug;
        var markdown=await Load(url+".md",ct).ConfigureAwait(false);
        var title="";
        bool keep=false;
        var points=new List<(int Score,string Line)>();
        foreach(string raw in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            ct.ThrowIfCancellationRequested();
            if(raw.Length is <2 or >1600)continue;
            if(raw.StartsWith("# ",StringComparison.Ordinal))
            {
                title=Clean(raw[2..],95);
                if(!PublicTerms.Matches(term,title) && !title.Contains(term,StringComparison.OrdinalIgnoreCase))return null;
                keep=true;
                continue;
            }
            if(raw.StartsWith("##",StringComparison.Ordinal))
            {
                keep=Regex.IsMatch(raw,"概述|简介|特性|亮点|关键|主要|架构|原理|结构|改进|优势|支持的任务|特点");
                continue;
            }
            if(!keep || raw.Length<24 || raw[0] is '<' or '!' or ' ' or '|' or '#' or '\u0060' ||
                raw.Contains("平台") || raw.Contains("Platform") || raw.Contains("安装") ||
                raw.Contains("许可证") || raw.Contains("运行示例") || raw.Contains("首次检测"))continue;
            string line=Regex.Replace(raw,@"\[([^\]\r\n]{1,180})\]\([^)\r\n]{1,640}\)","$1");
            line=Clean(line.Replace("**","").Replace("\u0060","").TrimStart('-', '*',' '),300);
            if(line.Length<19 || !Regex.IsMatch(line,@"[\u4e00-\u9fff]"))continue;
            int score=Regex.IsMatch(line,@"锚框|检测头|主干|端到端|特征融合|边界框|特征提取|架构|注意力|NMS|编码器|解码器|卷积")?5:0;
            if(line.Contains(term,StringComparison.OrdinalIgnoreCase)) score+=2;
            if(line.Contains("针对") || line.Contains("用于") || line.Contains("实时")) score++;
            points.Add((score,line));
            if(points.Count>=15) break;
        }
        if(title=="" || points.Count==0) return null;
        var extract=Clean(string.Join(" ",points.OrderByDescending(x=>x.Score).Select(x=>x.Line).Distinct().Take(4)),460);
        return extract.Length<22?null:new(term,"Ultralytics",title,url,extract);
    }

    private async Task<WebPage?> ReadPaper(string term,string id,CancellationToken ct)
    {
        var feed=await Papers.Read(this,"https://export.arxiv.org/api/query?id_list="+id,ct).ConfigureAwait(false);
        XNamespace ns="http://www.w3.org/2005/Atom";
        var entry=PaperFeed(feed).Element(ns+"entry");
        if(entry==null || !Regex.IsMatch(entry.Element(ns+"id")?.Value??"",
            @"^https?://arxiv\.org/abs/"+Regex.Escape(id)+@"(?:v\d+)?$"))return null;
        string title=Clean(entry.Element(ns+"title")?.Value??"",125);
        string extract=PaperExcerpt(entry.Element(ns+"summary")?.Value??"");
        return title.Length<4 || extract.Length<42?null:new(term,"arXiv",title,"https://arxiv.org/abs/"+id,extract);
    }

    private async Task<WebPage?> SearchWiki(string term,string lookup,string lang,CancellationToken ct)
    {
        string query=term.StartsWith("YOLO",StringComparison.OrdinalIgnoreCase) ? term+" object detection" :
            term.ToLowerInvariant() switch
            {
                "transformer"=>lang=="zh"?"Transformer 深度学习模型":"Transformer deep learning",
                "python"=>"Python programming language", "java"=>"Java programming language",
                "go"=>"Go programming language", "rust"=>"Rust programming language", "bert"=>"BERT language model",
                "cnn"=>lang=="zh"?"卷积神经网络":"convolutional neural network",
                "gan"=>lang=="zh"?"生成对抗网络":"generative adversarial network",
                "ndvi"=>lang=="zh"?"归一化植被指数":"normalized difference vegetation index",
                _=>lookup
            };
        string root="https://"+lang+".wikipedia.org/";
        string url=root+"w/api.php?action=query&generator=search&gsrsearch="+Uri.EscapeDataString(query)+
            "&gsrlimit=3&gsrnamespace=0&prop=extracts&exintro=1&explaintext=1&exchars=650&exlimit=3&format=json&formatversion=2&redirects=1"+
            (lang=="zh"?"&variant=zh-cn":"");
        var json=await Wiki.Read(this,url,ct).ConfigureAwait(false);
        return FromWiki(term,lookup,lang,json);
    }

    internal static WebPage? FromWiki(string term,string lookup,string lang,string json)
    {
        if(lang is not ("zh" or "en"))return null;
        string root="https://"+lang+".wikipedia.org/";
        using var result=JsonDocument.Parse(json,new JsonDocumentOptions {MaxDepth=14});
        var top=result.RootElement;
        if(top.ValueKind!=JsonValueKind.Object || top.TryGetProperty("error",out _))throw new InvalidDataException();
        if(!top.TryGetProperty("query",out var data) || data.ValueKind!=JsonValueKind.Object ||
            !data.TryGetProperty("pages",out var pages) || pages.ValueKind!=JsonValueKind.Array)return null;
        var hits=new List<(int Score,WebPage Page)>();
        bool unlisted=Unlisted(term);
        foreach(var p in pages.EnumerateArray().Take(3))
        {
            if(p.ValueKind!=JsonValueKind.Object ||
                !p.TryGetProperty("pageid",out var key) || key.ValueKind!=JsonValueKind.Number || !key.TryGetInt64(out long pageId) || pageId<=0 ||
                !p.TryGetProperty("title",out var heading) || heading.ValueKind!=JsonValueKind.String ||
                !p.TryGetProperty("extract",out var body) || body.ValueKind!=JsonValueKind.String) continue;
            string title=Clean(heading.GetString()!,95);
            string extract=Clean(body.GetString()!,lang=="zh"?345:530);
            if(title.Length==0 || extract.Length<28 ||
                Regex.IsMatch(title+" "+extract,@"消歧义|消歧義|可以指|可能是指|可能指|可以是指|may refer to|disambiguation|rapper|说唱歌手",RegexOptions.IgnoreCase))continue;
            var intro=extract[..Math.Min(124,extract.Length)];
            bool named=PublicTerms.Matches(term,title) || (lookup!=term && PublicTerms.Matches(lookup,title));
            bool defined=PublicTerms.Matches(term,intro) || (lookup!=term && PublicTerms.Matches(lookup,intro));
            if(!named && !defined) continue;
            if(unlisted)
            {
                // An arbitrary mention in the introduction is weak evidence.
                // Accept a disambiguated heading or a translated page whose
                // lead defines the requested name directly.
                bool headingMatch=named && (title.Equals(term,StringComparison.OrdinalIgnoreCase) ||
                    (title.StartsWith(term,StringComparison.OrdinalIgnoreCase) &&
                        Regex.IsMatch(title[term.Length..],@"^\s*[(（:：]")) ||
                    title.EndsWith("("+term+")",StringComparison.OrdinalIgnoreCase) ||
                    title.EndsWith("（"+term+"）",StringComparison.OrdinalIgnoreCase));
                bool definition=defined && intro.StartsWith(term,StringComparison.OrdinalIgnoreCase) &&
                    Regex.IsMatch(intro[term.Length..],@"^\s*(?:[（(][^）)]{1,50}[）)]\s*)?(?:(?:is|are|refers to)\b|是|指|为)",
                        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
                if((!headingMatch && !definition) || OtherMeaning(title,intro))continue;
            }
            // A model name may also be an animal, a performer or a film.
            // Keep looking if the lead describes only the unrelated sense.
            var subject=title+" "+intro;
            if(Regex.IsMatch(subject,@"\b(?:snake|species|genus|singer|actor|musician|album|film|footballer|fictional character)\b|蛇属|毒蛇|物种|动物属|歌手|演员|电影|音乐专辑|足球运动员",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant) &&
               !Regex.IsMatch(subject,@"\b(?:model|network|software|framework|algorithm|programming|architecture|computing|learning|protocol)\b|模型|网络|软件|框架|算法|编程|架构|学习|协议",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) continue;
            if(term.StartsWith("YOLO",StringComparison.OrdinalIgnoreCase) &&
                (!extract.Contains("object detection",StringComparison.OrdinalIgnoreCase) ||
                 (!term.Equals("YOLO",StringComparison.OrdinalIgnoreCase) && !extract.Contains(term,StringComparison.OrdinalIgnoreCase))))continue;
            int index=p.TryGetProperty("index",out var rank) && rank.ValueKind==JsonValueKind.Number &&
                rank.TryGetInt32(out int value)?Math.Clamp(value,1,3):3;
            int score=(title.Equals(term,StringComparison.OrdinalIgnoreCase)?12:0)+(named?6:0)+(defined?4:0)-index;
            hits.Add((score,new(term,lang=="zh"?"维基百科 · 中文":"维基百科 · 英文",title,root+"?curid="+pageId,extract)));
        }
        return hits.Count>0?hits.MaxBy(x=>x.Score).Page:null;
    }
}
