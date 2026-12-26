using System.Diagnostics;
using System.Globalization;
using System.Text;
using EchoDesk;
using static EchoDesk.AppCatalog;

// Offline regression tests. Process IDs, timestamps, paths and descriptions are
// synthetic. AppCatalog and PhraseTiming run without any device or ASR calls.
Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
int checks = 0, failed = 0;
string scenario = "";
void Check(bool pass, string detail)
{
    checks++;
    if (pass) return;
    failed++;
    if (failed <= 25) Console.WriteLine($"FAIL {scenario}: {detail}");
}
void Run(string name, Action body)
{
    scenario = name;
    int before = checks, errors = failed;
    try { body(); }
    catch (Exception e) { Check(false, e.ToString()); }
    Console.WriteLine($"{(errors == failed ? "PASS" : "FAIL")} {name} ({checks - before} checks)");
}

const string home = @"C:\Apps\Meeting";
const string second = @"D:\Apps\Meeting";
PlaybackApp App(int id, string exe = "wemeetapp", bool active = false, bool session = false,
    bool window = false, string directory = home, string description = "") =>
    new(id, exe, 134_000_000_000_000_000L + id, active, session || active, window,
        directory.Length == 0 ? "" : Path.Combine(directory, exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe : exe + ".exe"), description);

var nine = Enumerable.Range(101,9).Select(i => App(i, active:i==107, session:i==104, window:i==101)).ToArray();
var zoom = App(202, "Zoom.exe", active:true);
var edge = App(301, "msedge", active:true);
var music = App(401, "CloudMusic", active:true);
var idle = App(501, "Notepad", window:true);
Run("腾讯会议 9 个同名进程，只有一个活跃", () =>
{
    var list = Group(nine);
    Check(list.Count == 1, "one group");
    var g = list.Single();
    Check(g.Name == "腾讯会议" && g.Meeting && g.Primary && !g.Browser && g.UsingAudio, "friendly meeting label");
    Check(g.Members.Count == 9, "preserve all instances for continuity");
    Check(g.Targets is [{Id:107}], "choose hidden active session over window and silent session");
    Check(ReferenceEquals(Resolve(g,null),nine[6]), "unique active instance");
    Check(Resolve(g,nine[0]) == null && Resolve(g,nine[3]) == null, "cannot manually select inactive alternatives");
    Check(ReferenceEquals(Restore(list,null,true),g), "single active meeting suggestion");
    Check(Restore(list,null,false) == null, "no suggestion unless requested");
});

Run("静默、多窗口、纯后台与无效进程", () =>
{
    var sessions = new[]{App(1,window:true),App(2,session:true),App(3,session:true,window:true),App(4)};
    var silent = Group(sessions).Single();
    Check(silent.Targets is [{Id:3}] && !silent.UsingAudio, "one session with a window outranks silent helpers");
    Check(Resolve(Group(sessions.Where(x=>x.Id!=3)).Single(), null)?.Id == 2, "silent session outranks window only");
    Check(Resolve(Group([App(1,window:true),App(2,window:true),App(3)]).Single(),null)?.Id == 1, "stable window fallback");
    Check(Restore([silent],null,true) == silent, "a sole open conference can be selected before speech");
    var hidden = Group([App(1),App(2)]).Single();
    Check(hidden.Targets.Count == 0 && Resolve(hidden,null) == null, "background helpers cannot be selected");
    Check(Group([App(1,"helper"),App(2,"chrome"),App(3,"explorer")]).Count == 0, "omit unrelated idle helpers");
    Check(Group([App(0,active:true),App(-2,active:true),App(3,"  ",true),App(4,active:true) with {Started=0}]).Count == 0, "invalid identifiers");
    Check(Group([]).Count == 0 && Restore([],null,true)==null && Resolve(null,null)==null && Resolve(null,zoom)==null,"empty inputs");
});

Run("同一会议多路活跃音频与跨应用冲突", () =>
{
    var a = App(101,"WEMEETAPP.EXE",true);
    var b = App(108,"wemeet",true);
    var g = Group([App(102),a,b,a,App(110,session:true)]).Single();
    Check(g.Members.Count==4 && g.Targets.Count==2, "deduplicate identical process identities");
    Check(Resolve(g)?.Id==101, "automatic stable choice on tie");
    var louder = Group([a with { Peak=.008f }, b with { Peak=.56f }]).Single();
    Check(Resolve(louder)?.Id == 108, "louder active stream wins without a manual choice");
    Check(Resolve(Group([a with {Peak=float.NaN}, b with {Peak=.05f}]).Single())?.Id==108,"invalid meter reading ignored");
    Check(ReferenceEquals(Resolve(g,a),a) && ReferenceEquals(Resolve(g,b),b), "both choices work");
    Check(Resolve(g,zoom)==null && Resolve(g,App(102))==null, "foreign app and silent helper rejected");
    Check(ReferenceEquals(Restore([g],null,true),g), "recommend group");
    Check(Restore(Group([a,zoom,edge,music]),null,true)?.Name=="腾讯会议","prefer Tencent Meeting on tie");
    Check(Restore(Group([a,zoom with {Peak=.6f},edge with {Peak=.99f},music]),null,true)?.Name=="Zoom","active conference meter outranks name, music and browser");
    Check(Restore(Group([edge,music,idle]),null,true)==null,"no meeting");
    Check(Restore(Group([a,App(209,"Zoom",window:true),edge,music]),null,true)?.Name=="腾讯会议", "ignore browser, music and idle meeting");
});

Run("刷新、PID 复用与进程重启", () =>
{
    var old = Group(nine).Single();
    var p = nine[6];
    var updated = p with {HasWindow=true, Description="新状态"};
    var current = Group([updated,zoom]);
    var same = current.Single(g=>g.Name=="腾讯会议");
    Check(same.Continues(old) && old.Continues(same),"same instance and key");
    Check(ReferenceEquals(Restore(current,old,false),same),"keep manual selection when suggestions disabled");
    Check(ReferenceEquals(Resolve(same,p),updated),"return fresh metadata for same identity");
    var reused = Group([p with {Started=p.Started+1}]).Single();
    Check(!reused.Continues(old) && Restore([reused],old,true)==null, "reused PID must not inherit prior selection");
    Check(Resolve(reused,p)==null,"stale manual target blocked even if only one target exists");
    var otherId = Group([p with {Id=999}]).Single();
    Check(!otherId.Continues(old) && Resolve(otherId,p)==null,"timestamp alone insufficient");
    var moved = Group([p with {Path=Path.Combine(second,"wemeetapp.exe")}]).Single();
    Check(!moved.Continues(old) && Restore([moved],old,true)==null,"different installation key");
    var newSession = Group([nine[0],App(421,active:true)]).Single();
    Check(newSession.Continues(old) && Restore([newSession],old,false)==newSession, "one surviving window maintains the group");
    Check(Resolve(newSession,p)==null && Resolve(newSession,null)?.Id==421, "stale manual choice never falls back silently");
    Check(Restore(Group([zoom]),old,true)==null && Restore([],old,true)==null,"closed meeting never switches automatically");
    var inactive = Group([p with {UsingAudio=false}, App(551,active:true)]).Single();
    Check(Resolve(inactive,p)==null,"formerly active instance is no longer eligible");
    var priorOther = Group([idle]).Single();
    Check(Restore(Group([zoom,idle]),priorOther,true)?.Name=="记事本","keep explicit secondary choice despite active meeting");
});

Run("别名、安装目录、路径缺失", () =>
{
    var main = App(1,"WemeetApp.EXE",window:true);
    var worker = App(2,"wemeet",true,directory:home.ToUpperInvariant());
    var unknown = App(3,"TencentMeeting",session:true,directory:"");
    var one = Group([main,worker,unknown]).Single();
    Check(one.Members.Count==3 && Resolve(one,null)?.Id==2,"aliases in one install, directory case-insensitive");
    var alternative = App(4,"wemeet",true,directory:second);
    var groups = Group([main,worker,alternative,unknown]);
    Check(groups.Count==3 && groups.Select(x=>x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count()==3,"two installs and an ambiguous pathless helper");
    Check(groups.Single(g=>g.Members.Any(x=>x.Id==3)).Members.Count==1,"never assign pathless helper to arbitrary install");
    Check(Restore(groups,null,true)?.Members.Any(p=>p.SameInstance(worker))==true,"prefer an active install with a window");
    Check(Restore(groups,one,true)?.Targets.Single().Id==2,"refresh preserves correctly identified installation");
    Check(Group([App(11,"assistant",window:true),App(12,"assistant",window:true,directory:second)]).Count==2, "unknown EXE isolated by directory");
    Check(Group([App(20,"Alpha",window:true,description:"客户工具"),App(21,"Beta",window:true,description:"客户工具")]).Count==2,"same friendly name does not merge different binaries");
});

Run("名称、搜索与主列表顺序", () =>
{
    var meeting = App(90,"WemeetApp",true,description:"Tencent Meeting");
    var silentZoom = App(91,"ZoomWorkplace",window:true);
    var chrome = App(92,"chrome",window:true);
    var other = App(93,"AcmeHost",window:true,description:"  演示助手.exe  ");
    var groups = Group([idle,chrome,music,silentZoom,other,meeting,edge]);
    Check(groups.Take(2).Select(g=>g.Name).SequenceEqual(["腾讯会议","Zoom"]), "active meeting, then idle meeting");
    Check(groups.Take(5).All(g=>g.Primary) && groups.Skip(5).All(g=>!g.Primary),"primary before secondary");
    Check(groups.Single(g=>g.Name=="Google Chrome") is {Browser:true,Meeting:false,Primary:true,UsingAudio:false},"idle browser still primary");
    Check(groups.Single(g=>g.Name=="Microsoft Edge") is {Browser:true,UsingAudio:true},"active browser");
    Check(groups.Single(g=>g.Name=="网易云音乐") is {Meeting:false,Browser:false,Primary:true},"active player primary");
    Check(groups.Single(g=>g.Name=="记事本") is {Primary:false},"idle unrelated window in more");
    var g = groups[0];
    foreach(var q in new[]{"腾讯","会议","  wEmEeT ","TeNcEnT mEeTiNg","","  "})
        Check(g.Matches(q),"search "+q);
    Check(!g.Matches("Zoom") && !g.Matches(home),"no unrelated or directory search");
    Check(groups.Single(x=>x.Name=="演示助手").Matches("acmeHOST"),"unknown app description and EXE");
    Check(Group([other with {Description="标题\n不可信"}]).Single().Name=="AcmeHost","reject multiline descriptions");
    Check(Group([other with {Description=new string('x',81)}]).Single().Name=="AcmeHost","reject overlong descriptions");
    Check(!IsMeeting("wemeethelper") && !IsMeeting("ZoomUpdater") && NeedsDescription("CustomHost"),"avoid prefix-only matches");
    foreach(var (exe,name) in new[]{("ms-teams","Microsoft Teams"),("feishu","飞书"),("Lark","Lark"),("DingTalk.exe","钉钉"),("webexmta","Webex"),("WeCom","企业微信"),("hwcloudmeeting","华为云会议"),("VooVMeeting","VooV Meeting")})
    {
        var known = Group([App(1,exe,window:true)]).Single();
        Check(known.Meeting && known.Name==name && known.Matches(name) && known.Matches(exe) && !NeedsDescription(exe),"meeting "+exe);
    }
});

Run("浏览器、路径权限变化与重新选择", () =>
{
    var browser = App(1,"chrome",window:true);
    var tab = App(2,"CHROME.EXE",active:true,directory:"");
    var other = App(3,"chrome",active:true);
    var initial = Group([browser,tab]).Single();
    Check(initial is {Browser:true, Meeting:false, Primary:true} && Resolve(initial,null)==tab,"browser and pathless tab");
    var parallel = Group([browser,other,tab]).Single();
    Check(Restore([parallel],initial,true)==parallel && Resolve(parallel)!=null,"refresh selects one active browser source");
    Check(Resolve(parallel,tab)==tab && Resolve(parallel,other)==other,"both tab processes selectable");
    Check(Restore([parallel],null,true)==null,"browser never suggested as meeting");
    var hidden = Group([tab,other with {Path=""}]).Single();
    Check(hidden.Targets.Count==2 && Resolve(hidden)!=null,"all paths inaccessible, still pick one source");
    Check(!hidden.Continues(parallel) && Restore([hidden],parallel,true)==null,"new path key invalidates stale selection");
    var unknown = Group([App(81,"AcmeCall",true,directory:"",description:"Acme 会议")]).Single();
    Check(unknown is {UsingAudio:true, Primary:true, Meeting:false} && Resolve(unknown,null)?.Id==81,"unrecognized active application");
    Check(unknown.Matches("会议") && unknown.Matches("acmecall") && !unknown.Matches("  未知 "),"unrecognized app title and EXE search");
    var win = App(51,"weMeetApp",window:true,directory:@"C:\软件\会议 客户端");
    var session = App(52,"wemeet",session:true,directory:@"C:\软件\会议 客户端");
    var visible = Group([win,session]).Single();
    Check(Resolve(visible,null)==session,"Chinese directory with spaces");
    Check(visible.Matches("腾讯会议") && visible.Matches("wEmEeT") && visible.Matches("WeMeetApp"),"known products without FileDescription");
    Check(visible.Matches("Tencent Meeting") && visible.Matches("tencentmeeting"),"Tencent Meeting aliases");
});

Run("枚举顺序、目标唯一性与重复刷新", () =>
{
    var rng = new Random(20261226);
    var sample = nine.Concat([zoom,edge,music,idle,App(555,"Teams",window:true),App(556,"Teams",session:true),App(557,"chrome",window:true)]).ToArray();
    string Fingerprint(IReadOnlyList<AppGroup> list)=>string.Join(';',list.Select(g=>
        $"{g.Key.ToUpperInvariant()}:{string.Join(',',g.Members.Select(i=>i.Id))}/{string.Join(',',g.Targets.Select(i=>i.Id))}"));
    var original = Group(sample);
    var expected = Fingerprint(original);
    for(int i=0;i<64;i++)
    {
        rng.Shuffle(sample);
        var groups = Group(sample);
        Check(Fingerprint(groups)==expected,"permutation "+i);
        Check(original.All(g=>Restore(groups,g,true)?.Continues(g)==true),"retain each group "+i);
    }
    // All 512 activity masks of the original nine-process client.
    for(int mask=0;mask<512;mask++)
    {
        var items = nine.Select((p,i)=>p with {UsingAudio=(mask & (1<<i))!=0,HasSession=true}).ToArray();
        rng.Shuffle(items);
        var g = Group(items).Single();
        var sources = items.Where(p=>p.UsingAudio).ToArray();
        Check(sources.Length==0 ? g.Targets.Count==1 && !g.UsingAudio :
            g.Targets.Count==sources.Length && g.Targets.All(p=>sources.Contains(p)), "target set "+mask);
        Check(Resolve(g)==g.Targets.First() && (sources.Length==0 || Resolve(g)!.UsingAudio),"auto resolution "+mask);
        Check(items.All(p=>g.Targets.Contains(p) ? Resolve(g,p)==p : Resolve(g,p)==null),"manual resolution "+mask);
    }
});

Run("大列表离线刷新", () =>
{
    var sample = Enumerable.Range(0,200).SelectMany(n=>Enumerable.Range(1,10).Select(i=>
        App(10000+n*10+i, "Demo"+n, active:i==6, session:true, window:i==1))).ToArray();
    var sw = Stopwatch.StartNew();
    var result = Group(sample);
    sw.Stop();
    Check(result.Count==200 && result.All(g=>g.Members.Count==10 && g.Targets is [{UsingAudio:true}]),"2,000 processes / 200 groups");
    Console.WriteLine($"Synthetic grouping only: {sample.Length} processes, {result.Count} apps, {sw.Elapsed.TotalMilliseconds:F2} ms");
});
// An ASR question mark can land in the middle of a sentence. Test the
// semantic endpoint without a timer, device, recognizer or model.
Run("面试与答辩断句", () =>
{
    void Timing(bool complete, params string[] inputs)
    {
        foreach (var text in inputs)
        {
            int ms = PhraseTiming.WaitMs(text);
            bool ok = complete ? ms <= 2200 : ms >= 3000;
            string detail = $"{(complete ? "完整，期望 ≤2200" : "半句，期望 ≥3000")} ms，实际 {ms} ms | {text}";
            if (!ok && failed >= 25) Console.WriteLine("FAIL " + detail);
            Check(ok, detail);
        }
    }
    void Pair(bool split, string first, string second)
    {
        bool ok = PhraseTiming.Separate(first, second) == split;
        string detail = $"{(split ? "应拆分" : "应续接")} | {first}  /  {second}";
        if (!ok && failed >= 25) Console.WriteLine("FAIL " + detail);
        Check(ok, detail);
    }
    Timing(false,
        "你们为什么不用？", "刚才提到的方案和现有方法相比？", "能不能先讲一讲？", "你们当时为什么没有采用？",
        "项目背景？", "关于这个项目的背景？", "关于你刚才介绍的模型？", "在你刚才介绍的这个项目里？",
        "请介绍一下？", "请问，您能详细介绍一下？", "能不能先简单介绍一下？", "我想问的是？",
        "我这边想请教的问题是。", "请问你刚才提到的？", "在这个项目中，", "如果线上服务突然宕机？",
        "假设并发请求量突然增加十倍？", "假设你刚才介绍的模型失效了？", "假如我们把训练集和？",
        "你们是如何？", "你们当时是如何把？", "请问你会如何在？", "为什么你们当时要？",
        "为什么你认为？", "你们选择这种技术的原因是？", "这个方法和原先方案相比，",
        "My question is?", "Could you tell me about the?", "How would you?", "I would like to know whether?");
    Timing(true,
        "你为什么选择这个研究方向？", "请简单介绍一下你在项目中负责的工作。", "I'd like to know how you measured the latency.",
        "请介绍一下你的项目背景。", "请简单介绍一下你自己", "你在这个项目中具体负责哪一部分？",
        "我想问的是，这个项目解决了什么问题？", "这个项目为什么选择 Redis？", "你们是如何验证实验结果的？",
        "你的训练集和测试集是怎么划分的？", "这些数据是怎么来的？", "你会如何处理重复订单？",
        "假设并发量增加十倍，你会怎么扩容？", "如果线上服务宕机，你会怎么办？",
        "为什么你认为这个方案更可靠？", "请介绍一下这个方法的局限性。", "你们的创新点是什么",
        "P95 响应时间降低了多少", "你负责哪一块", "你是如何降低误报率的", "有对照实验吗？",
        "为什么？", "为什么呢？", "具体呢？", "然后呢？", "还有呢？", "比如呢？", "举个例子。", "你怎么看？",
        "How did you validate the results?", "What problem did you solve?", "What did you use it for?",
        "Tell me about your most recent project.", "Why?", "How so?");
    Pair(true, "你在这个项目中负责什么？", "为什么选择这个方案？");
    Pair(true, "请介绍一下你的项目。", "项目中你负责哪一部分？");
    Pair(true, "项目目标是什么?", "你负责哪一部分?");
    Pair(true, "P95 响应时间降低了多少", "回滚方案是什么");
    Pair(true, "你们的训练集有多少条样本？", "验证集是怎么划分的？");
    Pair(true, "你最满意哪项结果？", "为什么？");
    Pair(true, "你的核心贡献是什么？", "举个例子。");
    Pair(true, "What did you build?", "How did you measure success?");
    Pair(true, "你为什么选择这个研究方向？", "你如何验证实验结果？");
    Pair(false, "What were the main challenges?", "you faced during this project?");
    Pair(false, "关于你刚才介绍的模型？", "为什么使用分层抽样？");
    Pair(false, "请问，您能详细介绍一下？", "你们是怎么完成交叉验证的吗？");
    Pair(false, "我想问的是？", "你在项目里承担了哪些工作？");
    Pair(false, "假设你刚才介绍的模型失效了？", "你们是怎么兜底的？");
    Pair(false, "你们当时是如何把？", "高峰期的延迟降到一百毫秒以内的？");
    Pair(false, "为什么你认为？", "你们是这个方案最合适的执行团队？");
    Pair(false, "My question is?", "how did you test this design?");
    // Context-dependent fragments can be requests in their own right. Record
    // observations for review, without encoding a single mandatory answer.
    foreach (var sample in new[]{"如何保证？","你的项目呢？","为什么不用？","有没有？","举个例子来说，","Which one?"})
        Console.WriteLine($"观察 {PhraseTiming.WaitMs(sample)} ms | {sample}");
});
Console.WriteLine($"Assertions {checks}, failures {failed}");
return failed==0 ? 0 : 1;
