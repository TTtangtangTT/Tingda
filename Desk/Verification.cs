#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EchoDesk;
public partial class App
{
    private async Task VerifyAsync(string folder)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Directory.CreateDirectory(folder);
        string log = Path.Combine(folder, "verification.txt");
        File.WriteAllText(log, $"Runtime {Environment.Version}\n");
        void Say(string s) => File.AppendAllText(log, s + Environment.NewLine);
        try
        {
            await new MainWindow().VerifyApp(folder, Say);
            Say("PASS integration");
            Shutdown(0);
        }
        catch (Exception ex) { Say("FAILED " + ex); Shutdown(1); }
    }
}
public partial class MainWindow
{
    private static void Verify(bool ok, string key) { if (!ok) throw new Exception(key); }
    private static void Picture(FrameworkElement element, int width, int height, string file, ContextMenu? popup=null)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var c = drawing.RenderOpen())
        {
            c.DrawRectangle((Brush)element.FindResource(element is Grid g && g.Name == "Root" ? "Page" : "Surface"), null, new Rect(0,0,width,height));
        }
        bitmap.Render(drawing);
        bitmap.Render(element);
        if(popup?.PlacementTarget is FrameworkElement anchor)
        {
            // Render the actual popup at its placement target without creating
            // a visible window or capturing anything on the user's desktop.
            popup.Measure(new Size(popup.MaxWidth,height));
            popup.Arrange(new Rect(popup.DesiredSize));
            popup.UpdateLayout();
            var at=anchor.TranslatePoint(new Point(0,anchor.ActualHeight+popup.VerticalOffset),element);
            var bounds=new Rect(at,popup.RenderSize);
            Verify(bounds.Height>100 && bounds.Right<=width && bounds.Bottom<=height,"model menu layout");
            using(var c=drawing.RenderOpen())c.DrawRectangle(new VisualBrush(popup),null,bounds);
            bitmap.Render(drawing);
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    private static async Task MockEndpoint()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        var fake = new Options(Remote:true, Endpoint:"http://127.0.0.1:" + endpoint.Port + "/v1/chat/completions", Model:"test");
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(ct.Token);
            using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            int n = 0;
            bool chunked = false;
            while (await reader.ReadLineAsync(ct.Token) is {Length:>0} header)
            {
                if (header.ToLowerInvariant().StartsWith("content-length:")) n = int.Parse(header[15..]);
                if (header.EndsWith("chunked")) chunked = true;
            }
            if (chunked)
            {
                while (true)
                {
                    n = Convert.ToInt32(await reader.ReadLineAsync(ct.Token), 16);
                    if (n == 0) break;
                    await reader.ReadBlockAsync(new char[n], ct.Token);
                    await reader.ReadLineAsync(ct.Token);
                }
                await reader.ReadLineAsync(ct.Token);
            }
            else if (n > 0) await reader.ReadBlockAsync(new char[n], ct.Token);
            var body = "data: {\"choices\":[{\"delta\":{\"content\":\"测\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"试\"}}]}\n\ndata: [DONE]\n\n";
            await stream.WriteAsync(Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n" + body),ct.Token);
        },ct.Token);
        var reply = "";
        await OnlineAnswer.AnswerAsync(fake,new("system","question"),s => reply += s,ct.Token);
        await server;
        Verify(reply == "测试", "stream response");
        Verify(OnlineAnswer.Validate(fake with { Endpoint="http://example.org/path" })!=null, "unsafe URL");
        Verify(OnlineAnswer.Validate(fake with { Endpoint="https://example.org/path?key=hidden" })!=null, "key in query");
        Verify(OnlineAnswer.Validate(fake with { Endpoint="https://example.org/path" })!=null, "missing external key");
        Verify(OnlineAnswer.Validate(fake with { Endpoint="https://example.org/path",Key="test" })==null, "valid endpoint");
    }

    private void VerifyPrivateLayout(bool enabled)
    {
        _=new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
        SetPrivacy(enabled);
        Verify(stealth==enabled && HeaderFrame.Visibility==ShowWhen(!enabled) && LeftPanel.Visibility==ShowWhen(!enabled) &&
            StealthToggle.IsChecked==enabled && (!enabled || Topmost && !protectionLost),"single protected floating layout");
    }

    internal async Task VerifyApp(string folder, Action<string> log)
    {
        string Out(string name) => Path.Combine(folder, name);
        async Task Until(Func<bool> predicate, int seconds = 35)
        {
            var sw = Stopwatch.StartNew();
            while (!predicate()) { if (sw.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Wait " + Status.Text + " " + NoticeText.Text); await Task.Delay(55); }
        }
        void Save(string name, int width = 1054, int height = 705) => Picture(Root,width,height,Out(name+".png"));
        if(Environment.GetEnvironmentVariable("ECHODESK_LAYOUT_ONLY")=="1")
        {
            SetSourceMode(true);
            AppPicker.Populate(AppEntry.Describe(AppCatalog.Group(
                [new PlaybackApp(991,"wemeetapp",132000000000000000L,true,true,true)])),null,true);
            AudioControls();
            Save("home");
            Save("home-small",764,481);
            Verify(SettingsButton.ActualWidth>=32 && LookButton.ActualWidth>=32 && ChatCaption.ActualWidth>20 &&
                StealthToggle.ActualWidth>=34 && !stealth && LeftPanel.Visibility==Visibility.Visible &&
                ChatBar.ActualHeight<=42,"single normal toolbar");
            VerifyPrivateLayout(true);
            Save("waiting",379,441);
            VerifyPrivateLayout(false);
            Ask("请简单介绍一下你自己。","手动提问","");
            Save("answered");
            VerifyPrivateLayout(true);
            Save("private",450,480);
            VerifyPrivateLayout(false);
            Save("restored",764,481);
            Verify(Output.Text.Contains("[姓名]") && !Topmost && !stealth,"full answer on restore");
            options=options with {QuestionWeb=true};
            UpdateOptions();
            var extended=new Turn("假设画面里有很多人在排队，目标不断被遮挡，模型的检测结果时好时坏，能不能结合具体的跟踪流程解释一下，为什么 ByteTrack 能够减少轨迹中断？","手动提问","",options,false)
            {
                Config=null,State="已完成",Answer="先匹配高分框，再用低分框找回一部分没有匹配上的目标。这样可以减少短暂遮挡时的跟丢。",
                WebLabel="网页补充",WebText="ByteTrack  先用高分检测框匹配已有轨迹，再用低分框找回部分漏配目标。",WebReference="合成示例"
            };
            ShowTurn(extended);
            Input.Text="在路口，\n车辆拥挤时，\n遮挡变得频繁，\n还适用吗？";
            Save("web-long-compact",764,481);
            log($"Long web / short viewport: answer={Output.ActualHeight:0} note={WebCard.ActualHeight:0} editor={Input.ActualHeight:0} question={QuestionText.ActualHeight:0}");
            Verify(Output.ActualHeight>=45 && WebCard.ActualHeight>0,"long web question still leaves answer readable in a short window");
            VerifyPrivateLayout(true);
            Save("web-long-private",380,440);
            Verify(Output.ActualHeight>=45 && WebCard.ActualHeight>0,"private long web answer readable");
            VerifyPrivateLayout(false);
            log("PASS single toolbar, narrow window, private protection, response and restore");
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_LIVEDRAFT_ONLY")=="1")
        {
            await VerifyLiveDraft(log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_LIVEPROJECT_ONLY")=="1")
        {
            await VerifyLiveProject(folder,log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_LIVEAUDIO_ONLY")=="1")
        {
            await VerifyLiveAudio(log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_LIVELATENCY_ONLY")=="1")
        {
            await VerifyLiveLatency(folder,log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_QUESTIONAUDIO_ONLY")=="1")
        {
            await VerifySearchAudio(log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_SMART_LOCAL_ONLY")=="1")
        {
            await VerifySmartSelections(log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_SMART_ONLINE")=="1")
        {
            await VerifySmartOnline(folder,log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_QUESTIONWEB_ONLINE")=="1")
        {
            await VerifyQuestionOnline(folder,log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_QUESTIONWEB_ONLY")=="1")
        {
            await VerifyLiveApi(folder,log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_LIVEAPI_ONLY")=="1")
        {
            QuestionFocusChecks.Run(log);
            LiveFocusChecks.Run(log);
            await VerifyLiveApi(folder,log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_SEMANTICAPI_ONLY")=="1")
        {
            QuestionFocusChecks.Run(log);
            await VerifySemanticApi(folder,log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_SEMANTICLOCAL_ONLY")=="1")
        {
            await VerifySemanticLocal(folder,log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_MEMORY_ONLY")=="1")
        {
            VerifyConversationMemory(log);
            Close();
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_SAVELONG_ONLY")=="1" ||
            Environment.GetEnvironmentVariable("ECHODESK_RESUMELONG_ONLY")=="1")
        {
            await VerifyLongConversation(folder,log,Environment.GetEnvironmentVariable("ECHODESK_SAVELONG_ONLY")=="1");
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_SAVELOCAL_ONLY")=="1" ||
            Environment.GetEnvironmentVariable("ECHODESK_RESUMELOCAL_ONLY")=="1")
        {
            await VerifyLocalRestart(folder,log,Environment.GetEnvironmentVariable("ECHODESK_SAVELOCAL_ONLY")=="1");
            return;
        }
        if(Environment.GetEnvironmentVariable("ECHODESK_WEB_ONLINE")=="1")
        {
            await OnlineResearchCheck(folder,log);
            Close();
            return;
        }
        VerifyNotice(folder,log);
        if (Environment.GetEnvironmentVariable("ECHODESK_ABOUT_ONLY")=="1") { Close(); return; }
        await VerifyChats(folder,log);
        if(Environment.GetEnvironmentVariable("ECHODESK_CHATS_ONLY")=="1"){Close();return;}
        await ModelDownloadChecks.RunAsync(folder,log);
        if(Environment.GetEnvironmentVariable("ECHODESK_TEST_PUBLIC") is string portable)
        {
            var installer = new LocalModels(new Options());
            await installer.InspectAsync(true,portable);
            Verify(installer.InstallCard.Visibility==Visibility.Visible && installer.InstallActions.IsEnabled &&
                installer.FileState.Text.Contains("仅缺少本地回答模型") && installer.FileHint.Text.Contains("通过 SHA-256") &&
                installer.Issues.Visibility==Visibility.Collapsed,"portable model setup");
            Picture(installer.ModelRoot,614,669,Out("model-install.png"));
            Picture(installer.ModelRoot,394,359,Out("model-install-small.png"));
            Verify(installer.ModelScroll.ScrollableWidth<1,"model install fits narrow layout");
            installer.Close();
            log("PASS portable speech and runtime checks, model setup and narrow layout");
        }
        await VerifyImportBar(folder,log);
        if (Environment.GetEnvironmentVariable("ECHODESK_IMPORT_ONLY")=="1") { Close(); return; }
        bool modelsOnly=Environment.GetEnvironmentVariable("ECHODESK_MODELS_ONLY")=="1";
        if (modelsOnly || Environment.GetEnvironmentVariable("ECHODESK_CONTINUATION_ONLY")!="1")
            await VerifyLocalModels(folder, log);
        if (modelsOnly) { Close(); return; }
        if (Environment.GetEnvironmentVariable("ECHODESK_CONTINUATION_ONLY")=="1")
        {
            await VerifyLateReplies(folder,log);
            Close();
            return;
        }
        var cases = new[] { "为什么呢", "请简单介绍一下你自己。", "数据库索引为什么能提高查询速度", "这两个方案有什么区别", "你负责过哪些模块", "说一下过拟合的原因", "能不能详细说一下", "Explain your research.", "How do you handle a deadline", "请谈谈你最熟悉的项目", "你的研究主要解决了什么问题", "具体呢", "如何评估模型效果", "你有什么问题要问我吗", "那还有呢", "项目中碰到的最大困难是什么" };
        var noise = new[] { "好，谢谢。", "嗯", "你好", "我们先看一下第二章", "我来介绍一下公司的基本情况。", "好的，可以。", "我们刚才讨论了什么是模型正则化。", "今天的面试到这里结束。", "请稍等一下", "这一页主要是方法介绍。", "今天我们主要聊一下你的经历", "接下来我会问几个问题。", "OK", "能听到吗？", "请打开摄像头", "Can you hear me?" };
        foreach (var q in cases) Verify(Questions.IsQuestion(q), "missed question " + q);
        Verify(Questions.IsQuestion("I'd like to know how you measured the latency."), "indirect English question");
        foreach (var t in noise) Verify(!Questions.IsQuestion(t), "mistaken for question " + t);
        var first = Questions.Segment("这个项目要求将延迟减半。", DateTimeOffset.Now, [], false);
        var second = Questions.Segment("你会怎么做？", DateTimeOffset.Now, [first], false);
        Verify(second.Context.Contains("延迟") && !Questions.ShouldAsk(second, AutoMode.Questions, [second]), "turn context and duplicates");
        Verify(!Questions.ShouldAsk(second, AutoMode.Manual, []) && Questions.ShouldAsk(first, AutoMode.Each, []), "auto mode");
        var notes = "简历第一行\n" + new string('甲', 2800) + "\n使用卡尔曼滤波解决传感器噪声问题。";
        var longNotes=ProjectLibrary.Create([],notes,CancellationToken.None)!;
        Verify(longNotes.Select("如何解决传感器噪声", "",false).Any(x=>x.Text.Contains("卡尔曼")), "notes retrieval");
        var guard = new CheckFigures("我在 2024 年做的实验，平均误差 2.6 米，准确率为 83.5%。");
        var checkedText = guard.Display("2024年准确率为83.5%，误差2.6米。对照组为85%，做了三年。", out bool flagged);
        Verify(flagged && checkedText.Contains("83.5%") && checkedText.Contains("2024年") && checkedText.Contains("2.6米") && !checkedText.Contains("85") && !checkedText.Contains("三年"), "unsupported numbers");
        Verify(!CheckFigures.Applies(new(Scene.Technical), "请解释TCP三次握手。") && CheckFigures.Applies(new(Scene.Defence), "效果如何？"), "number check scope");
        var doc = Out($"测试文档-{Guid.NewGuid():N}.docx");
        using (var zip = new ZipArchive(File.Create(doc),ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
            writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>模拟文档</w:t></w:r></w:p></w:body></w:document>");
        }
        Verify(NotesFiles.Read(doc) == "模拟文档", "docx read");
        File.Delete(doc);
        if (Environment.GetEnvironmentVariable("ECHODESK_PDF") is string pdf)
        {
            string contents = NotesFiles.Read(pdf);
            Verify(contents.Contains("腾讯会议") && contents.Contains("停止收听") && contents.Contains("逐句回答"), "PDF read");
            log("PASS Chinese PDF import " + contents.Length + " chars");
        }
        log("PASS detection, prior context, dedupe, notes & DOCX import");
        await LoadDevices();
        log("Detected " + devices.Count + " playback endpoints. No capture.");
        Save("initial");
        Save("small",842,521);
        if (ProcessAudio.Supported)
        {
            AppMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(()=>!loadingSources);
            var apps=AppPicker.Entries;
            Verify(appMode && AppPicker.Visibility==Visibility.Visible && DevicePicker.Visibility==Visibility.Collapsed
                && apps.All(g=>g.Group.Members.All(x=>x.Id!=Environment.ProcessId)), "process audio picker");
            if (apps.FirstOrDefault(x=>x.Group.Targets.Count>0) is {} testApp)
            {
                AppPicker.Choose(testApp);
                Verify(Start.IsEnabled && SelectedApp != null && SelectedId == null, "application source selection");
                log("PASS playback app selection");
            }
            else log("SKIP selecting app (none visible)");
            AppPicker.Choose(null);
            Verify(!Start.IsEnabled && SelectedApp == null, "empty selection must not default to capture");
            VerifySourcePicker(folder,log,apps);
            SpeakerMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(()=>!loadingSources);
            Verify(!appMode && SelectedApp == null && (devices.Count == 0 || SelectedId != null), "back to device");
            log("PASS picker modes and return, no recording");
        }
        if (Environment.GetEnvironmentVariable("ECHODESK_PICKER_ONLY")=="1") { Close(); return; }
        var sampleProject=await VerifyProject(folder,log);
        var dlg = new ProjectWindow(options,brain,()=>false);
        Picture(dlg.ProjectRoot,856,659,Out("notes.png"));
        dlg.Close();
        var projectOptions=options with {Project=sampleProject};
        var populated=new ProjectWindow(projectOptions,brain,()=>false);
        Picture(populated.ProjectRoot,856,659,Out("library.png"));
        Picture(populated.ProjectRoot,672,439,Out("library-small.png"));
        Click(populated.SourceTab);
        populated.Query.Text="延时降低了多少？";
        Click(populated.Find);
        Verify(populated.Matches.Text.Contains("92") && populated.Matches.Text.Contains("压测"),"source search view");
        Picture(populated.ProjectRoot,856,659,Out("project-search.png"));
        populated.Close();
        var cfg = new Preferences(options);
        Picture((FrameworkElement)cfg.Content,574,629,Out("settings.png"));
        cfg.Provider.SelectedIndex=1;
        Picture((FrameworkElement)cfg.Content,574,629,Out("remote.png"));
        cfg.Close();
        var old = look;
        var style = new LookWindow(look, PreviewLook);
        Picture(style.LookRoot,571,685,Out("appearance.png"));
        Verify(style.FontPicker.Items.Count > 0, "font list");
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click((Button)style.ModeRow.Children[1]);
        Click((Button)style.PaintRow.Children[3]);
        style.Glass.Value = 22;
        style.TypeSize.Value = 22;
        style.Leading.Value = 150;
        Click(style.BoldToggle);
        Verify(style.Value is {Mode:"Dark",Accent:"#7251DD",Opacity:78,Size:22,Spacing:1.5,Bold:true}, "appearance preview");
        Picture(style.LookRoot,571,685,Out("night-controls.png"));
        Save("night");
        var darkProject=new ProjectWindow(projectOptions with {Remote=true,Endpoint="https://api.example.org/v1/chat/completions"},brain,()=>false);
        darkProject.Strict.IsChecked=true;
        Picture(darkProject.ProjectRoot,856,659,Out("night-library.png"));
        darkProject.Close();
        var darkCfg = new Preferences(options);
        Picture((FrameworkElement)darkCfg.Content,574,629,Out("night-settings.png"));
        darkCfg.Provider.SelectedIndex=1;
        Picture((FrameworkElement)darkCfg.Content,574,629,Out("night-remote.png"));
        darkCfg.Close();
        style.HexBox.Text="bad";
        Verify(!style.ApplyLook.IsEnabled && style.Value.Accent=="#7251DD","invalid colour");
        style.HexBox.Text="16B9AE";
        Verify(style.ApplyLook.IsEnabled && style.Value.Accent=="#16B9AE","custom colour");
        style.TypeSize.Value=34;
        style.Leading.Value=210;
        style.FontPicker.SelectedIndex=Math.Min(3,style.FontPicker.Items.Count-1);
        Picture(style.LookRoot,490,575,Out("max-controls.png"));
        Ask("请简单介绍一下你自己。", "手动提问", "");
        AutoPicker.SelectedIndex=2;
        AcceptText("您在这个项目中主要负责哪些工作？");
        Verify(Output.FontSize == 34 && Output.FontWeight == FontWeights.Bold && TextBlock.GetLineHeight(Output)==71, "live reading layout");
        Save("night-answer");
        VerifyPrivateLayout(true);
        Save("night-mini",379,441);
        style.TypeSize.Value=19;
        style.Leading.Value=155;
        Click(style.BoldToggle);
        Save("night-private",450,545);
        VerifyPrivateLayout(false);
        AutoPicker.SelectedIndex=0;
        foreach(var mode in new[]{"Light","Dark"})
        foreach(var color in Palette.Swatches.Select(x=>x.Hex).Concat(new[]{"#000000","#FFFFFF","#F9FF12","#000015","#D9ADA7"}))
        {
            var candidate=old with { Mode=mode,Accent=color };
            PreviewLook(candidate);
            Color Read(string key)=>((SolidColorBrush)FindResource(key)).Color;
            foreach (var key in new [] {"Surface","Wash"})
                Verify(Palette.Contrast(Read("Sea"),Read(key))>=4.5, mode + color + " accent contrast " + key);
            Verify(Palette.Contrast(Read("Ink"),Read("Surface"))>=7, "foreground contrast");
        }
        Click((Button)style.ModeRow.Children[2]);
        Verify(style.Value.Mode=="System", "system follows Windows");
        if (AppearanceData.FilePath.Length > 0)
        {
            CommitLook(style.Value);
            Verify(AppearanceData.Load()==style.Value, "round-trip appearance");
            CommitLook(old);
        }
        style.Close();
        PreviewLook(old);
        Verify(look==old && Palette.Current==old && Output.FontSize==old.Size,"revert look");
        ResetSession();
        log("PASS light/dark/system, 26 contrast checks, custom colors, opacity value, reading styles, undo");
        options=projectOptions;
        UpdateOptions();
        Save("project-home");
        options=new();
        UpdateOptions();
        if (Environment.GetEnvironmentVariable("ECHODESK_RENDER_ONLY") == "1")
        {
            options=projectOptions with {Project=sampleProject with {Strict=true}};
            UpdateOptions();
            Ask("你在项目中主要负责哪一部分？","手动提问","");
            await Until(()=>active==null);
            AcceptText("订单查询的时延降低了多少？");
            await Until(()=>active==null);
            CompareViews(Out("preview.png"));
            Save("narrow-project",842,521);
            Verify(ReferenceLabel.Visibility==Visibility.Collapsed && CheckReference.Visibility==Visibility.Visible && EngineLabel.ActualWidth>=49,"narrow reference control");
            Verify(LookButton.IsEnabled && LookButton.ActualWidth>=32 && HeaderFrame.Visibility==Visibility.Visible,"appearance command restored on leaving private mode");
            options=new Options();
            ResetSession();
            Ask("请简单介绍一下你自己。", "试用", "");
            VerifyPrivateLayout(true);
            Save("private", 450, 545);
            Save("mini", 379, 441);
            VerifyPrivateLayout(false);
            Save("restored");
            Close();
            return;
        }
        Input.Text = "请简单介绍一下你自己。";
        Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(Output.Text.Contains("[姓名]") && !Output.Text.Contains("张三"), "personal fallback");
        log("PASS template, manual submission");
        ResetSession();
        var clock = Stopwatch.StartNew();
        var demo = Listen(true,false);
        await Until(()=> !string.IsNullOrWhiteSpace(DraftText.Text) || demo.IsCompleted);
        log("Interim at " + clock.Elapsed + " " + DraftText.Text);
        Save("live");
        await Until(()=>waitingForSpeech || demo.IsCompleted);
        Verify(waitingForSpeech && DraftText.Text.Contains("数据库") && history.Count==0 && speech.Count==0 && DraftBox.Visibility==Visibility.Visible,
            "the demo keeps the unfinished question during silence");
        log("Pause at " + clock.Elapsed + " " + DraftText.Text);
        Save("real-pause");
        var pausedLine=CaptureLine(DraftBox);
        await Until(()=>!waitingForSpeech || demo.IsCompleted);
        Verify(DraftText.Text.Contains("数据库") && history.Count==0, "resuming speech does not erase the first part or start an early answer");
        await demo;
        log("demo finished at " + clock.Elapsed + " " + NoticeText.Text);
        Verify(speech.Count==1 && history.Count==1 && speech[0].Text.Contains("数据库索引") && speech[0].Text.Contains("提高查询速度") && speech[0].IsQuestion
            && history[0].Question==speech[0].Text,"one complete reply for a paused question");
        await Until(() => current != null && current.Answer.Length > 1 || active == null);
        log("Demo initial output " + clock.Elapsed + " " + Output.Text);
        await Until(() => active == null);
        log("Demo: " + QuestionText.Text + "\n" + Output.Text + "\n" + Status.ToolTip + ", all including audio " + clock.Elapsed);
        Verify(current?.State == "已完成" && Output.Text.Contains("索引") && Output.Text.Length > 15, "local answer");
        Verify(History.IsEnabled && MakeExport().Contains("索引"), "history and export");
        Save("answer");
        Verify(Feed.Children.Count==1,"exactly one visible transcript item after the pause");
        CompareTranscript(pausedLine,CaptureLine((FrameworkElement)Feed.Children[0]),Out("joined-demo.png"));
        await VerifyLongAudio(folder,log);
        VerifyPrivateLayout(true);
        Save("private",450,545);
        Save("mini",379,441);
        VerifyPrivateLayout(false);
        await VerifyLocalInterruption(log);
        ResetSession();
        options = options with { Project=ProjectLibrary.Create([],"我是小陈，计算机专业的应届生。在校园二手交易系统中，我负责搜索和订单功能。",CancellationToken.None) };
        Ask("请介绍一下你自己。", "手动提问", "");
        await Until(() => active == null);
        log("Intro " + Output.Text);
        Verify(Output.Text.Contains("搜索") && Output.Text.Contains("订单"),"resume answer");
        ResetSession();
        await Task.Run(() =>
        {
            using var converter = new Transcriber();
            var transcripts = new List<string>();
            converter.Final += transcripts.Add;
            var pipe = new LoopbackPcm(NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2), converter.Push);
            using var resource = typeof(App).Assembly.GetManifestResourceStream("EchoDesk.Example.wav")!;
            using var reader = new NAudio.Wave.WaveFileReader(resource);
            var bytes = new byte[320*2];
            var packet = new float[320*3*2];
            while (reader.Read(bytes,0,bytes.Length)>0)
            {
                for (int i=0;i<packet.Length;i++) packet[i] = BitConverter.ToInt16(bytes,(i/6)*2)/32768.0f;
                pipe.Push(System.Runtime.InteropServices.MemoryMarshal.AsBytes(packet.AsSpan()));
            }
            pipe.PadIdle(TimeSpan.FromSeconds(1.25));
            converter.Flush();
            Verify(transcripts.Count==1 && Questions.IsQuestion(transcripts[0]) && transcripts[0].Contains("查询速度"),"48k stereo capture through speech");
            log("PASS simulated 48k stereo callback through ASR: " + transcripts[0]);
        });
        AutoPicker.SelectedIndex = 2;
        AcceptText("你打算怎么验证这些结论？");
        Verify(history.Count == 0, "manual-only mode");
        ResetSession();
        AutoPicker.SelectedIndex = 0;
        ScenePicker.SelectedIndex = 1;
        options = options with { Project=ProjectLibrary.Create([],"我研究的是遥感影像中的云层遮挡问题。我使用临近日期的无云影像估计缺失像素。评估时，我使用模拟遮挡和平均绝对误差，验证重建效果。",CancellationToken.None) };
        UpdateOptions();
        AcceptText("我注意到你研究的数据有缺失。");
        AcceptText("你的研究主要解决了什么问题？");
        await Until(() => active == null);
        log("Defence " + Output.Text + "\n" + Status.ToolTip);
        Verify(history.Count == 1 && (Output.Text.Contains("云") || Output.Text.Contains("遥感")), "grounded defence");
        Verify(CheckReference.Visibility == Visibility.Visible && current!.Reference.Contains("遥感") && !Output.Text.Contains("85%"), "reference inspection");
        Save("defence");
        Ask("能举个例子吗？", "追问", "");
        await Until(() => current?.Answer.Length > 1 || active == null);
        Interrupt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => active == null);
        Verify(current?.State == "已停止", "cancel");
        options = new(Scene.Technical);
        Ask("简述哈希表的原理。", "手动提问", "");
        Ask("如何排查接口超时？", "会议提问", "", true);
        await Until(() => active == null && pending.Count == 0, 65);
        Verify(history[^1].State == "已完成" && history[^2].State == "已完成", "queued answers");
        log("Queue 1 " + history[^2].Answer + "\nQueue 2 " + history[^1].Answer);
        ResetSession();
        Verify(history.Count == 0 && speech.Count == 0 && Output.Text == "", "erase");
        await VerifyProjectAnswers(sampleProject,folder,log);
        await VerifyPrivateSpeech(folder,sampleProject,log);
        await VerifyLateReplies(folder,log);
        await MockEndpoint();
        log("PASS streaming mock, URL validation, queue, cancel, reset, screen renders");
        Close();
    }
}
#endif
