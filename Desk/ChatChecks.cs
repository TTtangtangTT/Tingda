#if VERIFICATION
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace EchoDesk;
public partial class MainWindow
{
    private async Task VerifyChats(string folder,Action<string> log)
    {
        PublicTermsChecks.Run(log);
        VerifyConversationMemory(log);
        QuestionFocusChecks.Run(log);
        LiveFocusChecks.Run(log);
        await VerifyLiveApi(folder,log);
        await VerifySemanticApi(folder,log);
        AnswerServiceStoreChecks.Run(folder,log);
        VerifyModelSwitch(folder,log);
        await VerifyResearch(folder,log);
        CapturePrivacyChecks.Run(log);
        await OnlineAnswerChecks.RunAsync(log);
        await ChatArchiveChecks.RunAsync(folder,log);
        await VerifyAutoSave(folder,log);
        await VerifyRestoredApiAccess(folder,log);
        var isolated=new MainWindow{ShowActivated=false,ShowInTaskbar=false};
        try { await isolated.CheckWindowChats(folder,log); }
        finally { isolated.Close(); PreviewLook(look); }
    }
    private async Task CheckWindowChats(string folder,Action<string> log)
    {
        archive=new ChatArchive(Path.Combine(folder,"test-chat-archive"));
        string View(string name)=>Path.Combine(folder,name+".png");
        void Save(string name,int width=1054,int height=705)=>Picture(Root,width,height,View(name));
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct=cts.Token;
        async Task Idle()
        {
            while(active!=null || chatBusy || preparation!=null) await Task.Delay(20,ct);
        }
        static ProjectLibrary Project(string name,string text) =>
            ProjectLibrary.Create([new ProjectDocument(name,[new("第 1 页",text)])],"",default)!;
        Verify(ReadingLines("第一行。第二行！具体做到哪些？最后一点。")=="第一行。\n第二行！\n具体做到哪些？最后一点。" &&
            ReadingLines("P95 为 9.25 ms。\n第二句。")=="P95 为 9.25 ms。\n第二句。","structured reading preserves figures");
        var measurements=new CheckFigures("");
        var guarded=measurements.GuardMeasurements("B+树可以减少扫描。实际测试中，查询从1秒降到毫秒级。",out var masked);
        Verify(masked && !guarded.Contains("1秒") && guarded.Contains("B+树") && guarded.Contains("核对"),"unverified personal benchmark");
        var provided=new CheckFigures("压测耗时为1秒。");
        Verify(provided.GuardMeasurements("压测耗时为1秒。",out masked).Contains("1秒") && !masked &&
            measurements.GuardMeasurements("HTTP 404 和 HTTP 500 的区别。",out masked).Contains("404") && !masked,"provided figures and ordinary technical codes are retained");
        var first=Project("订单检索平台.txt","项目目标是降低订单查询延迟。关键词：联合索引、MySQL、Redis。\n我负责设计联合索引并优化慢查询。压测记录显示 P95 延迟从 430 毫秒降至 92 毫秒。");
        var second=Project("农田遥感研究.txt","研究目标是识别冬小麦。关键词：随机森林、交叉验证、遥感影像。\n我负责使用随机森林进行分类，使用交叉验证评估分类精度。");
        var technical=Project("开发记录.txt","我负责定位慢查询，为商家编号和创建时间建立联合索引。");
        Verify(technical.Topics.Words.Contains("联合索引") && !technical.Topics.Words.Any(x=>x.Contains("建立")),"extract a topic without the surrounding verb");
        var one=first with {Strict=true};
        var two=second with {Strict=true};
        Verify(first.Topics.Words.Contains("联合索引") && first.Topics.Words.Contains("MySQL") &&
            second.Topics.Words.Contains("随机森林") && !second.Topics.Words.Contains("联合索引"),"extracted local keywords");
        var prepared=one.Topics.Samples(Scene.Interview)[1];
        await Task.Run(()=>one.Topics.Prepare(one,Scene.Interview,false,ct),ct);
        Verify(one.Topics.TryGet(prepared,false,true,out var warm) && warm!.Length>0 &&
            !one.Topics.TryGet(prepared,true,true,out _) && !two.Topics.TryGet(prepared,false,true,out _),"separate library caches");
        var web=new Options(Project:first,Remote:true,Endpoint:"https://api.deepseek.com/v1",Model:"deepseek-flash",Key:"example-key");
        Verify(!web.UsesApi && !web.ForAnswer(true).Remote && web.ForAnswer(true).Key=="" &&
            web.ForAnswer(false).Project!.Strict && !web.ForAnswer(false).UsesApi &&
            (web with {AllowProjectApi=true}).UsesApi && !(web with {Project=one,AllowProjectApi=true}).UsesApi,"chat opt-in");
        Verify(!StealthToggle.IsChecked.GetValueOrDefault() && !stealth && !Topmost,"default privacy switch");
        PreviewLook(new Appearance(Mode:"Light"));
        Save("chat-empty");
        ApplySettings(web with { Project=one });
        Input.Text="草稿 A";
        AddTranscript(new(DateTimeOffset.Now,"你在项目中做了什么？",true,"",Scope:options.Scope),false);
        var a=Ask("你在项目中具体负责什么？","手动提问","")!;
        await Idle();
        Verify(a.Direct && !a.Remote && a.Reference.Contains("联合索引") && history.Count==1 && speech.Count==1,"strict local answer for chat A "+a.State);
        var former=currentChat;
        Save("chat-answer");
        var saving=SaveCurrentChat();
        Input.Text="保存过程中写入的新草稿";
        await saving;
        Verify(former.Saved && former.Dirty,"do not mark later edits as saved");
        Input.Text="草稿 A";
        await SaveCurrentChat();
        Verify(former.Saved && !former.Dirty,"saved chat "+NoticeText.Text);
        Notify();
        NewChatClick(this,new RoutedEventArgs());
        Verify(former!=currentChat && !options.AllowProjectApi && !options.Remote && options.Project==null && history.Count==0 &&
            speech.Count==0 && lastSpoken==null && !Input.CanUndo && Input.Text=="" && current==null && Output.Text=="" &&
            QuestionText.Text=="" && !MakeExport().Contains("索引") && !consented, "new chat isolation");
        ApplySettings(new Options(Scene.Defence,two));
        ScenePicker.SelectedIndex=(int)Scene.Defence;
        var b=Ask("研究的主要方法是什么？","手动提问","")!;
        await Idle();
        Verify(b.Answer.Contains("随机森林") && b.Reference.Contains("随机森林") && !b.Reference.Contains("联合索引") && !MakeExport().Contains("联合索引"),"answer for chat B "+b.State);
        Input.Text="怎么评估分类结果是否可靠？";
        var other=currentChat;
        ShowChats(this,new RoutedEventArgs());
        await Idle();
        Save("chat-drawer");
        Verify(ChatRows.Children.Count==2 && !ContentGrid.IsEnabled,"drawer has both isolated chats");
        await OpenChat(former.Id);
        Verify(currentChat==former && current==a && Output.Text==a.Answer && Input.Text=="草稿 A" && !Input.CanUndo &&
            Feed.Children.Count==1 && !MakeExport().Contains("遥感"),"in-memory round trip");
        SwitchChat(other);
        chats.Remove(former);
        ShowChats(this,new RoutedEventArgs());
        await Idle();
        await OpenChat(former.Id);
        Verify(currentChat!=former && currentChat.Id==former.Id && !options.Remote && !options.AllowProjectApi && options.Key=="" &&
            options.Project!=null && options.Project.Select("联合索引","",false).Length>0 && current?.Answer==a.Answer &&
            current.DirectOnly && Input.Text=="草稿 A" && selectedContextReset(),"encrypted reopen with no service or stale continuation");
        bool selectedContextReset()=>speech.Count==1 && speech[0].Scope!=options.Scope && lastSpoken==null && current!.Scope==options.Scope && current.Config==null;
        Notify();
        log("PASS separate questions, retrieval caches, per-chat draft/answer, encrypted restart without key or API authorization");
        Save("chat-min",842,521);
        Verify(OpenChats.ActualWidth>70 && NotesButton.ActualWidth>=48 && NotesButton.ToolTip.ToString()!.Contains("仅查原文") && StealthToggle.ActualWidth is >=34 and <=40 &&
            StealthToggle.ActualHeight>=32 && System.Windows.Automation.AutomationProperties.GetName(StealthToggle)=="隐身模式" &&
            StealthToggle.ToolTip?.ToString()?.Contains("Ctrl+Shift+H")==true,"narrow chat bar and accessible privacy icon");
        CheckPrivacyView(folder,log);
        await CheckAutomaticSummary(first,second,ct,log);
        var settings=new Preferences(web with {Key=""});
        settings.DeepSeekPreset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(OnlineAnswer.IsDeepSeek(settings.Url.Text) && !settings.AllowProjectApi.IsChecked.GetValueOrDefault(),"provider access default");
        settings.ProPreset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(settings.Model.Text==OnlineAnswer.DeepSeekPro,"model preset");
        settings.AllowProjectApi.IsChecked=true;
        settings.Url.Text="https://example.org/v1";
        Verify(settings.AllowProjectApi.IsChecked!=true,"changed host cannot reuse access");
        settings.DeepSeekPreset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(settings.ModelAnalysis.IsChecked==true && settings.AnalysisHint.Text.Contains("付费"),
            "analysis enabled and extra API request disclosed");
        Picture((FrameworkElement)settings.Content,574,726,View("chat-settings"));
        Picture((FrameworkElement)settings.Content,424,361,View("chat-settings-tiny"));
        settings.ModelAnalysis.IsChecked=false;
        settings.Provider.SelectedIndex=0;
        Verify(settings.PrepareResult() && !settings.Result.ModelAnalysis,"turn off analysis for this chat");
        settings.Close();
        var library=new ProjectWindow(web with {Key=""},brain,()=>false);
        Verify(!library.AllowApi && library.TopicButtons.Children.Count>0,"local keywords shown, API disabled");
        library.ShareApi.IsChecked=true;
        Verify(library.AllowApi,"allow current project");
        Picture(library.ProjectRoot,856,659,View("chat-keywords"));
        Picture(library.ProjectRoot,672,439,View("chat-keywords-small"));
        library.Strict.IsChecked=true;
        Verify(!library.AllowApi,"strict blocks external analysis");
        library.Strict.IsChecked=false;
        Verify(!library.AllowApi,"switching strict off never restores permission");
        library.Close();
        // An inert session object is enough to test the authorization boundary.
        // Never call RunAsync on it, and never select a real device.
        int version=audioVersion;
        session=new ListeningSession(false,null);
        consented=true;
        ApplySettings(web with {Endpoint="http://127.0.0.1:1/v1",Project=first with {Summary="已归纳"},AllowProjectApi=true});
        Verify(stopping && !consented && version!=audioVersion && options.UsesApi,"new external authorization invalidates pending audio callbacks");
        session=null;
        stopping=false;
        log("PASS project and model editor opt-in, model shortcuts, narrow views, service switch during listening");
        Verify(!IsVisible,"no desktop UI shown during verification");
    }

    private void CheckPrivacyView(string folder,Action<string> log)
    {
        void Save(string name,int width=450,int height=545)=>Picture(Root,width,height,Path.Combine(folder,name+".png"));
        var hwnd=new WindowInteropHelper(this).EnsureHandle();
        var before=(Width,Height,Topmost,stealth);
        PreviewLook(new Appearance(Mode:"Light",Opacity:82));
        StealthToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!stealth)
        {
            Verify(!StealthToggle.IsChecked.GetValueOrDefault() && !Topmost && LeftPanel.Visibility==Visibility.Visible && NoticeText.Text.Contains("未开启"),"privacy failure is visible");
            log("SKIP privacy UI for unavailable system: "+NoticeText.Text);
            return;
        }
        Verify(Topmost && stealth && LeftPanel.Visibility==Visibility.Collapsed && session==null && StealthToggle.IsChecked==true &&
            CapturePrivacy.Check(hwnd,out _) && !protectionLost && HeaderFrame.Visibility==Visibility.Collapsed,"private mode floating without listening");
        ShowMiniLine("未显示的测试转写");
        Verify(StealthToggle.ToolTip==null && !ToolTipService.GetIsEnabled(StealthToggle) &&
            QuestionText.ToolTip==null && MiniLive.ToolTip==null && !ToolTipService.GetIsEnabled(QuestionText) &&
            !ToolTipService.GetIsEnabled(Input) && !ToolTipService.GetIsEnabled(MiniLive),"separate tooltip windows disabled");
        var prompt=Questions.Build(AnswerOptions(false) with {Project=null},"如何优化查询？","",null);
        Verify(prompt.System.Contains("第一行") && prompt.System.Contains("第二行"),"structured suggestion format");
        // A stand-alone rendering of the compact interface with synthetic,
        // traceable example text. It never enters the actual chat or export.
        string example=Output.Text, draft=Input.Text, question=QuestionText.Text;
        QuestionText.Text="订单查询为什么变快了？你是怎么验证的？";
        Output.Text=ReadingLines("我给订单表加了联合索引。查询能直接定位，减少了扫描行数。压测时，P95 从 430 降到 92 毫秒。");
        Input.Clear();
        Start.IsEnabled=true;
        Save("chat-stealth-example",450,480);
        Input.Text=draft;
        Output.Text=example;
        QuestionText.Text=question;
        AudioControls();
        Save("chat-stealth");
        Save("chat-stealth-small",379,441);
        Verify(PrivacyState.ActualWidth>=90 && PrivacyState.ActualHeight<=42 && PrivateStart.ActualWidth>=65,"compact protection status");
        ShowHistory(this,new RoutedEventArgs());
        Verify(PrivateSheet.Visibility==Visibility.Visible && History.ContextMenu?.IsOpen!=true && SheetRows.Children.Count==1,"in-window history");
        HidePrivateSheet();
        ViewReference(this,new RoutedEventArgs());
        Verify(SheetText.Text.Contains("索引") && PrivateSheet.Visibility==Visibility.Visible,"in-window reference");
        HidePrivateSheet();
        var confirm=ConfirmListening("合成的音源和转写确认文字");
        Save("chat-consent",379,441);
        CloseSheetClick(this,new RoutedEventArgs());
        Verify(confirm.IsCompletedSuccessfully && !confirm.Result && session==null,"cancelled consent stays stopped");
        session=new ListeningSession(false,null);
        var oldVersion=audioVersion;
        Verify(CapturePrivacy.TrySet(hwnd,false,out _),"simulate flag loss");
        RecheckPrivacy();
        Verify(audioVersion!=oldVersion && stopping,"discard old callbacks after protection loss");
        session=null;
        stopping=false;
        AudioControls();
        Verify(protectionLost && ContentGrid.Visibility==Visibility.Hidden && PrivateSheet.Visibility==Visibility.Visible &&
            SheetClose.Visibility==Visibility.Collapsed && !PrivacyState.Text.Contains("已设置"),"cover on protection loss");
        Save("chat-shield");
        SheetActionClick(this,new RoutedEventArgs());
        Verify(!protectionLost && CapturePrivacy.Check(hwnd,out _) && PrivateSheet.Visibility==Visibility.Collapsed,"manual protection retry");
        SetPrivacy(false);
        Verify(before==(Width,Height,Topmost,stealth) && !stealth && !CapturePrivacy.Check(hwnd,out _) &&
            StealthToggle.ToolTip!=null && ToolTipService.GetIsEnabled(StealthToggle) &&
            ToolTipService.GetIsEnabled(QuestionText) && QuestionText.ToolTip?.ToString()==current?.Question && !StealthToggle.IsChecked.GetValueOrDefault() && !AnswerOptions(false).Structured,"restore full window and clear protection");
        PreviewLook(new Appearance(Mode:"Dark"));
        SetPin(true);
        Left=130;Top=98;
        var floating=(Width,Height,Left,Top);
        SetPrivacy(true);
        Save("chat-stealth-dark");
        Width+=28;Height+=41;Left+=72;Top+=19;
        SetPrivacy(false);
        Verify(!stealth && LeftPanel.Visibility==Visibility.Visible && Topmost && floating==(Width,Height,Left,Top),"restore normal geometry and pin");
        SetPin(false);
        PreviewLook(new Appearance(Mode:"Light"));
        log("PASS real WPF main HWND 0x11, translucent mode, stop on loss, covered content, retry, previous size/pin, inline dialogs and structured answers");
    }

    private async Task VerifyPrivateSpeech(string folder,ProjectLibrary project,Action<string> log)
    {
        ResetSession();
        Verify(!Input.CanUndo && !ChatCaption.Text.Contains("海王星"),"clear keeps no discarded question title or draft undo");
        options=new(Scene.Technical);
        UpdateOptions();
        AutoPicker.SelectedIndex=0;
        var hwnd=new WindowInteropHelper(this).EnsureHandle();
        SetPrivacy(true);
        if(!stealth)
        {
            log("SKIP private audio on unsupported system: "+NoticeText.Text);
            return;
        }
        byte snapshots=0;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(95));
        async Task Idle(bool allowPrep=false)
        {
            while(active!=null || pending.Count>0 || !allowPrep && preparation!=null)
                await Task.Delay(25,timeout.Token);
        }
        // Exercise the same run, voice recognition, model, and renderer as the
        // real workflow, with only the built-in WAV as input. No device is open.
        var chat=currentChat;
        var demo=Listen(true,fast:true);
        NewChatClick(this,new RoutedEventArgs());
        Verify(chat==currentChat && session?.Demo==true && CapturePrivacy.Check(hwnd,out _),"locked chat and privacy during test audio");
        await demo;
        await Idle();
        Verify(history.Count==1 && speech.Count==1 && Output.Text.Contains("索引") && current is {State:"已完成",Remote:false} &&
            CapturePrivacy.Check(hwnd,out _) && !protectionLost && !IsVisible,"embedded speech and local generation in private mode");
        Picture(Root,450,545,Path.Combine(folder,"chat-private-audio.png"));
        log("PASS private audio: built-in waveform -> recognized question -> local response: "+Output.Text);
        SetPrivacy(false);
        ResetSession();
        var fresh=project with {Summary="",Strict=false};
        ApplySettings(new Options(Project:fresh));
        Verify(analyzingLocally && preparation!=null,"background analysis primed on Apply");
        var answer=Ask("我在订单项目中主要负责什么？","手动提问","")!;
        Verify(!analyzingLocally && preparation==null,"a real question preempts local summary");
        while(active!=null)
        {
            timeout.Token.ThrowIfCancellationRequested();
            if(Output.Text.Length>=2 && snapshots==0)
            {
                snapshots++;
                var data=Snapshot();
                Verify(data.Turns.Length==1 && data.Turns[0].Answer.Length>=2,"snapshot flushes pending answer buffer");
            }
            await Task.Delay(30,timeout.Token);
        }
        Verify(answer.State=="已完成" && answer.Reference.Contains("索引"),"real local grounded answer after preemption");
        await Idle();
        Verify(options.Project is {Summary.Length:>0} && !analyzingLocally && options.Project.Summary.Contains("订单"),
            "automatic local summary resumed after answer: "+NoticeText.Text);
        log("PASS local background analysis preempted by live question, automatic resume and derived overview");
        ResetSession();
        options=new();
        UpdateOptions();
    }

    // Exercise the actual preparation job against a test-only loopback endpoint.
    private async Task CheckAutomaticSummary(ProjectLibrary a,ProjectLibrary b,CancellationToken ct,Action<string> log)
    {
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        int port=((IPEndPoint)server.LocalEndpoint).Port;
        var web=new Options(Project:a,Remote:true,AllowProjectApi:true,Endpoint:$"http://127.0.0.1:{port}/v1",Model:"mock",Stream:false);
        async Task<string> RequestAsync(string reply,Task? release=null,TaskCompletionSource? started=null)
        {
            using var client=await server.AcceptTcpClientAsync(ct);
            using var stream=client.GetStream();
            using var reader=new StreamReader(stream,Encoding.ASCII);
            int size=0;
            while(await reader.ReadLineAsync(ct) is {Length:>0} line)
                if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)) size=int.Parse(line[15..]);
            var raw=new char[size];
            Verify(size>0 && await reader.ReadBlockAsync(raw,ct)==size,"read simulated summary");
            using var json=JsonDocument.Parse(new string(raw));
            string text=json.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
            started?.TrySetResult();
            if(release!=null) await release.WaitAsync(ct);
            var body=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{choices=new[]{new{message=new{content=reply}}}}));
            try
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"),ct);
                await stream.WriteAsync(body,ct);
            }
            catch(IOException) when(release!=null){}
            return text;
        }
        NewChatClick(this,new RoutedEventArgs());
        var response=RequestAsync("订单检索使用联合索引。");
        ApplySettings(web);
        while(preparation!=null) await Task.Delay(15,ct);
        Verify(options.Project?.Summary.Contains("联合索引")==true && StarterCaption.Text.Contains("联合索引"),"automatic summary "+NoticeText.Text);
        var sent=await response;
        Verify(sent.Contains("MySQL") && !sent.Contains("遥感") && !sent.Contains(".txt"),"scope of automatic context");
        var waiting=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow=RequestAsync("来自旧聊天的随机森林",release.Task,waiting);
        ApplySettings(web with {Project=b});
        await waiting.Task.WaitAsync(ct);
        NewChatClick(this,new RoutedEventArgs());
        Verify(options.Project==null && options.Remote && !options.AllowProjectApi,"new chat keeps in-use model but never document grant");
        ApplySettings(web with {Project=a with {Strict=true},AllowProjectApi=false});
        release.SetResult();
        await slow;
        await Task.Delay(80,ct);
        Verify(!server.Pending() && options.Project!.Summary=="" && !StarterCaption.Text.Contains("随机森林") && !options.UsesApi,"late response cannot write or start another charge");
        log("PASS automatic analysis via local HTTP stub, automatic request scoped to opted-in library, stale response rejected");
        // Simulate the lightweight package without a GGUF. Opting into public
        // terms alone never grants file access to the configured model.
        var file=new ProjectDocument("private-filename.txt",[new("第一段","使用 YOLOv8 检测表面缺陷。\n联系邮箱：qa@example.invalid")]);
        var material=ProjectLibrary.Create([file],"",ct)! with {Summary="检测零件。"};
        var denied=web with {Project=material,AllowProjectApi=false};
        var search=new SearchStub();
        var localOnly=new ProjectWindow(denied,brain,()=>true);
        localOnly.AttachResearch(new(),search,localReader:false);
        localOnly.AutoLookup.IsChecked=true;
        Verify(localOnly.ResearchPreview==null && !localOnly.AllowApi && !server.Pending(),"no paid call in a draft");
        var localScan=localOnly.TakeResearch(denied);
        localOnly.Close();
        while(localScan.Busy)await Task.Delay(10,ct);
        Verify(!localScan.UsedModel && localScan.Ready==1 && !server.Pending() &&
            search.Calls.SequenceEqual(["YOLOv8"]),"standalone web access without API document access");
        localScan.Disable();
        var remote=new ProjectWindow(denied,brain,()=>true);
        remote.AttachResearch(new(),search,localReader:false);
        remote.AutoLookup.IsChecked=true;
        remote.ShareApi.IsChecked=true;
        Verify(remote.AllowApi && !server.Pending() && remote.ResearchPreview==null,"approval alone is not an API call");
        var request=RequestAsync("{\"need\":[\"1\"],\"extra\":[\"not-in-document\"]}");
        var consent=denied with {AllowProjectApi=true};
        var apiScan=remote.TakeResearch(consent);
        remote.Close();
        var payload=await request.WaitAsync(ct);
        while(apiScan.Busy)await Task.Delay(10,ct);
        Verify(payload.Contains("YOLOv8") && !payload.Contains("private-filename") && !payload.Contains("@example") &&
            apiScan.UsedModel && apiScan.Ready==1 && search.Calls.SequenceEqual(["YOLOv8","YOLOv8"]) && !server.Pending(),
            "one opted-in API screening, no generated query text or extra review fee");
        var reopen=new ProjectWindow(consent,brain,()=>true,true);
        reopen.AttachResearch(apiScan,search,localReader:false);
        Verify(reopen.ResearchPreview==apiScan && reopen.TakeResearch(consent)==apiScan &&
            !server.Pending() && search.Calls.Count==2,"reopen uses cached results also on API-only installations");
        reopen.Close();
        apiScan.Disable();
        // A project without an existing overview must not incur a separate
        // second model request for the same material.
        var raw=ProjectLibrary.Create([],"借助 YOLOv8 定位生产线上的瑕疵。",ct)!;
        var proposed=web with {Project=raw,AllowProjectApi=false};
        var both=new ProjectWindow(proposed,brain,()=>true);
        both.AttachResearch(new(),search,localReader:false);
        both.AutoLookup.IsChecked=true;
        both.ShareApi.IsChecked=true;
        var combined=RequestAsync("{\"need\":[1],\"extra\":[],\"summary\":\"借助 YOLOv8 定位瑕疵。\"}");
        var applied=proposed with {AllowProjectApi=true};
        var single=both.TakeResearch(applied);
        both.Close();
        ApplySettings(applied,research:single);
        var combinedText=await combined.WaitAsync(ct);
        while(single.Busy)await Task.Delay(10,ct);
        Verify(combinedText.Contains("summary") && combinedText.Contains("YOLOv8") &&
            single.IncludesOverview && single.UsedModel && single.Ready==1 && ReferenceEquals(single,currentChat.Reading)
            && options.Project!.Summary=="借助 YOLOv8 定位瑕疵。" && !server.Pending() && preparation==null &&
            search.Calls.Count==3,"one remote call for combined overview and concept selection");
        ApplySettings(web with {Project=a with {Strict=true},AllowProjectApi=false});
        log("PASS API-only project reading at application time, independent permissions, filtered evidence, no duplicate calls");
    }
}
#endif
