using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EchoDesk;

public partial class MainWindow
{
    // Never persist this request or infer success from the position of the switch.
    private bool stealth, wasPinned, protectionLost;
    private readonly DispatcherTimer checkPrivacy = new() { Interval = TimeSpan.FromSeconds(2) };
    private TaskCompletionSource<bool>? confirmation;
    private nint OwnHandle => new WindowInteropHelper(this).Handle;
    private WeakReference<ToolTip>? shownTip;
    static MainWindow()
    {
        // ToolTipOpening is a direct event on the target, not a bubbled event
        // on the host. A handler on the window alone misses child controls.
        EventManager.RegisterClassHandler(typeof(FrameworkElement),ToolTipService.ToolTipOpeningEvent,
            new ToolTipEventHandler((sender,e)=>
            {
                if(sender is DependencyObject node && Window.GetWindow(node) is MainWindow {stealth:true})
                    e.Handled=true;
            }),true);
        EventManager.RegisterClassHandler(typeof(ToolTip),System.Windows.Controls.ToolTip.OpenedEvent,
            new RoutedEventHandler((sender,_)=>
            {
                if(sender is ToolTip { PlacementTarget:{} target } tip && Window.GetWindow(target) is MainWindow window)
                {
                    if(window.stealth) tip.IsOpen=false;
                    else window.shownTip=new(tip);
                }
            }),true);
    }

    private void CloseFloatingMenus()
    {
        CloseAnswerModelMenu();
        if(shownTip?.TryGetTarget(out var tip)==true) tip.IsOpen=false;
        shownTip=null;
        ScenePicker.IsDropDownOpen=AutoPicker.IsDropDownOpen=DevicePicker.IsDropDownOpen=false;
        AppPicker.Opener.IsChecked=false;
        if(History.ContextMenu is {} menu) menu.IsOpen=false;
        History.ContextMenu=null;
        foreach(Button line in Feed.Children.OfType<Button>())
            if(line.ContextMenu is {IsOpen:true} popup) popup.IsOpen=false;
    }
    private void InitPrivacy()
    {
        checkPrivacy.Tick+=(_,_)=>RecheckPrivacy();
        Activated+=(_,_)=>RecheckPrivacy();
        // Menus, text selection popups and tooltips create separate HWNDs.
        // Use panels inside the one protected HWND for questions and references.
        AddHandler(ContextMenuService.ContextMenuOpeningEvent,new ContextMenuEventHandler((_,e)=>{ if(stealth) e.Handled=true; }),true);
    }

    // Only the Windows-protected window uses this layout. Keep the full
    // window geometry intact even when the floating window is moved/resized.
    private void ApplyPrivateLayout(bool enabled)
    {
        var area=SystemParameters.WorkArea;
        if(enabled)
        {
            previousState=WindowState;
            previousBounds=WindowState!=WindowState.Normal && !RestoreBounds.IsEmpty ? RestoreBounds :
                new Rect(double.IsFinite(Left)?Left:area.Left,double.IsFinite(Top)?Top:area.Top,Width,Height);
            WindowState=WindowState.Normal;
        }
        HeaderFrame.Visibility=LeftPanel.Visibility=Footer.Visibility=AnswerTag.Visibility=AnswerSymbol.Visibility=ShowWhen(!enabled);
        MiniBar.Visibility=ShowWhen(enabled && session!=null);
        PrivateStart.Visibility=PrivacyState.Visibility=ShowWhen(enabled);
        ChatBar.Margin=enabled?new(12,8,10,8):new(20,12,17,12);
        AnswerHeader.Margin=enabled?new(14,4,5,3):new(20,11,14,10);
        QuestionFrame.Margin=enabled?new(10,1,10,1):new(18,3,18,2);
        QuestionFrame.Padding=enabled?new(8,4,3,4):new(14,11,7,12);
        QuestionText.MaxHeight=enabled?56:84;
        Output.Margin=enabled?new(12,5,6,2):new(21,12,12,4);
        Composer.Margin=enabled?new(10,0,10,10):new(17,0,17,17);
        Composer.Padding=enabled?new(8,4,5,4):new(11,9,10,9);
        AnswerTools.Margin=enabled?new(5,0,4,3):new(13,4,15,9);
        Input.MaxLines=enabled?2:4;
        ContentGrid.Margin=enabled?new(8):new(18,16,18,0);
        Starter.Margin=enabled?new(16,4,13,4):new(31,6,28,8);
        StarterHeading.FontSize=enabled?17:19;
        LeftColumn.MinWidth=enabled?0:292;
        LeftColumn.Width=enabled?new GridLength(0):new GridLength(34,GridUnitType.Star);
        MinWidth=enabled?395:Math.Min(780,area.Width);
        MinHeight=enabled?480:Math.Min(520,area.Height);
        if(enabled)
        {
            Width=466;
            Height=Math.Min(584,area.Height);
            Left=previousBounds.Left+Math.Max(0,previousBounds.Width-Width);
            Top=previousBounds.Top;
        }
        else
        {
            WindowState=WindowState.Normal;
            Width=previousBounds.Width;
            Height=previousBounds.Height;
            Left=previousBounds.Left;
            Top=previousBounds.Top;
            WindowState=previousState;
        }
        FitAnswerHeader();
        UpdateChatBar();
    }
    private void StealthClick(object sender,RoutedEventArgs e) => SetPrivacy(!stealth);
    private void SetPrivacy(bool enable)
    {
        if(closing || enable==stealth) return;
        CancelLive();
        if(enable)
        {
            CloseFloatingMenus();
            HideChats();
            wasPinned=Topmost;
            if(!CapturePrivacy.TrySet(OwnHandle,true,out string problem))
            {
                StealthToggle.IsChecked=false;
                Notify("隐身模式未开启。"+problem+" 请勿依赖屏幕排除。");
                return;
            }
            stealth=true;
            ApplyPrivateLayout(true);
            SetPin(true);
            checkPrivacy.Start();
        }
        else
        {
            if(!CapturePrivacy.TrySet(OwnHandle,false,out string problem))
            {
                StealthToggle.IsChecked=true;
                ShieldContent("未能确认已关闭。"+problem+" 可重试或关闭窗口。");
                return;
            }
            stealth=false;
            protectionLost=false;
            checkPrivacy.Stop();
            HidePrivateSheet();
            ApplyPrivateLayout(false);
            SetPin(wasPinned);
        }
        StealthToggle.IsChecked=enable;
        QuestionText.ToolTip=enable || current==null?null:Questions.Limit(current.Question,160);
        MiniLive.ToolTip=enable?null:MiniLive.Text;
        ToolTipService.SetIsEnabled(QuestionText,!enable);
        ToolTipService.SetIsEnabled(MiniLive,!enable);
        ToolTipService.SetIsEnabled(Input,!enable);
        RefreshStarterCaption();
        WarmWebIfIdle();
        if(current!=null) UpdateAnswer();
        if(enable)
        {
            PrivacyOK();
            RecheckPrivacy();
        }
    }

    private void PrivacyOK()
    {
        protectionLost=false;
        LabelInk(PrivacyState,"Sea");
        PrivacyState.Text="捕获保护已开 · 请核对预览";
        PrivateStart.Visibility=Visibility.Visible;
    }
    private void RecheckPrivacy()
    {
        if(!stealth || closing || protectionLost) return;
        if(!CapturePrivacy.Check(OwnHandle,out var error)) ShieldContent(error);
    }
    private void ShieldContent(string error)
    {
        CancelLive();
        protectionLost=true;
        StopWebWarmup();
        // Once exclusion is lost, ignore already-posted speech as well as
        // buffered audio. Normal Stop keeps its usual finalization behavior.
        audioVersion++;
        DropPending();
        generation?.Cancel();
        PrivacyState.Text="保护未确认\n已遮住问答";
        LabelInk(PrivacyState,"Danger");
        PrivateStart.Visibility=ShowWhen(session!=null);
        if(session!=null) { stopping=true; session.Stop(discard:true); AudioControls(); }
        ShowPrivateSheet("请先暂停屏幕共享",error+"\n\n已遮住问答并停止收听。重试成功后，请重新开始收听。关闭隐身模式会恢复普通显示。","重新开启保护");
        Notice.Visibility=Visibility.Collapsed;
        SheetClose.Visibility=Visibility.Collapsed;
    }

    private void ShowPrivateSheet(string title,string text,string action="")
    {
        HidePrivateSheet();
        ContentGrid.Visibility=Visibility.Hidden;
        SheetTitle.Text=title;
        SheetText.Text=text;
        SheetAction.Content=action;
        SheetAction.Visibility=ShowWhen(action.Length>0);
        SheetClose.Visibility=Visibility.Visible;
        PrivateSheet.Visibility=Visibility.Visible;
        if(!protectionLost) SheetClose.Focus(); else SheetAction.Focus();
    }
    private void HidePrivateSheet(bool accepted=false)
    {
        var pendingConfirmation=confirmation;
        confirmation=null;
        PrivateSheet.Visibility=Visibility.Collapsed;
        SheetRows.Children.Clear();
        SheetText.Text="";
        ContentGrid.Visibility=Visibility.Visible;
        pendingConfirmation?.TrySetResult(accepted);
    }
    private void CloseSheetClick(object sender,RoutedEventArgs e)
    {
        if(!protectionLost) HidePrivateSheet();
    }
    private void SheetActionClick(object sender,RoutedEventArgs e)
    {
        if(protectionLost)
        {
            if(CapturePrivacy.TrySet(OwnHandle,true,out string problem)) { PrivacyOK(); HidePrivateSheet(); }
            else ShieldContent(problem);
        }
        else HidePrivateSheet(true);
    }
    private Task<bool> ConfirmListening(string description)
    {
        if(!stealth) return Task.FromResult(MessageBox.Show(this,description,"开始收听前请确认",
            MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.Cancel)==MessageBoxResult.OK);
        if(protectionLost || confirmation!=null) return Task.FromResult(false);
        ShowPrivateSheet("开始收听前请确认",description+"\n\n不同软件的共享效果可能不同，请先核对共享预览。","已获同意，开始收听");
        confirmation=new(TaskCreationOptions.RunContinuationsAsynchronously);
        return confirmation.Task;
    }
    private static readonly Regex ReadingBreak = new(@"(?<=[。！？!?])(?=[^\s。！？!?」”’）])|(?<=[a-zA-Z]\.) +(?=[A-Z])",RegexOptions.CultureInvariant);
    private static string ReadingLines(string answer)
    {
        if(answer.Contains('\n') || answer.Contains('\r') || answer.Contains("`")) return answer;
        return ReadingBreak.Replace(answer,"\n",2);
    }
    private void PrivateReference(Turn turn) =>
        ShowPrivateSheet("核对资料",turn.Reference);
    private void PrivateHistory()
    {
        ShowPrivateSheet("历史问题","");
        foreach(var t in history.AsEnumerable().Reverse())
        {
            Button b=new(){Style=(Style)FindResource("Example"),Content=new TextBlock{
                Text=t.Time.ToString("HH:mm")+"    "+Questions.Limit(t.Question.ReplaceLineEndings(" "),72),TextWrapping=TextWrapping.Wrap}};
            if(t==current)SetBack(b,"Wash");
            b.Click+=(_,_)=>{ HidePrivateSheet(); ShowTurn(t); };
            SheetRows.Children.Add(b);
        }
    }
}
