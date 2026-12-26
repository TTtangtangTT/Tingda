using System.Buffers;

namespace EchoDesk;

// Extract can return only names declared below. In particular, neither an
// unknown identifier nor a substring of a document is ever a search term.
internal static class PublicTerms
{
    private sealed record Entry(int Id, string Name, int Priority, bool Yolo);
    private sealed class Node
    {
        internal Dictionary<char, Node>? Next;
        internal Entry? Value;
    }

    private static readonly Node Root = new();
    private static readonly List<Entry> Entries = [];
    private static readonly Entry Yolo, Map, Sam;
    private static readonly SearchValues<char> Stops = SearchValues.Create("\r\n\u2028\u2029，。；！？、");
    private static readonly SearchValues<char> AddressChars = SearchValues.Create("@＠\\＼/／.．");
    private static readonly SearchValues<string> PrivateLabels = SearchValues.Create(
        ["密钥","秘钥","密码","令牌","口令","凭据","凭证","文件名","文件路径","文件地址","网址","邮箱","邮件地址",
         "api-key","api_key","apikey","api key","authorization","bearer ","access_key","access-key","accesskey",
         "access token","access_token","auth_token","accesstoken","client secret","secret","password","passwd",
         "token:","token=","token：","\"token\"","token =","token :","private key","filename","file name","filepath","mailto:",
         "key:","key：","key=","key =","\"key\"","pwd=","pwd:","pwd =","sk-proj-","sk-live-","ghp_","x-api-key"],
        StringComparison.OrdinalIgnoreCase);

    static PublicTerms()
    {
        Yolo=Add(16,"YOLO|You Only Look Once",true);
        // Version and size spelling variants are input aliases only.
        foreach (int version in new int[] {1,2,3,4,5,6,7,8,9,10,11,12,13,26})
        {
            string number=version.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var entry=Add(17,(version<11 ? "YOLOv" : "YOLO")+number,true);
            foreach (string separator in new[]{""," ","-","_"})
                foreach (string marker in new[]{"","v","v ","v-","的v","的 v","第","的第"})
                    Alias(entry,"yolo"+separator+marker+number);
        }
        Add(17,"YOLOX|yolo-x|yolo x",true);
        Add(17,"YOLOE|yolo-e|yolo e",true);
        Add(17,"YOLO-NAS|yolonas|yolo nas",true);
        Add(17,"YOLO-World|yoloworld|yolo world",true);
        Map=Add(12,"mAP|mean average precision|平均精度均值|平均精度平均值|map50|map50-95",false);
        Sam=Add(15,"SAM|Segment Anything Model|segment anything",false);

        // More specific models and techniques outrank broad fields of study.
        Group(15,
            "RT-DETR|rtdetr|rt detr|rt-detrv2|rt-detr-v2|rtdetrv2","DETR","Faster R-CNN|faster rcnn|faster-rcnn",
            "Mask R-CNN|mask rcnn|mask-rcnn","U-Net|unet|u net","U-Net++|unet++|u net++","DeepLabv3+|deeplab v3+",
            "DeepLabv3|deeplab v3","SegFormer","Swin Transformer|swin-transformer","Vision Transformer|vit|视觉变换器",
            "Transformer|transformers","ResNet|resnet18|resnet34|resnet50|resnet101|resnet152|resnet-18|resnet-34|resnet-50|resnet-101|resnet-152|残差网络",
            "MobileNet|mobilenetv2|mobilenetv3","EfficientNet","SAM 2|sam2|sam-2|Segment Anything 2|Segment Anything Model 2",
            "DeepSORT|deep sort","ByteTrack","OpenCV|open cv","PyTorch|py torch","TensorFlow|tensor flow",
            "ONNX Runtime|onnxruntime","TensorRT","CUDA","XGBoost","LightGBM","CatBoost",
            "BERT","RoBERTa","LSTM|长短期记忆网络","GPT-4|gpt4","LoRA|低秩适配","QLoRA",
            "检索增强生成|rag|retrieval augmented generation|retrieval-augmented generation",
            "Sentinel-1|sentinel 1|sentinel1|哨兵一号|哨兵1号","Sentinel-2|sentinel 2|sentinel2|哨兵二号|哨兵2号",
            "Landsat|landsat 8|landsat 9|landsat8|landsat9","Google Earth Engine|谷歌地球引擎","GDAL","ArcGIS","QGIS");
        Group(12,
            "ONNX","非极大值抑制|非极大抑制|nms|non-maximum suppression|non maximum suppression",
            "交并比|iou|intersection over union","特征金字塔网络|fpn|feature pyramid network",
            "注意力机制|attention mechanism","自注意力机制|self-attention|self attention","多头注意力|multi-head attention",
            "卷积神经网络|cnn|convolutional neural network","循环神经网络|rnn|recurrent neural network",
            "图神经网络|gnn|graph neural network","生成对抗网络|gan|generative adversarial network",
            "随机森林|random forest","支持向量机|svm|support vector machine","逻辑回归|logistic regression",
            "线性回归|linear regression","决策树|decision tree","K-means|kmeans|k means|k均值聚类",
            "主成分分析|pca|principal component analysis","梯度下降|gradient descent","反向传播|backpropagation",
            "交叉验证|cross validation|cross-validation","消融实验|ablation study","迁移学习|transfer learning",
            "对比学习|contrastive learning","知识蒸馏|knowledge distillation","数据增强|data augmentation",
            "过拟合|overfitting","正则化|regularization","批归一化|batch normalization","模型量化|model quantization",
            "参数高效微调|peft","向量数据库|vector database","向量检索|vector search","语义检索|semantic search",
            "OCR|光学字符识别","图像配准|image registration","点云分割|point cloud segmentation",
            "NDVI|归一化植被指数|normalized difference vegetation index","NDWI|归一化水体指数",
            "合成孔径雷达|sar|synthetic aperture radar","InSAR|干涉合成孔径雷达","LiDAR|激光雷达",
            "高光谱遥感|hyperspectral remote sensing","多光谱遥感|multispectral remote sensing",
            "遥感影像|遥感图像|remote sensing image|remote sensing imagery","变化检测|change detection",
            "土地覆盖分类|land cover classification","地理信息系统|gis|geographic information system");
        Group(9,
            "目标检测|物体检测|object detection","小目标检测|small object detection","图像分割|image segmentation",
            "语义分割|semantic segmentation","实例分割|instance segmentation","目标跟踪|object tracking",
            "图像分类|image classification","姿态估计|pose estimation","自然语言处理|nlp|natural language processing",
            "大语言模型|大规模语言模型|llm|llms|large language model","强化学习|reinforcement learning",
            "深度学习|deep learning","机器学习|machine learning","计算机视觉|computer vision","遥感|remote sensing");

        Group(14,
            "Spring Boot|springboot|spring-boot","Spring Cloud|springcloud","Spring MVC|springmvc","Spring Framework|spring框架",
            "MyBatis|mybatis-plus","JVM|java虚拟机|java virtual machine","JavaScript|java script","TypeScript",
            "Node.js|nodejs","Vue.js|vuejs|vue|vue3","React.js|reactjs|react框架","Next.js|nextjs",
            "ASP.NET Core|aspnet core",".NET|dotnet|.net core","FastAPI","Django","Flask","gRPC|g-rpc",
            "MySQL","PostgreSQL|postgres","SQLite","SQL Server|sqlserver","MongoDB","Redis","Elasticsearch|elastic search",
            "Apache Kafka|kafka","RabbitMQ|rabbit mq","RocketMQ","Nginx","Docker|dockerfile","Kubernetes|k8s",
            "Apache Flink|flink","Apache Spark|spark框架","Hadoop","HDFS","Prometheus","Grafana","Jenkins","GitLab CI");
        Group(11,
            "Python","Java","C++|cpp|c++11|c++14|c++17|c++20|c++23","C#|csharp","Golang|go语言","Rust语言|rust programming",
            "Linux","Git","SQL","HTTP|http协议","HTTPS","TCP|tcp协议","UDP","WebSocket|web socket","RESTful API|rest api",
            "CI/CD|持续集成与持续交付","TCP/IP","OAuth 2.0|oauth2|oauth 2","JWT|json web token",
            "微服务|微服务架构|microservices|microservice architecture","负载均衡|load balancing","服务熔断|circuit breaker",
            "消息队列|message queue","分布式锁|distributed lock","分布式事务|distributed transaction",
            "最终一致性|eventual consistency","数据库事务|database transaction","事务隔离级别|transaction isolation level",
            "联合索引|复合索引|composite index","倒排索引|inverted index","B+树|b+ tree|b+tree","红黑树|red-black tree",
            "哈希表|散列表|hash table|hashtable","布隆过滤器|bloom filter","缓存穿透","缓存击穿","缓存雪崩",
            "线程池|thread pool","垃圾回收机制|garbage collection","死锁|deadlock","乐观锁|optimistic locking",
            "悲观锁|pessimistic locking","依赖注入|dependency injection","单例模式|singleton pattern",
            "动态规划|dynamic programming","二分查找|binary search","快速排序|quicksort|quick sort",
            "深度优先搜索|depth-first search","广度优先搜索|breadth-first search","最短路径算法|shortest path algorithm");
    }

    private static void Group(int priority, params string[] terms)
    {
        foreach (var item in terms) Add(priority,item,false);
    }

    private static Entry Add(int priority,string spec,bool yolo)
    {
        var aliases=spec.Split('|');
        var item=new Entry(Entries.Count,aliases[0],priority,yolo);
        Entries.Add(item);
        foreach (var alias in aliases) Alias(item,alias);
        return item;
    }

    private static void Alias(Entry term,string spelling)
    {
        var node=Root;
        foreach (char c in spelling)
        {
            char key=Fold(c);
            node.Next ??= new();
            if (!node.Next.TryGetValue(key,out var next)) node.Next[key]=next=new Node();
            node=next;
        }
        node.Value=term;
    }

    // Exact match only: aliases and manually typed names are not trusted
    // canonical terms, even if they contain a public term as a substring.
    internal static bool IsCanonical(string term)
    {
        foreach (var entry in Entries) if (entry.Name==term) return true;
        return false;
    }

    internal static string[] Extract(IEnumerable<string> passages,int limit,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (limit<=0) return [];
        var hits=new int[Entries.Count];
        var first=new int[hits.Length];
        int count=0;
        bool specific=false;
        bool Record(Entry entry)
        {
            if (hits[entry.Id]++==0) first[entry.Id]=count++;
            if (entry.Yolo && entry!=Yolo) specific=true;
            return false;
        }
        Func<Entry,bool> visit=Record;
        foreach (var text in passages)
        {
            ct.ThrowIfCancellationRequested();
            Scan(text,visit,null,ct);
        }
        ct.ThrowIfCancellationRequested();
        // Cap repetition: a page footer or many generic keywords should not
        // displace a single mention of the model used in the project.
        return Entries.Where(t=>hits[t.Id]>0 && !(specific && t==Yolo))
            .OrderByDescending(t=>t.Priority + 2*Math.Log2(Math.Min(8,hits[t.Id])))
            .ThenBy(t=>first[t.Id]).Take(limit).Select(t=>t.Name).ToArray();
    }

    internal static bool Matches(string term,string text)
    {
        if (string.IsNullOrWhiteSpace(term) || string.IsNullOrEmpty(text)) return false;
        term=term.Trim();
        var wanted=Find(term,0,out var length);
        if (wanted==null || length!=term.Length)
            return Scan(text,null,term,default); // user-entered terms never join the catalog
        bool general=false,otherVersion=false;
        bool Match(Entry entry)
        {
            if (entry==wanted || (wanted==Yolo && entry.Yolo)) return true;
            if (wanted.Yolo && entry.Yolo)
            {
                if (entry==Yolo) general=true;
                else otherVersion=true;
            }
            return false;
        }
        return Scan(text,Match,null,default) || (general && !otherVersion);
    }

    private static bool Scan(ReadOnlySpan<char> text,Func<Entry,bool>? visit,string? manual,CancellationToken ct)
    {
        while (!text.IsEmpty)
        {
            ct.ThrowIfCancellationRequested();
            int end=text.IndexOfAny(Stops);
            var clause=end<0 ? text : text[..end];
            text=end<0 ? default : text[(end+1)..];
            if (clause.IsEmpty || Private(clause,ct)) continue;
            if (manual!=null)
            {
                int at=0;
                while (at<clause.Length)
                {
                    int relative=clause[at..].IndexOf(manual,StringComparison.OrdinalIgnoreCase);
                    if (relative<0) break;
                    at+=relative;
                    if (Boundaries(clause,at,at+manual.Length)) return true;
                    at++;
                }
                continue;
            }
            int nextCheck=0;
            for (int i=0;i<clause.Length;i++)
            {
                if (i>=nextCheck) { ct.ThrowIfCancellationRequested(); nextCheck=i+2048; }
                var found=Find(clause,i,out int length);
                if (found==null) continue;
                if (visit!(found)) return true;
                i+=length-1;
            }
        }
        return false;
    }

    // A path or credential can contain spaces and several real product names.
    // Drop its whole clause, including text on either side of the marker.
    private static bool Private(ReadOnlySpan<char> s,CancellationToken ct)
    {
        if (s.ContainsAny(PrivateLabels)) return true;
        int i=0;
        while (i<s.Length)
        {
            ct.ThrowIfCancellationRequested();
            int found=s[i..].IndexOfAny(AddressChars);
            if (found<0) break;
            i+=found;
            char c=Fold(s[i]);
            // mAP@0.5 is a detector metric, not an e-mail address.
            if (c=='@' && i+1<s.Length && char.IsAsciiDigit(s[i+1]) &&
                s[..i].EndsWith("mAP",StringComparison.Ordinal) && Boundaries(s,i-3,i))
            {
                int end=i+1;
                while (end<s.Length && (char.IsAsciiDigit(s[end]) || s[end] is '.' or ':' or '-')) end++;
                if (end<s.Length && Identifier(s[end])) return true;
            }
            else if (c=='/')
            {
                if (!(Around(s,i,"tcp","ip") || Around(s,i,"ci","cd") ||
                    (i>0 && i+1<s.Length && char.IsWhiteSpace(s[i-1]) && char.IsWhiteSpace(s[i+1])))) return true;
            }
            else if (c=='.')
            {
                if (i+1<s.Length && char.IsAsciiLetter(Fold(s[i+1])) &&
                    !Around(s,i,"node","js") && !Around(s,i,"vue","js") && !Around(s,i,"react","js") &&
                    !Around(s,i,"next","js") && !Around(s,i,"asp","net") && !Around(s,i,"","net")) return true;
            }
            else return true;
            i++;
        }
        return false;
    }

    private static bool Around(ReadOnlySpan<char> s,int at,string before,string after) =>
        s[..at].EndsWith(before,StringComparison.OrdinalIgnoreCase) && s[(at+1)..].StartsWith(after,StringComparison.OrdinalIgnoreCase)
        && Boundaries(s,at-before.Length,at+1+after.Length);

    private static char Fold(char c)
    {
        if (c is >= '\uff01' and <= '\uff5e') c=(char)(c-0xfee0);
        return c switch {
            >= 'A' and <= 'Z' => (char)(c+32),
            '‐' or '‑' or '‒' or '–' or '—' or '−' => '-',
            '\u00a0' or '\u3000' or '\t' => ' ',
            _ => c
        };
    }

    private static bool Identifier(char c) => char.IsAsciiLetterOrDigit(Fold(c)) || Fold(c)=='_';
    private static bool Boundaries(ReadOnlySpan<char> s,int start,int end)
    {
        if (start>0 && Fold(s[start])<128 &&
            (Identifier(s[start-1]) || (Fold(s[start-1])=='-' && start>1 && Identifier(s[start-2])))) return false;
        if (end<s.Length && Fold(s[end-1])<128 &&
            (Identifier(s[end]) || (Fold(s[end])=='-' && end+1<s.Length && Identifier(s[end+1])))) return false;
        return true;
    }

    private static Entry? Find(ReadOnlySpan<char> s,int start,out int length)
    {
        length=0;
        Entry? best=null;
        var node=Root;
        for (int i=start;i<s.Length && node.Next!=null;i++)
        {
            char c=Fold(s[i]);
            if (!node.Next.TryGetValue(c,out node)) break;
            if (c==' ') while (i+1<s.Length && Fold(s[i+1])==' ') i++;
            if (node.Value is not { } entry) continue;
            int end=i+1;
            // Lowercase "map" and the common given name "Sam" are not
            // enough evidence for an automatic lookup.
            if (end-start==3 && (entry==Map || entry==Sam) && !s[start..end].SequenceEqual(entry.Name)) continue;
            if (entry==Yolo && LooksVersioned(s[end..])) continue;
            if (entry.Yolo && entry!=Yolo) end=WithSize(s,end);
            if (!Boundaries(s,start,end)) continue;
            best=entry;
            length=end-start;
        }
        return best;
    }

    private static bool LooksVersioned(ReadOnlySpan<char> rest)
    {
        int i=0;
        while (i<rest.Length && Fold(rest[i])==' ') i++;
        if (i<rest.Length && rest[i]=='的') i++;
        while (i<rest.Length && Fold(rest[i])==' ') i++;
        if (i<rest.Length && Fold(rest[i]) is 'v' or '第') i++;
        while (i<rest.Length && Fold(rest[i])==' ') i++;
        return i<rest.Length && char.IsAsciiDigit(Fold(rest[i]));
    }

    private static int WithSize(ReadOnlySpan<char> s,int end)
    {
        int i=end;
        if (i<s.Length && Fold(s[i]) is '-' or '_' or ' ') i++;
        if (i<s.Length && "nsmlxtcbew".Contains(Fold(s[i])))
        {
            i++;
            if (i<s.Length && Fold(s[i])=='6') i++;
            if (i==s.Length || !Identifier(s[i])) end=i;
        }
        foreach (var suffix in TaskSuffixes)
        {
            if (end+suffix.Length>s.Length) continue;
            int j=0;
            while (j<suffix.Length && Fold(s[end+j])==suffix[j]) j++;
            if (j==suffix.Length) return end+j;
        }
        return end;
    }

    private static readonly string[] TaskSuffixes = ["-tiny","-seg","-obb","-pose","-cls","-detect","-world","-worldv2"];
}
