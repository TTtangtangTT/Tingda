#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;
public partial class MainWindow
{
    internal async Task<ProjectLibrary> VerifyProject(string folder, Action<string> log)
    {
        var ct=CancellationToken.None;
        var fixture=Path.Combine(folder,"fixtures");
        Directory.CreateDirectory(fixture);
        string FileIn(string name)=>Path.Combine(fixture,name);
        string View(string name)=>Path.Combine(folder,name+".png");
        string[] docNames=["蓝桥订单平台.md","项目分工.txt","压测记录.csv","种植观察记录.txt"];
        var first="项目名称：蓝桥订单平台。项目目标是缩短商家查询历史订单的等待时间，解决高峰时段订单查询慢的问题。\n实施方案：采用按商家编号和创建时间建立的联合索引，避免全表扫描。";
        string[] content=[first,
            "我负责订单检索模块的慢查询定位和联合索引设计。小林负责页面交互和部署。\n项目局限：当前测试只覆盖近三个月的历史订单，未覆盖跨年归档查询。",
            "场景,对比与指标\n订单检索,压测结果显示 P95 响应时间从 430 毫秒降至 92 毫秒。",
            "植物园观察记录。五月蔷薇开花，浇水要求以土壤湿度为准。"];
        for(int i=0;i<docNames.Length;i++)File.WriteAllText(FileIn(docNames[i]),content[i],new UTF8Encoding(false));
        File.WriteAllText(FileIn("副本.txt"),first);
        File.WriteAllText(FileIn("空白.txt")," \n ");
        var paths=docNames.Select(FileIn).Concat([FileIn("副本.txt"),FileIn("空白.txt")]).ToArray();
        var dialog=new ProjectWindow(options,brain,()=>false);
        await dialog.AddAsync(paths,false);
        if(dialog.Preview==null) throw new Exception("batch import "+dialog.ProgressText.Text);
        var project=dialog.Preview;
        Verify(project.Files.Length==4 && dialog.Issues.Visibility==Visibility.Visible && dialog.FilesList.Children.Count==4,"file import, duplicate text, partial success");
        Verify(dialog.WorkBar.Visibility==Visibility.Visible && dialog.WorkBar.Value==100 && !dialog.WorkBar.IsIndeterminate &&
            dialog.ProgressText.Text.Contains("新增 4") && dialog.ProgressText.Text.Contains("跳过 2"),"partial import counts");
        Picture(dialog.ProjectRoot,856,659,View("library-issues"));
        dialog.Close();
        var cfg=options with {Project=project};
        var goal=Questions.Build(cfg,"请简要介绍一下这个项目。","",null);
        var role=Questions.Build(cfg,"你在项目中主要负责哪一部分？","",null);
        var metric=Questions.Build(cfg,"时延降低了多少？","",null);
        var follow=Questions.Build(cfg,"具体呢？","",new("订单查询时延降低了多少？","未核实的旧回答"));
        log("Project check: "+project.Characters+" chars. role = "+role.Reference+"; response = "+metric.Reference);
        Verify(goal.Facts.Contains("蓝桥"),"broad questions retrieve project context");
        Verify(role.Facts.Contains("联合索引") && role.Reference.Contains("项目分工.txt"),"personal role retrieval");
        Verify(metric.Facts.Contains("92") && metric.Reference.Contains("压测记录.csv") && !metric.Facts.Contains("蔷薇"),"find measured data from a second source");
        Verify(follow.Facts.Contains("92") && follow.User.Contains("上一问"),"follow-up source retrieval");
        var switchTopic=Questions.Build(cfg,"请简单介绍这个项目的背景和目标。","",new("你在项目中主要负责哪一部分？","回答内容"));
        Verify(switchTopic.Reference.Contains("蓝桥") && !switchTopic.User.Contains("上一问"),"a new subject takes precedence");
        var epoch=DateTimeOffset.Now;
        var old=Questions.Segment("上一项目的内容。",epoch,[],false,21);
        var fresh=Questions.Segment("你会怎么做？",epoch,[old],false,22);
        Verify(fresh.Context.Length==0 && Questions.ShouldAsk(fresh,AutoMode.Questions,[fresh with {Scope=21}]),"old source is isolated from subsequent API or project");
        Verify(!metric.User.Contains(".csv") && !metric.User.Contains(folder),"only evidence content goes to the provider");
        var strict=project with {Strict=true, Summary="未经证实的叙述 77777"};
        var strictCfg=options with {Project=strict,Remote=true};
        var noMatch=Questions.Build(strictCfg,"海王星有哪些卫星？","",null);
        Verify(noMatch.NoEvidence && noMatch.User.Length==0,"no invention when no sources");
        Verify(Questions.Build(strictCfg,"介绍一下人类基因组项目。","",null).NoEvidence,"no unrelated project fallback");
        var arithmetic=Questions.Build(strictCfg,"时延降低了多少？","",null);
        Verify(arithmetic.Direct.Contains("338 毫秒") && arithmetic.Direct.Contains("78.6%") && arithmetic.Reference.Contains("430 − 92") && arithmetic.User=="","difference derived locally");
        static Evidence Sample(string text)=>new("样本","",text);
        foreach(var text in new[]{"预计时延从 430 毫秒降至 92 毫秒。","时延从4秒降至3毫秒。","时延从 9 秒降至 12 秒。","时延从 4 秒降到 3 秒，响应时间从 7 秒降到 2 秒。"})
            Verify(SourceAnswer.Difference("时延降低多少？",[Sample(text)])==null,"skip ambiguous or unverified calculations "+text);
        Verify(SourceAnswer.Difference("P95响应时间下降多少？",[Sample("P95响应时间从1.2秒降至0.8秒。")])?.Text.Contains("0.4 秒")==true,"decimal measurement");
        var mixed=Sample("P95 响应时间为 90 毫秒，P99 响应时间从 430 毫秒降至 120 毫秒。");
        Verify(SourceAnswer.Difference("P95响应时间下降多少？",[mixed])==null && SourceAnswer.Difference("P99响应时间下降多少？",[mixed])?.Text.Contains("310 毫秒")==true,"percentiles stay within their clause");
        var personal=ProjectLibrary.Create([],"我的库存系统 P95 响应时间从 240 毫秒降至 85 毫秒。",ct)!;
        Verify(personal.Select("银河系的直径是多少？","",true).Length==0,"short unrelated manual notes are private");
        Verify(Questions.Build(strictCfg,"P99 时延降低了多少？","",null).NoEvidence,"do not substitute P95 for P99");
        Verify(Questions.Build(strictCfg,"未导入的答辩.pptx 的 P95 响应时间是多少？","",null).NoEvidence,"do not answer from an unrelated file");
        var conflict=ProjectLibrary.Create([new ProjectDocument("合并测试.docx",[new("甲","端到端响应时间从 12.0 ms 降至 1.0 ms。"),new("乙","端到端响应时间从 1.20 ms 降至 1.0 ms。")])],"",ct)!;
        var ambiguous=conflict.Select("响应时间降幅是多少？","",false);
        Verify(ambiguous.Length==2 && SourceAnswer.Difference("响应时间降幅是多少？",ambiguous)==null,"decimal point must survive deduplication");
        Verify(!Questions.Build(strictCfg,"时延降低了多少？","",null).User.Contains("77777"),"summary not treated as evidence");
        var scoped=Questions.Build(cfg,"请只总结项目分工.txt中我的职责。","",null);
        Verify(scoped.Reference.Contains("项目分工.txt") && !scoped.Reference.Contains("压测记录"),"file-specific request");
        var saved=FileIn("验证项目.tingda");
        var archive=ProjectLibrary.Create(project.Files,"我负责后端开发。",ct)! with {Strict=true,Summary="订单平台的项目概览。"};
        await Task.Run(()=>ProjectSnapshot.Save(archive,saved,ct));
        var bytes=File.ReadAllBytes(saved);
        Verify(!Encoding.UTF8.GetString(bytes).Contains("订单平台"),"no plain project text in snapshot");
        // Loading via the dialog rebuilds the index without contacting a provider.
        var restored=new ProjectWindow(new Options(),brain,()=>false);
        await restored.LoadProjectAsync(saved);
        Verify(restored.Preview is { Files.Length:4,Strict:true,Notes:"我负责后端开发。",Summary:"订单平台的项目概览。"} &&
            restored.Preview.Select("时延降低了多少？","",false).Any(e=>e.Text.Contains("92")), "snapshot round-trip, original sources and index");
        bytes[^3]^=1;
        File.WriteAllBytes(FileIn("截断.tingda"),bytes);
        await restored.LoadProjectAsync(FileIn("截断.tingda"));
        Verify(restored.Preview!.Files.Length==4 && restored.ProgressText.Text.Contains("无法打开"),"reject corrupt snapshot and retain state");
        restored.Close();
        using var cancelled=new CancellationTokenSource();
        cancelled.Cancel();
        try { ProjectImport.Read(paths,[],0,null,cancelled.Token);throw new Exception("ignored job cancellation"); }
        catch(OperationCanceledException) {}
        var cfgWindow=new Preferences(options);
        cfgWindow.Provider.SelectedIndex=1;
        cfgWindow.KeyBox.Password="test-dummy";cfgWindow.Url.Text="https://example.org/v1";
        Verify(cfgWindow.KeyBox.Password.Length==0,"changing API host clears key");
        cfgWindow.Close();
        log("PASS project import, duplicate and invalid docs, local retrieval, strict mode, prior context, scope, Windows user-bound snapshot and corruption handling");
        return project;
    }

    private async Task VerifyProjectAnswers(ProjectLibrary project,string folder,Action<string> log)
    {
        string View(string name)=>Path.Combine(folder,name+".png");
        var cfg=new Options(Scene.Interview,project with {Strict=true},Scope:44);
        var dialog=new ProjectWindow(cfg with {Project=project with {Strict=false}},brain,()=>true);
        var watch=Stopwatch.StartNew();
        await dialog.AnalyzeAsync();
        var summary=dialog.Preview?.Summary;
        log($"Local project summary {watch.Elapsed.TotalSeconds:0.00}s: {summary}");
        Verify(!string.IsNullOrWhiteSpace(summary) && summary.Contains("订单") && dialog.Overview.Text==summary,"local model project analysis " +dialog.ProgressText.Text);
        Picture(dialog.ProjectRoot,856,659,View("project-overview"));
        dialog.Close();
        options=cfg;
        ScenePicker.SelectedIndex=0;
        AutoPicker.SelectedIndex=0;
        UpdateOptions();
        async Task Finish()
        {
            var sw=Stopwatch.StartNew();
            while(active!=null){if(sw.Elapsed.TotalSeconds>75)throw new Exception("project answer timeout");await Task.Delay(60);}
            log("Project Q: "+current?.Question+" A: "+Output.Text);
        }
        Ask("你在项目中主要负责哪一部分？","手动提问","");
        await Finish();
        Verify(current?.State=="已完成" && current.Reference.Contains("项目分工.txt") && Output.Text.Contains("索引") && current.Reference.Contains(Output.Text) && !Output.Text.Contains("小林"),"manual question about role");
        AcceptText("订单查询的时延降低了多少？");
        await Finish();
        Verify(current?.State=="已完成" && current.Reference.Contains("压测记录.csv") && Output.Text.Contains("92") && Output.Text.Contains("338") && !Output.Text.Contains("待核对"),"auto question based on documents");
        Picture(Root,1054,705,View("project-answer"));
        CompareViews(View("preview"));
        options=cfg with {Project=project,Scope=46};
        Ask("你在项目中主要负责哪一部分？","模型问答","");
        await Finish();
        Verify(current?.State=="已完成" && current.Reference.Contains("项目分工.txt") && Output.Text.Contains("索引") && !Output.Text.Contains("order_status") && !Output.Text.Contains("待核对"),"model project question about role");
        Ask("请简单介绍这个项目的背景和目标。","模型问答","");
        await Finish();
        Verify(current?.State=="已完成" && current.Reference.Contains("蓝桥") && Output.Text.Contains("订单"),"model overview");
        options=cfg with { Remote=true, Endpoint="http://127.0.0.1:1/v1/chat/completions", Model="unreachable", Scope=45 };
        Ask("海王星有哪些卫星？","手动提问","");
        await Finish();
        Verify(current?.State=="未找到依据" && current.Reference.Length==0, "strict no-match never contacts endpoint");
        ResetSession();
        options=new Options();
        UpdateOptions();
        await ProjectEndpoint(project,log);
    }

    // Loopback server only. Check the payload on the wire, including the
    // connection probe. No third-party service, audio device or account.
    private async Task ProjectEndpoint(ProjectLibrary project,Action<string> log)
    {
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        int port=((IPEndPoint)server.LocalEndpoint).Port;
        var opts=new Options(Project:project,Remote:true,Endpoint:$"http://127.0.0.1:{port}/v1/chat/completions",Model:"mock", Key:"demo-secret", AllowProjectApi:true);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token=timeout.Token;
        var received=new List<string>();
        async Task Receive()
        {
            for(int attempt=0;attempt<3;attempt++)
            {
                using var client=await server.AcceptTcpClientAsync(token);
                using var stream=client.GetStream();
                using var reader=new StreamReader(stream,Encoding.ASCII);
                bool header=false,chunked=false;int size=0;
                while(await reader.ReadLineAsync(token) is {Length:>0} line)
                {
                    if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))size=int.Parse(line[15..]);
                    if(line.EndsWith("chunked",StringComparison.OrdinalIgnoreCase))chunked=true;
                    if(line=="Authorization: Bearer demo-secret")header=true;
                }
                if(!header)throw new Exception("missing authorization");
                var raw=new StringBuilder();
                async Task Take(int n)
                {
                    char[] data=new char[n];int count=await reader.ReadBlockAsync(data,token);
                    if(count!=n)throw new Exception("early EOF");
                    raw.Append(data);
                }
                if(chunked)
                {
                    while((size=Convert.ToInt32(await reader.ReadLineAsync(token),16))>0)
                    {
                        await Take(size);
                        await reader.ReadLineAsync(token);
                    }
                    await reader.ReadLineAsync(token);
                }
                else await Take(size);
                using var json=JsonDocument.Parse(raw.ToString());
                var messages=json.RootElement.GetProperty("messages");
                received.Add(messages[1].GetProperty("content").GetString()!);
                string answer=attempt==0?"已连接":attempt==1?"项目以订单检索为目标。":"实测响应时间为92毫秒。";
                byte[] body=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{choices=new[]{new{message=new{content=answer}}}}));
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"),token);
                await stream.WriteAsync(body,token);
            }
        }
        var serverTask=Task.Run(Receive,token);
        var testPanel=new Preferences(opts with { Endpoint=$"http://127.0.0.1:{port}/v1/" });
        testPanel.Test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        while(!testPanel.Save.IsEnabled)await Task.Delay(15,token);
        Verify(testPanel.Detail.Text.StartsWith("连接成功"),"settings test button: "+testPanel.Detail.Text);
        testPanel.Close();
        string summary=await project.AnalyzeAsync(brain,opts,token);
        var actual="";
        await OnlineAnswer.AnswerAsync(opts,Questions.Build(opts,"时延降低了多少？","",null),s=>actual+=s,token);
        await serverTask;
        Verify(received.Count==3 && received[0]=="请只回复已连接。" && received[1].Contains("联合索引") && received[2].Contains("92") &&
            !received[2].Contains("蔷薇") && received.All(x=>!x.Contains(".csv") && !x.Contains("demo-secret")) &&
            summary.Contains("订单") && actual.Contains("92"),"probe, remote analysis and grounded prompt payloads");
        log("PASS API probe, bearer header, JSON and project context via loopback");
    }
}
#endif
