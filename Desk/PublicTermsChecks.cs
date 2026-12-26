#if VERIFICATION
namespace EchoDesk;

internal static class PublicTermsChecks
{
    internal static void Run(Action<string> log)
    {
        int checks=0;
        void Check(bool pass,string name)
        {
            if (!pass) throw new InvalidOperationException("Public-term regression: "+name);
            checks++;
        }
        static string[] Terms(string text) => PublicTerms.Extract([text],100,default);
        static bool Match(string term,string text) => PublicTerms.Matches(term,text);
        foreach (var (sample,want) in new[]{
            ("yolo","YOLO"),("YOLOv1","YOLOv1"),("YOLO v2","YOLOv2"),("YOLOv3-tiny","YOLOv3"),
            ("YOLO-v4","YOLOv4"),("yolov5s6","YOLOv5"),("YOLOv6m","YOLOv6"),("YOLOv7x","YOLOv7"),
            ("Yolo v8n-seg","YOLOv8"),("YOLO  V 8s","YOLOv8"),("YOLO8-L","YOLOv8"),("YOLOv9c","YOLOv9"),
            ("YOLO V8 N","YOLOv8"),("YOLO 的 v5","YOLOv5"),("YOLO第8","YOLOv8"),("mAP","mAP"),
            ("yolo-10","YOLOv10"),("YOLOv11n-obb","YOLO11"),("yolo 11","YOLO11"),("YOLO12x","YOLO12"),
            ("YOLOv13s","YOLO13"),("YOLO26n-pose","YOLO26"),("ＹＯＬＯｖ８Ｎ","YOLOv8"),
            ("YOLOX","YOLOX"),("YOLO-World","YOLO-World"),("yolo nas","YOLO-NAS"),("YOLOE","YOLOE"),
            ("RT‑DETR","RT-DETR"),("rtdetr","RT-DETR"),("U Net","U-Net"),("UNet++","U-Net++"),
            ("transformer","Transformer"),("视觉变换器","Vision Transformer"),("支持向量机","支持向量机"),
            ("NDVI","NDVI"),("哨兵二号","Sentinel-2"),("Random Forest","随机森林"),
            ("SAM","SAM"),("Segment Anything Model","SAM"),("sam2","SAM 2"),("Segment Anything 2","SAM 2"),
            ("PyTorch","PyTorch"),("检索增强生成","检索增强生成"),("k8s","Kubernetes"),("SpringBoot","Spring Boot"),
            ("Kafka","Apache Kafka"),("postgres","PostgreSQL"),("Node.js","Node.js"),("C++17","C++"),
            ("JavaScript","JavaScript"),("C#","C#"),("ASP.NET Core","ASP.NET Core"),("CI/CD","CI/CD")
        })
        {
            string body="采用"+sample+"模型。";
            Check(Terms(body).SequenceEqual([want]) && PublicTerms.IsCanonical(want),"canonical "+want);
            Check(Match(want,body) && Match(sample,"介绍一下"+want+"。"),"alias "+want);
        }
        Check(Terms("我们的yolo模型").SequenceEqual(["YOLO"]) &&
            Terms("Yolo v8和RT-DETR").SequenceEqual(["YOLOv8","RT-DETR"]),"Chinese adjacent English");
        Check(Terms("yolo和YOLOv8n，YOLOv8s和YOLO11。").SequenceEqual(["YOLOv8","YOLO11"]),"specifics replace general");
        Check(Match("YOLO","为何选用YOLOv5s？") && Match("YOLOv8","我们的YOLO模型有什么优势？"),"family matching");
        Check(!Match("YOLOv5","Yolo v8s") && !Match("YOLOv8","YOLOv5的YOLO架构"),"version isolation");
        Check(Match("YOLO11","比较YOLOv5与YOLO11的速度。") && !Match("YOLOv8","对比YOLOv5与YOLO11。"),"multiple versions");
        Check(!Match("YOLOv8","你为什么选择 YOLO 的 v5 版本？") && !Match("YOLOv8","YOLO v44 版本呢？"),"qualified generic");
        Check(Terms("YOLOv8的mAP@0.5:0.95是多少？").SequenceEqual(["YOLOv8","mAP"]),"detector metric");
        Check(Match("Pilot-X2","介绍pilot-x2的取舍") && !Match("Pilot-X2","pilot-x23") &&
            !Match("Pilot-X2","MyPilot-X2") && !Match("Pilot-X2","pilot-x2_internal"),"manual term boundaries");
        Check(Terms("项目代号 Pilot-X2，内部方案 DeltaWidget，联系人某某。").Length==0,"unknown terms stay local");
        Check(!PublicTerms.IsCanonical("yolov8n") && !PublicTerms.IsCanonical("Private-YOLOv8") &&
            !PublicTerms.IsCanonical("YOLOv8 ") && PublicTerms.IsCanonical(".NET"),"exact catalog membership");
        Check(Terms("我们使用语义分割、目标检测、ResNet50、遥感。目前采用的模型叫 YOLOv8n。")[0]=="YOLOv8","specificity");
        Check(PublicTerms.Extract(["Python Python","Python Java Java","Redis"],1,default).SequenceEqual(["Python"]),"frequency and limit");
        Check(PublicTerms.Extract(["YOLOv8"],0,default).Length==0,"zero limit");
        foreach (string hidden in new[]{
            "C:\\测试目录\\YOLO v8\\Redis 项目.docx", @".\Transformer\YOLOv5", "/home/YOLOv8/weights",
            "《YOLOv5 与 U-Net 模型对照.xlsx》","文件名：YOLO11 论文","附件 YOLOv8.pt","YOLOv8实验结果.pdf",
            "https://example.invalid/YOLOv8?page=Redis#Transformer","www.yolov5.invalid","yolo@redis.invalid",
            "YOLOv8@mock.invalid","example.invalid?topic=YOLOv8","file:///yolov8/Transformer",
            "API Key: YOLOv8","client_secret=Transformer","authorization: Bearer YOLOv8",
            "access_token = YOLO v8","密钥为“YOLO11”","password: Redis","sk-proj-YOLOv8","key_YOLOv8",
            "MyYoloV8Model","YOLOv8_TEST","my-private-redis-service","YOLOv88","YOLOv5confidential","YOLO v8_secret",
            "key=YOLOv8","pwd:Redis","https://example.invalid/search?q=demo,x=YOLOv8","mAP@2example.invalid",
            "代码。论文。项目。技术方案。优化。AI。接口。系统。平台。算法。模型。",
            "Please go to the map and react to this message. Run a test and send the result.","Sam brought a map to the meeting."
        })
            Check(Terms(hidden).Length==0 && !Match("YOLO",hidden),"private or nontechnical input");
        Check(Terms("示例 YOLOv5.doc；邮件 Redis@example.invalid。\n项目采用YOLOv8并部署到K8s。")
            .SequenceEqual(["YOLOv8","Kubernetes"]),"resume after private fields");
        using var source=new CancellationTokenSource();
        IEnumerable<string> Cancel()
        {
            yield return "YOLOv8";
            source.Cancel();
            yield return "YOLOv5";
        }
        try
        {
            PublicTerms.Extract(Cancel(),2,source.Token);
            Check(false,"cancellation");
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { checks++; }
        log($"PASS {checks} public-term checks: fixed names, aliases, version selection, privacy, ranking and cancellation");
    }
}
#endif
