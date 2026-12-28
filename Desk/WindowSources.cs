using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class MainWindow
{
    // Until a source is chosen explicitly or consent is given, the meeting
    // may still be starting. Refresh once at Start, never mid-conversation.
    private bool automaticSource=true;
    private string? SelectedId => !appMode && DevicePicker.SelectedIndex is int i && i >= 0 && i < devices.Count ? devices[i].Id : null;
    private PlaybackApp? SelectedApp => appMode ? AppPicker.Target : null;
    private bool SourceReady => !loadingSources && (appMode ? SelectedApp != null : SelectedId != null);
    private string SourceLabel => appMode ? (AppPicker.Selected?.Name ?? "选择会议应用") : (DevicePicker.SelectedItem?.ToString() ?? "未收听");

    private void InitSources()
    {
        AppPicker.Changed += (_,_) => SelectionUpdated();
        AppPicker.ReloadRequested += async (_,_) => {
            Notify();
            await LoadDevices();
            if (!closing && appMode && AppPicker.IsVisible && AppPicker.IsEnabled && IsActive)
                AppPicker.Opener.IsChecked=true;
        };
    }

    private async Task InitialSource()
    {
        if (await TryActiveMeeting() || closing) return;
        SetSourceMode(false);
        await LoadDevices();
    }
    private bool SuggestMeeting(AppEntry[] rows)
    {
        if (!automaticSource || !rows.Any(x=>x.Active && x.Group.Meeting)) return false;
        SetSourceMode(true);
        ApplyApps(rows,null,null);
        return true;
    }
    private async Task<bool> TryActiveMeeting()
    {
        if (!ProcessAudio.Supported || !automaticSource || session!=null || loadingSources) return false;
        loadingSources=true;
        AudioControls();
        try
        {
            var rows=await Task.Run(AppEntry.Read);
            return !closing && session==null && SuggestMeeting(rows);
        }
        catch { return false; }
        finally { loadingSources=false; if (!closing) AudioControls(); }
    }
    private void SetSourceMode(bool mode)
    {
        appMode = mode;
        SetBack(AppMode,appMode ? "SelectedTab" : "TransparentBrush");
        SetInk(AppMode,appMode ? "Sea" : "Muted");
        SetBack(SpeakerMode,appMode ? "TransparentBrush" : "SelectedTab");
        SetInk(SpeakerMode,appMode ? "Muted" : "Sea");
        DevicePicker.Visibility = ShowWhen(!appMode);
        AppPicker.Visibility = ShowWhen(appMode);
        consented = false;
        Notify();
    }
    private async void ChangeMode(object sender, RoutedEventArgs e)
    {
        if (session != null || loadingSources) return;
        automaticSource=false;
        if (appMode == (sender == AppMode)) return;
        SetSourceMode(sender == AppMode);
        await LoadDevices(true);
    }

    private async Task LoadDevices(bool changed = false)
    {
        if (session != null || loadingSources || closing) return;
        var oldId = changed ? null : SelectedId;
        var oldGroup = changed ? null : AppPicker.Selected?.Group;
        var oldTarget = changed ? null : SelectedApp;
        loadingSources = true;
        AudioControls();
        try
        {
            if (appMode)
            {
                var rows = await Task.Run(AppEntry.Read);
                if (closing || session != null) return;
                ApplyApps(rows,oldGroup,oldTarget);
                return;
            }
            devices = await Task.Run(AudioCapture.ListDevices);
            if (closing || session != null) return;
            var names = devices.Select(x => (x.IsDefault ? "默认 · " : "") + x.Name).ToArray();
            DevicePicker.ItemsSource = names.Length > 0 ? names : ["未检测到播放设备"];
            DevicePicker.SelectedIndex = Math.Max(0,devices.ToList().FindIndex(x => x.Id == oldId));
            if (oldId != SelectedId) consented=false;
            if (names.Length == 0) Notify("没有可用的播放设备。请连接耳机或扬声器后刷新，也可以试用内置音频。");
        }
        catch (Exception)
        {
            consented=false;
            if (appMode) AppPicker.Populate([],null,false);
            else
            {
                devices = [];
                DevicePicker.ItemsSource = new[] { "无法读取收听来源" };
                DevicePicker.SelectedIndex = 0;
            }
            Notify("无法列出收听来源，请检查会议与 Windows 声音设置并刷新。仍可手动提问。");
        }
        finally { loadingSources = false; if (!closing) AudioControls(); }
    }

    private void ApplyApps(AppEntry[] rows, AppGroup? oldGroup, PlaybackApp? oldTarget)
    {
        AppPicker.Populate(rows,oldGroup,true);
        if (oldTarget == null || !oldTarget.SameInstance(SelectedApp)) consented=false;
        if (rows.Length == 0) Notify("未找到可以收听的应用。打开会议后，点击刷新。");
        else if (oldGroup != null && AppPicker.Selected == null) Notify("原应用已关闭或重启，请重新选择收听应用。");
    }

    private void DeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        DevicePicker.ToolTip = DevicePicker.SelectedItem + "\n请与腾讯会议等软件的扬声器保持一致。切换设备后需重新开始收听。";
        SelectionUpdated();
    }

    private void SelectionUpdated()
    {
        if (loadingSources || session != null || closing) return;
        automaticSource=false;
        consented = false;
        if (appMode) Notify();
        AudioControls();
    }
    private async void RefreshDevices(object sender, RoutedEventArgs e) { Notify(); await LoadDevices(); }

    private async void StartClick(object sender, RoutedEventArgs e)
    {
        if (session != null)
        {
            stopping = true;
            CancelLive();
            InvalidateLookup();
            session.Stop();
            AudioControls();
            return;
        }
        if (!Start.IsEnabled || !SourceReady || closing || protectionLost || confirmation!=null || chatBusy) return;
        // Load weights while selecting the meeting source and confirming
        // consent. This performs no recording and submits no user content.
        if(Policy!=AutoMode.Manual && !options.UsesApi && options.Project?.Strict!=true && LocalBrain.Installed)
            _=WarmAsync(AnswerOptions(false));
        var startChat=currentChat;
        int startScope=options.Scope;
        bool privateStart=stealth;
        bool matchedNow=!appMode && await TryActiveMeeting();
        if (closing || session!=null || !SourceReady || startChat!=currentChat || options.Scope!=startScope || protectionLost) return;
        PlaybackApp? target = null;
        if (appMode)
        {
            Notify();
            // Audio often moves from the meeting window to a newly started
            // worker. Recheck the chosen app, never a different app or device.
            if (!matchedNow) await LoadDevices();
            if (closing || session != null || !appMode || AppPicker.Selected==null || startChat!=currentChat || options.Scope!=startScope || protectionLost) return;
            target = SelectedApp;
            if (target == null)
            {
                Notify("还未找到音源，请在会议播放声音后刷新。");
                return;
            }
        }
        RecheckPrivacy();
        if(protectionLost || privateStart!=stealth || chatBusy || ChatOverlay.Visibility==Visibility.Visible) return;
        if (!consented)
        {
            var detail = (appMode ? $"将自动匹配「{SourceLabel}」的音频，只收听匹配到的进程和它的子进程。" +
                    (AppPicker.Selected!.Group.Browser ? "同一浏览器的其他标签页也可能被收听。" : "") :
                "将收听所选播放设备的全部声音，包括其他应用。") + "不会打开麦克风，也不会保存录音。\n\n" +
                (options.UsesApi ? "已开启外部接口，问题、相关转写、资料和本聊天的相关问答节选和要点会发送给所选服务。临时转写留在本机。定稿后才发送，合并补充会重新请求，可能产生费用。\n\n" : "") +
                (options.SmartTerms?"智能提词已开启。模型可从定稿中选择新技术词，检索网站可见术语和 IP，可能误传内部名称。"+
                    (options.UsesApi?"提词每题最多额外请求一次 API，可能计费。":"")+"\n\n":
                    options.QuestionWeb?"问答联网已开启。提问定稿后可能查询公开技术术语，网站会看到术语或页面和 IP。\n\n":"")+
                "请确认参与者知情同意，且活动规则允许使用辅助工具。";
            if (!await ConfirmListening(detail) || closing || protectionLost || privateStart!=stealth || startChat!=currentChat || startScope!=options.Scope) return;
            consented = true;
        }
        RecheckPrivacy();
        if(protectionLost || closing) return;
        automaticSource=false;
        await Listen(false,target:target);
    }
    private async void DemoClick(object sender, RoutedEventArgs e) => await Listen(true);
}
