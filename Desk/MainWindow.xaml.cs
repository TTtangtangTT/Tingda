using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace EchoDesk;

public partial class MainWindow : Window
{
    private Options options = new();
    private readonly LocalBrain brain = new();
    private List<Utterance> speech => currentChat.Speech;
    private List<Turn> history => currentChat.Turns;
    private readonly Queue<Turn> pending = [];
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private IReadOnlyList<PlaybackDevice> devices = [];
    private bool appMode, loadingSources, waitingForSpeech;
    private ListeningSession? session;
    private Turn? current, active, arriving;
    private CancellationTokenSource? generation;
    private bool consented, compact, closing, running, warming, isWarm, stopping, shownQuietHint;
    private int audioVersion, lastLevel, scrollVersion;
    private Rect previousBounds;
    private WindowState previousState;
    private AutoMode Policy => (AutoMode)Math.Max(0, AutoPicker.SelectedIndex);
    private static Visibility ShowWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
    private sealed class Turn(string text, string source, string context, Options config, bool demo, bool? wasDirect=null)
    {
        public readonly string Question = text, Source = source, Context = context;
        public DateTimeOffset Time { get; init; } = DateTimeOffset.Now;
        public readonly bool Demo = demo;
        public readonly bool Remote = config.Remote;
        public readonly bool DirectOnly = wasDirect ?? (config.Project?.Strict == true);
        public readonly int Scope = config.Scope;
        public readonly Scene Topic = config.Scene;
        public Options? Config = config;
        public readonly StringBuilder Buffer = new();
        public string Answer = "", State = "等待生成", Error = "";
        // A correction always has its own clean stream. This snapshot is for the
        // reader only: never include it in prompts, citations or exported answers.
        public string? BeforeRevision;
        public bool Revised;
        public bool Readable => Answer.Length >= 18 ||
            (Answer.Length >= 5 && (Answer.IndexOfAny(['。','！','？','\n','!','?'])>=0 ||
                (firstWordAt!=0 && Stopwatch.GetElapsedTime(firstWordAt).TotalSeconds>=1.6)));
        public string Reference = "";
        public CheckFigures? Figures, Measurements;
        public bool MissingFigure, Direct;
        private int shown;
        private long firstWordAt;
        public void RefreshAnswer(bool done = false)
        {
            string draft;
            lock (Buffer)
            {
                if (shown == Buffer.Length && !done)
                {
                    if (BeforeRevision!=null && Readable) BeforeRevision=null;
                    return;
                }
                shown = Buffer.Length;
                draft = Buffer.ToString();
                if (done) Buffer.Clear();
            }
            if (firstWordAt==0 && !string.IsNullOrWhiteSpace(draft)) firstWordAt=Stopwatch.GetTimestamp();
            if (Figures != null) draft = Figures.Display(draft, out MissingFigure);
            else if(Measurements!=null) draft=Measurements.GuardMeasurements(draft,out MissingFigure);
            Answer = done ? draft.Trim() : draft;
            if (Readable || done && Error.Length==0 && State!="已停止" && Answer.Length>0) BeforeRevision=null;
        }
        internal int UsedRounds;
        internal int CompressedRounds;
        // For local inspection during this session only. Not archived, exported or indexed.
        internal string UsedContext="", InitialContext="";
        internal string FocusQuestion="",FocusBackground="",ModelSummary="",AnalysisSource="",Phase="";
        internal bool LongInput,ReusedReview,Analyzed;
#if VERIFICATION
        internal string ModelTrace="";
#endif
        internal string DisplayQuestion=>FocusQuestion.Length>0?FocusQuestion:Question;
        public TimeSpan First;
    }
    public MainWindow()
    {
        InitializeComponent();
        chats.Add(currentChat);
        LoadAnswerService();
        ResumeWeb();
        InitPrivacy();
        RefreshLocalEntry();
        _ = Task.Run(ReadingFonts.List);
        PreviewMouseWheel += ScaleByWheel;
        AnswerHeader.SizeChanged+=(_,_)=>FitAnswerHeader();
        PreviewLook(look);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        for (int i = 0; i < 30; i++)
        {
            var part = new Border { CornerRadius = new(2), Margin = new(1, 0, 1, 0) };
            part.SetResourceReference(Border.BackgroundProperty,"Idle");
            Meter.Children.Add(part);
        }
        AutoPicker.ItemsSource = new[] { "识别提问", "逐句回答", "仅转写" };
        AutoPicker.SelectedIndex = 0;
        InitSources();
        ScenePicker.ItemsSource = Questions.Scenes;
        ScenePicker.SelectedIndex = 0;
        SourceMode.Visibility = ShowWhen(ProcessAudio.Supported);
        timer.Tick += Tick;
        timer.Start();
        currentChat.Dirty=false;
#if !VERIFICATION
        Loaded += async (_, _) => await StartAutoSave();
#endif
        Loaded += async (_, _) => await InitialSource();
        if (SystemParameters.WorkArea.Width < MinWidth || SystemParameters.WorkArea.Height < MinHeight) SetCompact(true);
    }

    private void Notify(string? text = null)
    {
        NoticeText.Text = text ?? "";
        Notice.Visibility = ShowWhen(!protectionLost && !string.IsNullOrWhiteSpace(text));
    }
    private void Dismiss(object sender, RoutedEventArgs e) => Notify();
    private void Post(Action callback)
    {
        if (!Dispatcher.HasShutdownStarted) _ = Dispatcher.InvokeAsync(() => { if (!closing) callback(); });
    }
    private void SceneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ScenePicker.SelectedIndex < 0) return;
        lastSpoken=null;
        options = options with { Scene = (Scene)ScenePicker.SelectedIndex };
        UpdateOptions();
        if(!swapping && options.Project!=null) PrimeOnly();
        if(!swapping) TouchChat();
    }
    private void UpdateOptions()
    {
        bool notes = options.Project != null;
        SetInk(NotesButton, notes ? "Sea" : "ButtonInk");
        SetBack(NotesButton, notes ? "Wash" : "TransparentBrush");
        NotesText.Text = options.Project is { Files.Length: > 0 } docs ? $"资料 · {docs.Files.Length}" : notes ? "已加资料" : "背景资料";
        NotesButton.ToolTip = options.Project is { } p
            ? $"项目资料共 {p.Characters:N0} 字　·　{(p.Strict ? "仅依据资料" : "优先参考资料")}　Ctrl+B"
            : "批量导入项目文件、简历或论文　Ctrl+B";
        EngineTag();
        UpdateChatBar();
        UpdatePrivacyNote();
        StarterHeading.Text = options.Scene switch
        {
            Scene.Defence => "从一个答辩问题开始",
            Scene.Technical => "试着回答一道技术题",
            Scene.General => "试一个常见问题",
            _ => "从一个面试问题开始"
        };
        if (options.Project != null) StarterHeading.Text="围绕资料提问";
        RefreshStarterCaption();
        PromptNotesText.Text = notes ? "查看项目概览或修改背景资料" : options.Scene switch
        {
            Scene.Interview => "添加简历或项目资料，让回答更贴合你的经历",
            Scene.Defence => "添加论文摘要、实验数据或主要结论",
            _ => "补充项目资料或讨论背景"
        };
        Examples.Children.Clear();
        var samples=options.Project?.Topics.Samples(options.Scene)??Questions.Samples(options.Scene);
        foreach (var question in samples)
        {
            var row = new DockPanel();
            var arrow = new TextBlock { Style = (Style)FindResource("Glyph"), Text = "\uE72A", FontSize = 14, Margin = new(10, 0, 0, 0) };
            LabelInk(arrow, "Sea");
            DockPanel.SetDock(arrow, Dock.Right);
            row.Children.Add(arrow);
            var index = new TextBlock { Text = (Examples.Children.Count + 1).ToString("D2"), FontFamily = new FontFamily("Segoe UI"), FontWeight=FontWeights.SemiBold, FontSize=12, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
            LabelInk(index, "Sea");
            var badge = new Border { Child=index, Width=29, Height=26, Margin=new(0,0,12,0), CornerRadius=new(7) };
            badge.SetResourceReference(Border.BackgroundProperty,"Wash");
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            var sample = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 15 };
            sample.SetResourceReference(TextBlock.FontFamilyProperty, "ReadingFont");
            LabelInk(sample, "Ink");
            row.Children.Add(sample);
            Button b = new() { Content = row, Style = (Style)FindResource("Example") };
            System.Windows.Automation.AutomationProperties.SetName(b, question);
            b.Click += (_, _) => Ask(question, "示例问题", "");
            Examples.Children.Add(b);
        }
    }
    private void ShowAbout(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();
    private void RefreshLocalEntry()
    {
        EngineTag();
        RefreshStarterCaption();
    }
    private void ShowLocalModels(object sender, RoutedEventArgs e)
    {
        if(!CanChooseAnswerModel) return;
        CloseAnswerModelMenu();
        LocalModels.Open(this, AnswerOptions(false) with {Endpoint="",Key="",Model=""});
        UpdateOptions();
    }
    private void EngineTag()
    {
        // The selector describes future requests. The source on the question
        // belongs to the displayed answer, including demos and restored chats.
        var label=AnswerModelLabel(options,LocalBrain.Installed);
        if(current is {} turn)
        {
            string origin=AnswerOrigin(turn);
            if(Origin.Text!=origin) Origin.Text=origin;
        }
        if(EngineLabel.Text==label) return;
        EngineLabel.Text=label;
        SetInk(ModelEntry,options.UsesApi?"AlertInk":"Sea");
        SetBack(ModelEntry,options.UsesApi?"AlertBackground":"Wash");
        string hint=label=="获取模型"?"获取本地模型或接入 API":$"下一问使用{label}，点击切换回答模型";
        ModelEntry.ToolTip=$"{hint}\n本地模型 {LocalBrain.ModelId}";
        System.Windows.Automation.AutomationProperties.SetName(ModelEntry,hint);
    }
    private void AutoChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AutoPicker.SelectedIndex < 0) return;
        lastSpoken=null;
        RefreshStarterCaption();
        if (Policy == AutoMode.Manual) DropPending();
        if(!swapping) TouchChat();
    }
    private void RefreshStarterCaption()
    {
        var selected=AnswerOptions(false);
        StarterCaption.Text = selected.Project is {} project
            ? (project.Summary.Length>0 && !project.Strict ? Questions.Limit(project.Summary.ReplaceLineEndings("  "),104) :
              project.Topics.Words.Length>0 ? "关键词　"+string.Join("、",project.Topics.Words.Take(5)) :
              (project.Files.Length>0?$"已导入 {project.Files.Length} 份文件。":"已添加补充说明。"))+
              (project.Strict?"\n只在本机查找原文。点击「核对资料」查看出处。":
               selected.UsesApi?"\n本聊天允许向所选接口发送问题和相关片段。":
               currentChat.Reading.Enabled?"\n提问时使用已查到的资料。点「核对资料」查看原文和网页出处。":
               "\n在本机查找原文。可在「项目资料」中勾选「联网分析」。")
            : !selected.Remote && !LocalBrain.Installed
            ? "点上方「获取模型」安装本地回答模型，或在「模型设置」中接入 API。仅转写和查找原文可直接使用。"
            : Policy switch
        {
            AutoMode.Manual => "现在只做转写。想看回答时，点一句转写或输入问题。",
            AutoMode.Each => "听答会逐句回答，跳过简短的寒暄。",
            _ => "开始收听后，听答会在这里回答识别到的问题。也可以先试试下面的问题。"
        };
    }
    private void FinishPhrase(object sender, RoutedEventArgs e)
    {
        if (running) session?.FlushPhrase();
    }
    private async Task WarmAsync(Options config)
    {
        if (warming || isWarm || closing || readingWarmup!=null) return;
        warming = true;
        try
        {
            var seed = Questions.Build(config, "", "", null);
            await brain.WarmupAsync(lifetime.Token, seed.System, seed.User);
            isWarm = true;
        }
        catch (Exception ex) when (!closing && ex is not OperationCanceledException) { Notify(ex.Message); }
        catch (Exception) when (closing) { }
        finally { warming = false; }
    }
    internal async Task Listen(bool demo, bool fast = false, PlaybackApp? target = null, int examplePauseMs = 2200)
    {
        if (session != null || closing || loadingSources) return;
        if (!demo && (appMode ? target==null || !target.SameInstance(SelectedApp) : target!=null || SelectedId==null))
        {
            consented=false;
            Notify("收听来源发生了变化，已暂停启动。");
            return;
        }
        Notify();
        stopping = running = shownQuietHint = waitingForSpeech = false;
        lastSpoken=null;
        var run = session = new ListeningSession(demo, demo ? null : SelectedId, fast, target) {ExamplePauseMs=examplePauseMs};
        int version = ++audioVersion;
        void Dispatch(Action a) => Post(() => { if (audioVersion == version && session == run) a(); });
        run.Ready += () => Dispatch(() => { running = true; AudioControls(); });
        run.Backlog += () => Dispatch(() => Notify("处理速度暂时跟不上播放，部分音频已跳过。请关闭其他高负载程序。"));
        run.Interim += (text,gapMs) => Dispatch(() => ShowDraft(text,gapMs,demo));
        run.WaitingChanged += value => Dispatch(() => SetWaiting(value));
        run.Final += (text,gapMs,cut) => Dispatch(() => AcceptText(text,demo,gapMs,cut));
        AudioControls();
        if (LocalBrain.Installed && (demo || (Policy!=AutoMode.Manual && !options.UsesApi && options.Project?.Strict!=true)))
            _ = WarmAsync(AnswerOptions(demo));
        try { await run.RunAsync(); }
        catch (Exception ex)
        {
            if (!closing)
            {
                if (target!=null && !target.IsCurrent()) { consented=false; AppPicker.Choose(null); }
                Notify("收听已停止。" + (ex is System.Runtime.InteropServices.COMException ? "设备不可用，请刷新并选择会议正在使用的播放设备。" : ex.Message));
            }
        }
        finally
        {
            if (session == run && !closing)
            {
                session = null;
                ResumeLocalAnalysis();
                lastSpoken=null;
                stopping = running = waitingForSpeech = false;
                DraftText.ClearValue(TextBlock.TextProperty);
                DraftBox.Visibility = Visibility.Collapsed;
                AudioControls();
                if (demo && !speech.Any(s => s.Demo) && Notice.Visibility != Visibility.Visible) Notify("示例未识别到文字，请重新试用。");
            }
        }
    }
    private void ShowDraft(string text, int? gapMs=null, bool demo=false)
    {
        var combined=ProspectiveQuestion(text,gapMs,demo);
        previewingContinuation=combined!=null;
        if (combined!=null) text=combined;
        Intro.Visibility = ShowWhen(text.Length==0 && speech.Count==0);
        DraftBox.Visibility = ShowWhen(text.Length>0);
        // A partial decoder often puts a question mark in the middle of a
        // sentence. Keep the transcript literal until we have a real endpoint.
        DraftText.Text = text.Length==0 ? "" : text.TrimEnd('。','？','?','!','！','，',',','…','.') + "…";
        SetWaiting(waitingForSpeech);
        FeedScroll.ScrollToEnd();
    }
    private void SetWaiting(bool value)
    {
        waitingForSpeech=value;
        DraftState.Text = previewingContinuation ? "正在听取补充" : value ? "等待续说 · 自动合并" : "正在转写";
        if (DraftBox.Visibility != Visibility.Visible) return;
        ShowMiniLine(DraftText.Text,previewingContinuation ? "补充中 · " : value ? "等待续说 · " : "");
    }
    private void ShowMiniLine(string full, string label="")
    {
        // Preserve the topic and show new words at the same time even when
        // three wrapped lines cannot fit the complete question.
        MiniLive.ToolTip=stealth ? null : full;
        int limit=(int)Math.Clamp(MiniLive.ActualWidth/Math.Max(MiniLive.FontSize,1)*2.55,46,140)-label.Length;
        int head=limit/3;
        MiniLive.Text=label+(full.Length<=limit ? full :
            Questions.Limit(full,head).TrimEnd('…')+Questions.Limit(full,limit-head-1,true));
    }
    private void AudioControls()
    {
        bool busy = session != null, demo = session?.Demo == true;
        if(protectionLost && !busy) PrivateStart.Visibility=Visibility.Collapsed;
        UpdateChatBar();
        SourceMode.IsEnabled = DevicePicker.IsEnabled = AppPicker.IsEnabled = Refresh.IsEnabled = ExampleAudio.IsEnabled = !busy && !loadingSources;
        Start.IsEnabled = MiniStart.IsEnabled = !stopping && (busy || SourceReady);
        SetBack(Start,busy ? "StopFill" : "CTA");
        SetBack(MiniStart,busy ? "StopFill" : "CTA");
        StartIcon.Text = busy ? "\uE71A" : "\uE768";
        StartText.Text = stopping ? "正在停止…" : busy ? (demo ? "停止试用" : "停止收听") : loadingSources ? "正在检查来源…" : "开始收听";
        MiniStart.Content = StartText.Text;
        MiniBar.Visibility = ShowWhen(compact && busy);
        MiniDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, running ? "Sea" : "Muted");
        CutSentence.Visibility = ShowWhen(running && !demo && !stopping);
        Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, running ? "Sea" : "Muted");
        LiveLabel.Text = !busy ? "未收听" : stopping ? "收尾中" : !running ? "加载中" : demo ? "试用中" : "收听中";
        LabelInk(LiveLabel,busy ? "Sea" : "Muted");
        MiniLive.Text = !busy ? SourceLabel : LiveLabel.Text + " · " + (demo ? "内置音频" : SourceLabel);
        MiniLive.ToolTip = stealth ? null : MiniLive.Text;
        MiniStart.ToolTip = stealth ? null : "Ctrl+R  ·  " + SourceLabel;
        if (busy && DraftBox.Visibility==Visibility.Visible) SetWaiting(waitingForSpeech);
        if (!running) { Time.Text = "00:00"; SetLevel(0); }
        Intro.Visibility = ShowWhen(speech.Count == 0 && DraftBox.Visibility != Visibility.Visible);
        IntroTitle.Text = !busy ? "准备接收会议声音" : !running ? "正在加载语音模型…" : demo ? "正在识别内置示例" : "正在等待对方说话";
        IntroText.Text = !busy ? (appMode ? (AppPicker.Selected == null ? "打开会议后选择应用\n支持按名称搜索" :
            SelectedApp == null ? "还没有检测到音频来源\n会议开始后请刷新" :
            AppPicker.Selected.Group.Browser ? "将自动匹配浏览器音频\n其他标签页的声音也可能被收听" :
            "自动匹配应用音频\n说话中途停顿时会保留前文") : "选择和会议相同的扬声器或耳机\n只收听播放声，不打开麦克风") :
            demo ? "示例提问会停顿约 2 秒再继续\n全程只处理内置音频" : "声音到达时，上方音量条会亮起";
        ExampleAudio.Visibility = ShowWhen(!busy);
        Clear.IsEnabled = !busy && (speech.Count + history.Count > 0);
    }
    private void FeedSizeChanged(object sender, SizeChangedEventArgs e)
    {
        Wave.Visibility = ShowWhen(e.NewSize.Height >= 218);
        IntroTitle.Visibility = ShowWhen(e.NewSize.Height >= 130);
        IntroText.Visibility = ShowWhen(e.NewSize.Height >= 86);
    }
    private void Tick(object? sender, EventArgs e)
    {
        TickAutoSave();
        if (session != null && running)
        {
            var elapsed = session.Elapsed;
            Time.Text = elapsed.ToString(elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss");
            int peak = session.TakeLevel();
            SetLevel(Math.Max(lastLevel - 3, Math.Clamp((int)(30 + 10 * Math.Log10(Math.Max(1, peak) / 32768.0)), 0, 30)));
            if (!shownQuietHint && session.QuietFor.TotalSeconds > 14 && !session.Demo)
            {
                shownQuietHint = true;
                if (speech.Count == 0) IntroText.Text = appMode ? "暂未收到播放声\n请确认会议已开始且可以听到对方" : "尚未收到播放声。请检查会议扬声器\n是否与上方设备一致。";
            }
        }
        if (active != null)
        {
            active.RefreshAnswer();
            if (arriving==active && active.Readable) ShowTurn(active);
            else if (current == active) UpdateAnswer();
        }
    }
    private void SetLevel(int n)
    {
        if (lastLevel == n) return;
        for (int i = Math.Min(lastLevel, n); i < Math.Max(lastLevel,n); i++)
            ((Border)Meter.Children[i]).SetResourceReference(Border.BackgroundProperty, i < n ? "Sea" : "Idle");
        lastLevel = n;
    }
    private void AddTranscript(Utterance u, bool revised)
    {
        if (revised)
        {
            speech[^1]=u;
            Feed.Children.RemoveAt(Feed.Children.Count-1);
        }
        else speech.Add(u);
        TouchChat();
        DrawTranscript(u,revised);
    }
    private void DrawTranscript(Utterance u,bool revised)
    {
        ShowMiniLine(u.Text);
        var stack = new StackPanel();
        string tag = (u.Demo ? "试用  ·  " : "") + u.When.ToString("HH:mm:ss") + (u.IsQuestion ? "    提问" : "") + (revised ? "  ·  已合并补充" : "");
        var time = new TextBlock { Text = tag, FontSize = 12 };
        LabelInk(time, u.IsQuestion ? "Sea" : "Muted");
        stack.Children.Add(time);
        var speechText = new TextBlock { Text = u.Text, Margin = new(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        LabelInk(speechText, "Ink");
        speechText.SetResourceReference(TextBlock.FontFamilyProperty,"ReadingFont");
        speechText.SetResourceReference(TextBlock.FontSizeProperty,"TranscriptSize");
        speechText.SetResourceReference(TextBlock.LineHeightProperty,"TranscriptLeading");
        stack.Children.Add(speechText);
        Button line = new()
        {
            Content = stack, Style = (Style)FindResource("Flat"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new(10, 8, 10, 9), Margin = new(0, 3, 0, 3),
            ToolTip = "点击生成回答。右键可以修改问题或复制文字。"
        };
        SetBack(line, u.IsQuestion ? "Wash" : "TransparentBrush");
        line.Click += (_, _) => Ask(u.Text, u.Demo ? "音频试用" : "选中转写", u.Scope==options.Scope?u.Context:"", false, u.Demo);
        line.ContextMenu = MenuFor(u);
        Feed.Children.Add(line);
        if (Feed.Children.Count > 350) Feed.Children.RemoveAt(0);
        FeedScroll.ScrollToEnd();
        Export.IsEnabled = true;
    }
    private ContextMenu MenuFor(Utterance u)
    {
        var menu = new ContextMenu { Style=(Style)FindResource("ActionMenu") };
        var edit = new MenuItem { Header = "修改问题" };
        edit.Click += (_, _) => PutQuestion(u.Text);
        menu.Items.Add(edit);
        var copy = new MenuItem { Header = "复制文字" };
        copy.Click += (_, _) => ClipboardText(u.Text);
        menu.Items.Add(copy);
        return menu;
    }
}
