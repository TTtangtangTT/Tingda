using System.Diagnostics;
using System.Text;
using EchoDesk;
using static System.Console;

OutputEncoding = Encoding.UTF8;
int checks = 0, failures = 0;
void Check(bool ok, string label)
{
    checks++;
    if (!ok) { failures++; WriteLine("FAIL " + label); }
}
const string goal = "项目目标是解决城市高峰期配送路线拥堵问题，为快递员提供实时路径推荐。";
const string role = "本人独立实现了候选路线排序，主导上线监控和灰度回滚，前端由其他同事负责。";
const string stack = "技术栈包括 Python、FastAPI、Redis 和 PostgreSQL，移动端使用 Kotlin。";
const string method = "方案采用双向图搜索，在候选路径上结合实时路况做分段排序。";
const string metric = "压测结果显示端到端响应时间从 240 毫秒缩短至 85 毫秒，降幅为 64.6%。";
const string limit = "现阶段仅覆盖主城区，郊区道路的实时信息尚未接入，后续需要补充夜间样本。";
var documents = new ProjectDocument[]{
    new("立项书.docx", [new("第 1 段", goal),new("第 2 段","立项时间 2024 年 3 月，团队共 6 人。")]),
    new("工作清单.txt", [new("第 5 行",role),new("第 6 行","其他同事负责客户关系，团队负责人组织周会。")]),
    new("工程实现.md", [new("2.1 依赖",stack),new("2.2 核心",method)]),
    new("一期压测.xlsx",[new("服务端 · 行 12",metric),new("性能 · 行 17","吞吐量从每秒 300 请求提高到每秒 1200 请求，QPS 提高 300%。")]),
    new("待办事项.pptx", [new("第 16 页",limit),new("第 17 页","人员计划和预算讨论安排在十月份，成本降低 35%。")]),
    new("噪音.txt",[new("1","延迟开会如何审批，考勤时延成因，讨论时延问题未得结论。"),new("2","感知系统的数据集准确率提升至 97.0%，该组件由供应商负责。"),new("3","参考文献和背景资料已经归档，无需补充。")]),
    new("重复摘要.pdf",[new("第 4 页",metric),new("第 7 页",metric.Replace(" ",""))]),
    new("engineering.pdf",[new("p.1","We built a lightweight offline map for the delivery team. My role was to implement route ranking and own rollbacks."),new("p.2","The pilot was limited to one city. No rural paths have been surveyed yet.")])
};
var idx = ProjectIndex.Create(documents,default);
void Trace(string question, string keyword, bool top=true)
{
    var evidence = idx.Search(question, 620, 6);
    WriteLine($"{question} -> {string.Join(" / ",evidence.Select(e=>e.File+"·"+e.Location))}");
    bool ok = keyword.Length == 0 ? evidence.Length==0 :
        (top?evidence.Take(1):evidence).Any(e=>e.Text.Contains(keyword,StringComparison.OrdinalIgnoreCase));
    Check(ok,$"{question}: expected [{keyword}], actual [{string.Join('|',evidence.Select(e=>e.Text))}]");
}
Trace("你的项目做了什么？","路径推荐");
Trace("你的项目做的是什么？","路径推荐");
Trace("请简述项目的背景","拥堵");
Trace("你负责哪一部分？","候选路线");
Trace("你在项目中具体做了什么？","候选路线");
Trace("能讲一下你个人的贡献吗？","候选路线");
Trace("时延降低多少？","85 毫秒");
Trace("API 平均延时减少了多少？","85 毫秒");
Trace("有什么不足？","郊区");
Trace("你们还有哪些地方有待改进？","郊区");
Trace("这个方案有什么不足？","郊区");
Trace("你觉得目前最大的局限在哪里？","郊区");
Trace("你们用了什么技术栈？","FastAPI");
Trace("请说明这个项目用的具体方法。","双向图");
Trace("QPS 到了多少？","1200");
Trace("精度怎么样？","97.0");
Trace("在工程实现.md里，移动端使用什么框架？","Kotlin");
Trace("按一期压测.xlsx，吞吐量如何变化？","1200");
Trace("一期压测的响应时间优化了多少？","85 毫秒");
Trace("工作清单.txt 里说了什么？","候选路线");
Trace("请概括重复摘要.pdf第 7 页的内容","85毫秒");
Trace("What is on slide 16 in 待办事项.pptx?","郊区");
Trace("请问 engineering.pdf 第 2 页说了什么？","rural");
Trace("What was your role?","route ranking");
Trace("What did you do on the project?","route ranking");
Trace("What are the limitations?","city");
Trace("By how much did latency improve?","85 毫秒");
Trace("今天晚饭吃什么？","");
Trace("澳大利亚的首都是哪座城市？","");
Trace("请解释核聚变反应堆的原理？","");
Trace("Who wrote Pride and Prejudice?","");
Trace("比特币有哪些不足？","");
Trace("介绍一下人类基因组项目。","");
Trace("火星到地球的通信延迟是多少？","");
Trace("一期压测.xlsx 里面提到过加纳首都吗？","");
Trace("怎么做蛋炒饭？","");
Trace("排序算法中的时间复杂度是什么？","");
Trace("你怎么看待最近的房地产市场？","");
var over = idx.Overview(750,6);
WriteLine("Overview " + string.Join("|",over.Select(e=>e.File+":"+e.Text)));
Check(over.Select(x=>x.File).Distinct().Count()>=4,"overview diversity");
foreach(string key in new[]{"拥堵","候选路线","FastAPI","双向图","85 毫秒","郊区"})
    Check(over.Any(e=>e.Text.Contains(key)),"overview "+key);
Check(idx.Search("时延降低多少？",620,8).Count(e=>e.Text.Contains("64.6"))==1,"dedup identical whitespace");
Check(idx.Search("你负责哪一部分？",620,8).All(e=>!e.Text.Contains("供应商") && !e.Text.StartsWith("其他同事")),"distinguish individual contributions");
Check(idx.Search("工程实现.md 中的技术栈",500,4).All(e=>e.File=="工程实现.md"),"file restriction");
Check(idx.Search("时延降低多少？",50,1).Single().Location=="服务端 · 行 12","exact location");
var fig = ProjectIndex.Create([
    new("预测.docx",[new("第 2 段","预期目标是响应延迟降低至 27ms，预计节省日常开销 36%。")]),
    new("实测.xlsx",[new("工作表结果 · 第 2–5 行","阶段 | 环境 | P95响应时间（单位毫秒） | CPU | 内存\n优化前 | 生产环境 | 480 | 40% | 10GB\n优化后 | 生产环境 | 135 | 50% | 4GB")]),
    new("ai.md",[new("第 1 行","数字化会议系统的设计注意事项。")]),
    new("training-plan.md",[new("第 1 行","Training used 25000 labeled samples. Batch size was 64.")])],default);
Check(fig.Search("P95 时延是多少？",500,2).FirstOrDefault()?.Text.Contains("135")==true,"retain spreadsheet header and figures");
Check(fig.Search("时延降低多少？",500,2).FirstOrDefault()?.File=="实测.xlsx","actual over planned");
Check(fig.Search("How many training samples were used?",320,2).FirstOrDefault()?.File=="training-plan.md","avoid file substring false positive");
var conflict = ProjectIndex.Create([
    new("试点.csv",[new("第 1—2 行","一期试验压测的端到端响应时间从 301 毫秒降至 10")]),
    new("复核.csv",[new("第 1—2 行","一期试验压测的端到端响应时间从 301 毫秒降至 100")])],default);
Check(conflict.Search("时延降了多少？",500,3).Length==2,"preserve distinct figures");
var exact = ProjectIndex.Create([new("系统验收.pdf",[new("第 1 页","P95 响应时间从 240 毫秒降至 85 毫秒。")])],default);
foreach (string question in new[]{"答辩.pptx 的 P95 时延降低多少？","根据系统验收.xlsx，P95 时延降低多少？",
        "《年度 系统验收.pdf》的 P95 呢？","请根据 “支付系统验收.pdf” 说明 P95 响应时间。","结算助手.py 中的 P95 是多少？",
        "见《年度 验收 2026.pdf》，P95 多少？","系统验收.pdf 与未提供的答辩.pptx 的 P95 有何区别？",
        "支付系统 P95 时延降低多少？","请问支付系统的时延降低了多少？","仓储平台的 P95 响应时间降低了多少？",
        "P99 响应时间是多少？","系统验收.pdf 第 1 页 P99 响应时间？","TP99 的时延？","第 99 百分位响应时间是多少？"})
    Check(exact.Search(question,500,4).Length==0,"no unrelated evidence: "+question);
foreach (string question in new[]{"请介绍系统验收.pdf","系统验收.PDF里的 P95 降低多少？","订单查询的时延降低了多少？",
        "这个系统的时延怎么样？","请问当前系统 P95 时延？","整个项目的延迟变化？","第95百分位响应时间？"})
    Check(exact.Search(question,500,4).FirstOrDefault()?.File=="系统验收.pdf","preserve valid question: "+question);
var scoped = ProjectIndex.Create([
    new("系统验收.pdf",[new("第 2 页","P95 响应时间从 240 毫秒降至 85 毫秒。")]),
    new("年度 系统验收 2026.pdf",[new("第 1 页","P95 响应时间从 220 毫秒降至 70 毫秒。"),new("第 2 页","P95 响应时间从 280 毫秒降至 90 毫秒。")]),
    new("支付验收.pdf",[new("第 2 页","P95 响应时间从 290 毫秒降至 75 毫秒。")]),
    new("指标表.xlsx",[new("工作表 1","P99.9 响应时间降至 123 毫秒。"),new("工作表 2","第99百分位响应时间降至 102 毫秒。")])],default);
Check(scoped.Search("见《年度 系统验收 2026.pdf》第2页，P95 降低多少？",500,4) is [{Location:"第 2 页",File:"年度 系统验收 2026.pdf"}],"spaces and page in file restriction");
Check(scoped.Search("支付系统 P95 时延降低多少？",500,4) is [{File:"支付验收.pdf"}],"business identified by file");
Check(scoped.Search("P99 响应时间？",500,4) is [{Location:"工作表 2"}],"P99 alias excludes P99.9 and P95");
Check(scoped.Search("P99.9 响应时间？",500,4) is [{Location:"工作表 1"}],"P99.9 excludes P99 and P95");
Check(scoped.Search("P95 与 P99 响应时间？",500,10).Any(e=>e.Location=="工作表 2"),"multiple percentiles");
var shared = ProjectIndex.Create([new("统一测试.pdf", [
    new("第 1 页","库存系统 P95 响应时间从 240 毫秒降至 85 毫秒。"),
    new("第 2 页","支付系统 P95 响应时间从 210 毫秒降至 55 毫秒。"),
    new("第 3 页","发布方案采用 Next.js 开发管理页面。")])],default);
Check(shared.Search("支付系统 P95 时延降低多少？",500,4) is [{Location:"第 2 页"}],"same file different business");
Check(shared.Search("请问库存系统 P95 时延降低多少？",500,4) is [{Location:"第 1 页"}],"same file reverse business");
Check(shared.Search("Next.js 做什么？",500,4).FirstOrDefault()?.Location=="第 3 页","framework is not a file");
var sharedScope = ProjectIndex.Create([new("设计.pdf",[new("第 1 页","本项目旨在改进支付系统的交易流程。")]),
    new("压测.xlsx",[new("工作表 A","P95 响应时间从 240 毫秒降至 85 毫秒。")])],default);
Check(sharedScope.Search("支付系统 P95 时延降低多少？",500,4) is [{File:"压测.xlsx"}],"do not lose standalone table");
var shortBudget=ProjectIndex.Create([new("摘录.pdf",[new("第 1 页","P95 响应时间从 240 毫秒降至 85 毫秒，经过多次重复测试，P99 响应时间为 102 毫秒。")])],default);
Check(shortBudget.Search("P99 响应时间？",24,1) is [var targeted] && targeted.Text.Contains("P99") && !targeted.Text.Contains("P95"),"percentile survives clipping");
var misleadingTitle = ProjectIndex.Create([new("P99.pdf",[new("第 1 页","P95 响应时间为 100 毫秒。")])],default);
Check(misleadingTitle.Search("P99 响应时间？",500,4).Length==0,"a metric is not a file stem");
Check(misleadingTitle.Search("P99.pdf 里 P99 响应时间？",500,4).Length==0,"explicit file must not erase metric");
Check(misleadingTitle.Search("P99.pdf 里 P95 响应时间？",500,4).Length==1,"explicit file may have different metric");
var numbers = ProjectIndex.Create([
    new("甲.csv",[new("1","端到端响应时间从 12.0 ms 降至 1.0 ms。")]),
    new("乙.csv",[new("2","端到端响应时间从 1.20 ms 降至 1.0 ms。")]),
    new("丙.csv",[new("3","端到端响应时间从 1.20ms 降至 1.0ms。")])],default);
Check(numbers.Search("响应时间降低了多少？",500,5).Length==2,"decimal point matters in search");
Check(numbers.Overview(500,5).Length==2,"decimal point matters in overview");
var signed = ProjectIndex.Create([new("指标表.csv",new[]{"+5%","-5%","5%","5","5‰"}.Select(n=>new DocumentPart(n,$"准确率变化为 {n}。")).ToArray())],default);
Check(signed.Search("准确率变化？",500,8).Length==5,"sign and percentage units matter");
var spaced=ProjectIndex.Create([new("表述.md",[new("附件","我 负 责 候 选 集 筛 选。"),new("示例代码","function RebuildRoadIndex(node) { return load(node); }")])],default);
Check(spaced.Search("你负责哪一块？",200,3).FirstOrDefault()?.Location=="附件","PDF spaced glyphs");
Check(spaced.Search("rebuildroadindex 函数的作用是什么？",150,3).FirstOrDefault()?.Location=="示例代码","case-insensitive identifier lookup");
var weird=ProjectIndex.Create([new("测试.md",[new("第 1 行",new string('序',230)+"🎯目标代码 OmegaNode 由张老师开发。"+new string('文',18000))])],default);
foreach(int n in new[]{1,8,16,24,35,48,200,225,234})
{
    var hit=weird.Search("OmegaNode 是什么",n,1).FirstOrDefault();
    Check(hit!=null && hit.Text.Length<=n && !char.IsLowSurrogate(hit.Text[0]) && !char.IsHighSurrogate(hit.Text[^1]),"surrogate safe, n="+n);
    if(n>16) Check(hit!=null && hit.Text.Contains("OmegaNode"),"focus near hard cut");
}
foreach(int n in new[]{-1,0,1,2,8,21,35,40,100,230,500,1300})
foreach(int k in new[]{-1,0,1,2,5,8})
foreach(Evidence[] list in new[]{idx.Overview(n,k),idx.Search("响应延迟降了多少？",n,k)})
{
    Check(list.Length<=Math.Max(0,k) && list.Sum(e=>e.Text.Length)<=Math.Max(0,n),"limits");
    Check(list.All(e=>e.Text.Length>0 && documents.Any(d=>d.Name==e.File && d.Parts.Any(p=>p.Location==e.Location && p.Text.Contains(e.Text,StringComparison.Ordinal)))),"exact source span");
}
var empty=ProjectIndex.Create([],default);
Check(empty.Overview(500,4).Length==0 && empty.Search("技术",500,3).Length==0, "empty");
try { ProjectIndex.Create(documents, new CancellationToken(true)); Check(false,"cancel not observed"); }
catch(OperationCanceledException){Check(true,"cancel observed");}
if (!args.Contains("--quick"))
{
    string late = new string('甲',700002) + "对照组唯一标签为霜华编码，F1达到0.914。" + new string('乙',96000);
    var lateIndex = ProjectIndex.Create([new("稀疏长文.md",[new("附录 A",late)])],default);
    var found=lateIndex.Search("霜华编码的指标是什么？",77,2);
    Check(found.Any(e=>e.Location=="附录 A" && e.Text.Contains("0.914")),"rare passage in unpunctuated long file");
    var huge=new List<ProjectDocument>();
    var fill=new Random(137);
    string[] words = "消息通知 纸张报价 周末安排 园区培训 文书资料 地区管理 物流表单 列车行程 工程记录 组会交流 学习计划 排序 顺序 辅助 测试 传感 环境安全 花草保养 清洁卫生 活动申请 文字编录 田园风景 票务计划 功能清单 登记流程 绩效考核 预算清单".Split();
    for(int i=0;i<200;i++)
    {
        var parts=new List<DocumentPart>();
        for(int page=0;page<5;page++)
        {
            var sb=new StringBuilder();
            while (sb.Length < 5000)
            {
                for(int k=0;k<13;k++) sb.Append(words[fill.Next(words.Length)]);
                sb.Append("记录编号").Append(fill.Next(100000,999999)).Append("。");
            }
            sb.Length=5000;
            if (i==199 && page==4)
            {
                string needle="云港隧道传感器部署方案改为端侧融合，核心服务的P95响应时间从689毫秒降低到44毫秒。";
                sb.Remove(4632,needle.Length).Insert(4632,needle);
            }
            parts.Add(new("第 " + (page+1) + " 页",sb.ToString()));
        }
        huge.Add(new($"项目归档{i:D3}.pdf",parts.ToArray()));
    }
    long baseline=GC.GetTotalMemory(true);
    using (var cancel = new CancellationTokenSource(15))
    {
        try { ProjectIndex.Create(huge,cancel.Token); Check(false,"running cancellation"); }
        catch(OperationCanceledException) { Check(true,"running cancellation"); }
    }
    var sw=Stopwatch.StartNew();
    var full=ProjectIndex.Create(huge,default);
    long mem=GC.GetTotalMemory(true)-baseline;
    WriteLine($"Indexed {huge.Sum(d=>d.Length)} chars / {huge.Count} docs in {sw.ElapsedMilliseconds}ms; retained {mem/(1024*1024)}MiB.");
    string[] questions=["云港隧道传感器部署方式是什么？","时延究竟降低了多少？","P95延迟多少？","明天海王星背面会下雨吗？","项目归档083.pdf 有哪些内容？","绩效考核和活动申请如何登记？","请介绍一下你的项目。","预算清单是多少？"];
    foreach(string q in questions)
    {
        var times = new List<double>();
        Evidence[] latest=[];
        for(int i=0;i<14;i++)
        {
            sw.Restart();
            latest=full.Search(q,900,7);
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        WriteLine($"{q} -> {latest.FirstOrDefault()?.File}, median {times.Order().ElementAt(7):F2}ms, max {times.Max():F2}ms");
        Check(times.Order().ElementAt(7)<100,"performance "+q);
        if (q.Contains("隧道")||q.Contains("时延")||q.Contains("P95"))
            Check(latest.Length>0 && latest[0].Location=="第 5 页" && latest[0].Text.Contains("44毫秒"),"long rare evidence");
        if(q.Contains("海王星")) Check(latest.Length==0,"long unrelated");
    }
}
WriteLine($"Assertions {checks}, failures {failures}");
return failures==0?0:1;

namespace EchoDesk
{
    internal sealed record DocumentPart(string Location,string Text);
    internal sealed record ProjectDocument(string Name,DocumentPart[] Parts)
    {
        public int Length=>Parts.Sum(p=>p.Text.Length);
    }
}
