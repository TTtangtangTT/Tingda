using System.Net;
using System.Text.RegularExpressions;

namespace EchoDesk;

// Fixed references can still be read if all providers are unavailable. The
// accompanying text is an editorial note, not a quotation or a project fact.
// An unfamiliar project-specific modifier stays on the machine: only the
// recognised public concept (or a fixed document path) reaches the network.
internal sealed record ConceptSource(string Topic,string Title,string Summary,
    string Paper="",string Link="",string Clarification="")
{
    internal string Url=>Paper!=""?"https://arxiv.org/abs/"+Paper:Link;
    internal bool AllowWiki=>this==Pool || this==Convolution || this==Linear || Topic is "YOLO" or "YOLOv8" or "Transformer" or "ResNet" or "U-Net";
    private static readonly ConceptSource Tracking=new("ByteTrack",
        "ByteTrack: Multi-Object Tracking by Associating Every Detection Box",
        "先用高置信度检测框匹配已有轨迹，再用较低置信度的框找回部分漏配目标，减少遮挡造成的轨迹中断。",Paper:"2110.06864");
    private static readonly ConceptSource Detector=new("YOLOX","YOLOX: Exceeding YOLO Series in 2021",
        "无锚框目标检测器。分类与定位分别由检测头的不同分支处理，训练时通过 SimOTA 分配正样本。",Paper:"2107.08430");
    private static readonly ConceptSource Linear=new("线性映射","Linear Transformations · Interactive Linear Algebra",
        "线性映射保持向量加法和数乘。矩阵乘法可表示有限维空间中的线性映射，若再加非零偏置，严格说属于仿射映射。",
        Link:"https://textbooks.math.gatech.edu/ila/linear-transformations.html");
    private static readonly ConceptSource Temporal=new("时序卷积",
        "An Empirical Evaluation of Generic Convolutional and Recurrent Networks for Sequence Modeling",
        "沿时间轴对相邻位置的特征做卷积。因果卷积只读取当前及先前的输入，扩张卷积可以扩大时间感受野。",
        Paper:"1803.01271",Clarification:"时序卷积只能说明基本原理，具体更新方式需核对原文。");
    private static readonly ConceptSource Channels=new("卷积中的通道处理","MobileNets: Efficient Convolutional Neural Networks for Mobile Vision Applications",
        "普通多通道卷积会合并各输入通道的卷积结果。逐通道卷积则分别处理每个通道，跨通道融合可另用逐点卷积完成。",
        Paper:"1704.04861",Clarification:"仅凭名称无法确定是逐通道处理还是跨通道融合。");
    private static readonly ConceptSource Pool=new("池化","Pooling Methods in Deep Neural Networks, a Review",
        "池化将局部区域的多个特征值汇总成代表值，常见方式有取最大值和取平均值。",
        Paper:"2009.07485",Clarification:"区域如何划分、用哪种方式聚合，需核对项目原文。");
    private static readonly ConceptSource Convolution=new("卷积","A guide to convolution arithmetic for deep learning",
        "卷积核在输入上滑动，对每个局部窗口做加权求和，同一组权重会在多个位置重复使用。",
        Paper:"1603.07285",Clarification:"具体的卷积结构、参数和用途需核对原文。");

    private static readonly Dictionary<string,ConceptSource> Methods=new(StringComparer.OrdinalIgnoreCase)
    {
        ["ByteTrack"]=Tracking,
        ["YOLOX"]=Detector,
        ["YOLOv8"]=new("YOLOv8","YOLOv8 · Ultralytics",
            "用于目标检测时，YOLOv8 使用无锚框的分离式检测头，分别处理类别判断和边界框定位。",
            Link:"https://docs.ultralytics.com/zh/models/yolov8"),
        ["DINOv2"]=new("DINOv2","DINOv2: Learning Robust Visual Features without Supervision",
            "用大量未标注图像训练视觉特征提取器，学到的表示可以复用于分类、检索等视觉任务。",Paper:"2304.07193"),
        ["FlashAttention"]=new("FlashAttention","FlashAttention: Fast and Memory-Efficient Exact Attention with IO-Awareness",
            "将注意力计算分块，减少显存和片上存储之间的数据搬运，避免保存完整的注意力矩阵。",Paper:"2205.14135"),
        ["YOLO"]=new("YOLO","You Only Look Once: Unified, Real-Time Object Detection",
            "将目标检测作为统一的预测任务，一次前向计算同时给出候选框和类别信息。",Paper:"1506.02640"),
        ["Transformer"]=new("Transformer","Attention Is All You Need",
            "通过注意力机制建模序列位置之间的关联，配合位置编码与前馈网络处理序列。",Paper:"1706.03762"),
        ["U-Net"]=new("U-Net","U-Net: Convolutional Networks for Biomedical Image Segmentation",
            "编码路径提取上下文，解码路径恢复空间分辨率，跳跃连接让解码层复用细节特征。",Paper:"1505.04597"),
        ["ResNet"]=new("ResNet","Deep Residual Learning for Image Recognition",
            "残差块通过捷径连接把输入与变换结果相加，让网络学习相对于输入的变化。",Paper:"1512.03385")
    };

    internal static ConceptSource? For(string term)
    {
        if(Methods.TryGetValue(term,out var source))return source;
        if(term.Equals("YOLOv1",StringComparison.OrdinalIgnoreCase))return Methods["YOLO"] with {Topic="YOLOv1"};
        if(term=="线性映射" || term.Equals("linear map",StringComparison.OrdinalIgnoreCase))return Linear;
        if(term.EndsWith("时序卷积",StringComparison.Ordinal) || term.EndsWith("时间卷积",StringComparison.Ordinal)
            || term is "时序卷积网络" or "时间卷积网络" or "TCN")return Temporal;
        if(term.EndsWith("通道卷积",StringComparison.Ordinal))return Channels;
        if(term.EndsWith("池化",StringComparison.Ordinal) || term is "池化层" or "汇聚层" or "RoI Pooling")return Pool;
        if(term.EndsWith("卷积",StringComparison.Ordinal))return Convolution;
        return null;
    }

    internal WebPage Finish(string term,WebPage? hit,string issue)
    {
        bool related=!Topic.Equals(term,StringComparison.OrdinalIgnoreCase) &&
            !(this==Linear && term.Equals("linear map",StringComparison.OrdinalIgnoreCase)) &&
            !((this==Pool && term is "池化层" or "汇聚层") || (this==Temporal && term is "时间卷积" or "时序卷积网络" or "时间卷积网络"));
        string caveat=related?(Clarification.Length==0?"仅作原理参考，具体用法需核对原文。":Clarification):"";
        var source=hit??new WebPage(Topic,"内置参考",Title,Url,Summary);
        return source with {Term=term,Topic=Topic,Related=related,Local=hit==null,Detail=issue+caveat,Primer=Summary};
    }
}

internal sealed partial class PublicSearch
{
    private static string PaperExcerpt(string body)
    {
        body=Regex.Replace(body,@"(?:https?://|www\.)\S+"," ",RegexOptions.IgnoreCase);
        string full=Clean(body,12000);
        if(full.Length<=535)return full;
        // Keep the authors' method, not just an introductory problem statement
        // or a benchmark score near the end of the abstract.
        var method=Regex.Match(full,@"\b(?:we (?:present|propose|introduce|develop|describe)|our method|we switch|we design|this paper presents)\b",RegexOptions.IgnoreCase);
        int start=method.Success && method.Index>180?full.LastIndexOfAny(['.','!','?'],method.Index)+1:0;
        return Clean(full[start..],535);
    }

    internal static WebPage? FromAbstract(string term,string id,string html)
    {
        // Read only the identity, title and abstract of the exact requested
        // arXiv record. Ignore scripts, navigation and all links in the body.
        string Meta(string field)
        {
            var match=Regex.Match(html,@"<meta\s+property=""og:"+field+@"""\s+content=""([^""]{1,16000})""\s*/?>",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            return match.Success?WebUtility.HtmlDecode(match.Groups[1].Value):"";
        }
        var url="https://arxiv.org/abs/"+id;
        if(!Regex.IsMatch(Meta("url"),@"\A"+Regex.Escape(url)+@"(?:v[1-9]\d{0,2})?\z"))return null;
        string title=Clean(Meta("title"),160);
        string body=PaperExcerpt(Meta("description"));
        if(title.Length<4 || body.Length<42 || Regex.IsMatch(title,@"\b(?:withdrawn|retracted|retraction)\b",RegexOptions.IgnoreCase))return null;
        return new(term,"arXiv",title,url,body);
    }
}
