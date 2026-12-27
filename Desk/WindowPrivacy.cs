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
    private bool stealth, wasCompact, wasPinned, protectionLost;
    private Rect priorCompactBounds;
    private WindowState priorCompactState;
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

    private void RestoreLayout()
    {
        if(wasCompact)
        {
            // The ordinary compact window remembers the full-size bounds
            // separately. Do not overwrite that second level of history.
            WindowState=WindowState.Normal;
            Width=priorCompactBounds.Width;
            Height=priorCompactBounds.Height;
            Left=priorCompactBounds.X;
            Top=priorCompactBounds.Y;
            WindowState=priorCompactState;
        }
        else SetCompact(false);
        SetPin(wasPinned);
    }
    private void StealthClick(object sender,RoutedEventArgs e) => SetPrivacy(!stealth);
    private void SetPrivacy(bool enable)
    {
        if(closing || enable==stealth) return;
        if(enable)
        {
            CloseFloatingMenus();
            HideChats();
            wasCompact=compact;
            wasPinned=Topmost;
            if(wasCompact)
            {
                priorCompactState=WindowState;
                priorCompactBounds=WindowState==WindowState.Normal || RestoreBounds.IsEmpty ?
                    new Rect(double.IsFinite(Left)?Left:50,double.IsFinite(Top)?Top:50,Width,Height):RestoreBounds;
                WindowState=WindowState.Normal;
            }
            else SetCompact(true);
            SetPin(true);
            if(!CapturePrivacy.TrySet(OwnHandle,true,out string problem))
            {
                StealthToggle.IsChecked=false;
                RestoreLayout();
                Notify("隐身模式未开启。"+problem+" 请勿依赖屏幕排除。");
                return;
            }
            stealth=true;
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
            RestoreLayout();
        }
        StealthToggle.IsChecked=enable;
        QuestionText.ToolTip=enable || current==null?null:Questions.Limit(current.Question,160);
        MiniLive.ToolTip=enable?null:MiniLive.Text;
        MiniStart.ToolTip=enable?null:"Ctrl+R  ·  "+SourceLabel;
        ToolTipService.SetIsEnabled(QuestionText,!enable);
        ToolTipService.SetIsEnabled(MiniLive,!enable);
        ToolTipService.SetIsEnabled(Input,!enable);
        HeaderFrame.Visibility=ShowWhen(!enable);
        ChatActions.Visibility=ShowWhen(!compact);
        ChatCaption.Visibility=ShowWhen(!enable);
        PrivateStart.Visibility=PrivacyState.Visibility=ShowWhen(enable);
        ChatBar.Margin=enable?new(12,9,12,1):compact?new(14,5,10,0):new(20,10,20,0);
        UpdateChatBar();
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
        PrivacyState.Text="已启用捕获保护\n请核对共享预览";
        PrivateStart.Visibility=Visibility.Visible;
    }
    private void RecheckPrivacy()
    {
        if(!stealth || closing || protectionLost) return;
        if(!CapturePrivacy.Check(OwnHandle,out var error)) ShieldContent(error);
    }
    private void ShieldContent(string error)
    {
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
