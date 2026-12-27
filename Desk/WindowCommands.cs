using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace EchoDesk;

public partial class MainWindow
{
    private void EditNotes(object sender, RoutedEventArgs e) => Configure(true);
    private void EditSettings(object sender, RoutedEventArgs e) => Configure(false);
    private void Configure(bool editNotes,string[]? paths=null,bool preferApi=false)
    {
        if(stealth || chatBusy || closing) return;
        var before=options;
        Options cfg;
        ChatResearch? analysis=null;
        bool skip=false;
        if(editNotes)
        {
            var dialog=ProjectEditor();
            dialog.Owner=this;
            if(paths!=null) dialog.Loaded+=async (_,_)=>await dialog.AddAsync(paths);
            if(dialog.ShowDialog()!=true) return;
            cfg=options with { Project=dialog.Result, AllowProjectApi=dialog.AllowApi };
            skip=dialog.SkipAutomaticAnalysis;
            analysis=dialog.TakeResearch(cfg);
        }
        else
        {
            var dialog=ModelSettings(preferApi);
            dialog.Owner=this;
            bool apply=dialog.ShowDialog()==true;
            RefreshLocalEntry();
            if(!apply) return;
            if(dialog.Forget){ForgetAnswerService();return;}
            RememberConfiguredService(dialog);
            cfg=dialog.Result;
            skip=cfg.Remote!=options.Remote || cfg.UsesApi!=options.UsesApi ||
                cfg.Endpoint!=options.Endpoint || cfg.Model!=options.Model || cfg.Key!=options.Key;
        }
        // A background summary can finish while this dialog is open. Preserve
        // it if the user hasn't changed the underlying files and notes.
        if(ReferenceEquals(before.Project?.Topics,cfg.Project?.Topics) && cfg.Project is {} same)
        {
            if(ReferenceEquals(before.Project,cfg.Project) || before.Project==cfg.Project) cfg=cfg with {Project=options.Project};
            else if(same.Summary.Length==0 && options.Project?.Summary is {Length:>0} digest)
                cfg=cfg with {Project=same with {Summary=digest}};
        }
        if(editNotes && !before.UsesApi && cfg.UsesApi && cfg.Project==null)
        {
            var prompt="移除资料后，是否将后续问题发至 "+new Uri(cfg.Endpoint).Host+"？选择「否」将使用本机回答。";
            if(MessageBox.Show(this,prompt,"选择回答模型",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                cfg=cfg with {Remote=false,Key=""};
        }
        ApplySettings(cfg,skip,analysis);
    }
    private void PinClick(object sender, RoutedEventArgs e)
    {
        if(!stealth) SetPin(!Topmost);
    }
    private void SetPin(bool value)
    {
        Topmost = value;
        PinText.Text = Topmost ? "已置顶" : "置顶";
        PinIcon.Text = Topmost ? "\uE77A" : "\uE718";
        SetBack(Pin, Topmost ? "Wash" : "TransparentBrush");
        SetInk(Pin, Topmost ? "Sea" : "ButtonInk");
    }
    private void CompactClick(object sender, RoutedEventArgs e) => SetCompact(!compact);
    internal void SetCompact(bool enabled)
    {
        if (enabled == compact || stealth) return;
        if(enabled) HideChats();
        ChatActions.Visibility=ShowWhen(!enabled);
        ChatBar.Margin=enabled ? new(14,5,10,0) : new(20,10,20,0);
        compact = enabled;
        if (enabled)
        {
            previousState = WindowState;
            previousBounds = WindowState == WindowState.Normal ? new Rect(double.IsNaN(Left) ? 50 : Left, double.IsNaN(Top) ? 50 : Top, Width, Height) : RestoreBounds;
            WindowState = WindowState.Normal;
        }
        foreach (UIElement elem in new UIElement[] { LeftPanel, AppName, HeaderDivider, ScenePicker, NotesButton, SettingsButton, ToolDivider, Footer, AnswerTag, Origin, LookLabel, AnswerSymbol })
            elem.Visibility = ShowWhen(!enabled);
        MiniBar.Visibility = ShowWhen(enabled && session != null);
        LookButton.Width=enabled?38:74;
        LookButton.InvalidateMeasure();
        LookLabel.InvalidateMeasure();
        MiniStart.Visibility = ShowWhen(enabled);
        FitAnswerHeader();
        AnswerHeader.Margin = enabled ? new(14, 4, 5, 3) : new(20, 11, 14, 10);
        QuestionFrame.Margin = enabled ? new(10, 1, 10, 1) : new(18, 3, 18, 2);
        QuestionFrame.Padding = enabled ? new(8, 4, 3, 4) : new(14, 11, 7, 12);
        QuestionText.MaxHeight = enabled ? 56 : 84;
        Output.Margin = enabled ? new(12, 5, 6, 2) : new(21, 12, 12, 4);
        Composer.Margin = enabled ? new(10, 0, 10, 10) : new(17, 0, 17, 17);
        Composer.Padding = enabled ? new(8, 4, 5, 4) : new(11, 9, 10, 9);
        AnswerTools.Margin = enabled ? new(5, 0, 4, 3) : new(13, 4, 15, 9);
        Input.MaxLines = enabled ? 2 : 4;
        TopBar.Margin = enabled ? new(13, 7, 10, 7) : new(23, 14, 23, 14);
        ContentGrid.Margin = enabled ? new(8) : new(20, 10, 20, 0);
        Starter.Margin = enabled ? new(16, 4, 13, 4) : new(31, 12, 28, 16);
        StarterHeading.FontSize = enabled ? 18 : 25;
        PromptNotes.Visibility = ShowWhen(!enabled);
        InputHint.Text = enabled ? "输入问题" : "输入或修改问题，按 Enter 发送";
        LeftColumn.MinWidth = enabled ? 0 : 325;
        LeftColumn.Width = enabled ? new GridLength(0) : new GridLength(36, GridUnitType.Star);
        CompactText.Text = enabled ? "完整窗口" : "精简窗口";
        CompactIcon.Text = enabled ? "\uE740" : "\uE73F";
        MinWidth = enabled ? 395 : 858;
        MinHeight = enabled ? 480 : 560;
        if (enabled)
        {
            double oldWidth = ActualWidth;
            Width = 466;
            Height = Math.Min(584, SystemParameters.WorkArea.Height);
            if (IsLoaded && double.IsFinite(Left)) Left += Math.Max(0, oldWidth - Width);
            MiniStart.ToolTip = "Ctrl+R  ·  " + SourceLabel;
        }
        else
        {
            Width = previousBounds.Width; Height = previousBounds.Height;
            Left = previousBounds.X; Top = previousBounds.Y;
            WindowState = previousState;
        }
        UpdateChatBar();
    }
    private void WindowKeys(object sender, KeyEventArgs e)
    {
        if(e.IsRepeat && e.Key==Key.Enter && e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase)
        {
            e.Handled=true;
            return;
        }
        if(e.Key==Key.Escape && (PrivateSheet.Visibility==Visibility.Visible || ChatOverlay.Visibility==Visibility.Visible))
        {
            if(!protectionLost) { HidePrivateSheet(); HideChats(); }
            e.Handled=true;
            return;
        }
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && e.Key==Key.H)
        {
            if(!e.IsRepeat && ChatOverlay.Visibility!=Visibility.Visible) SetPrivacy(!stealth);
            e.Handled=true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (protectionLost || confirmation!=null) { e.Handled=true; return; }
        if(stealth && e.Key is Key.OemComma or Key.B or Key.NumPad0 or Key.D0 or Key.M or Key.N or Key.S)
        {
            Notify("隐身模式下已锁定窗口设置。关闭后可切换聊天、编辑资料或调整透明度。");
            e.Handled=true;
            return;
        }
        if(ChatOverlay.Visibility==Visibility.Visible && e.Key is not (Key.N or Key.S)) return;
        switch (e.Key)
        {
            case Key.N: if(!e.IsRepeat) NewChatClick(sender,e); break;
            case Key.S: if(!e.IsRepeat) SaveChatClick(sender,e); break;
            case Key.OemComma: OpenLook(sender, e); break;
            case Key.B: EditNotes(sender,e); break;
            case Key.NumPad0:
            case Key.D0: CommitLook(look with { Opacity = 100 }); break;
            case Key.Add:
            case Key.OemPlus: ChangeSize(1); break;
            case Key.Subtract:
            case Key.OemMinus: ChangeSize(-1); break;
            case Key.R: if (!e.IsRepeat && Start.IsEnabled) StartClick(sender, e); break;
            case Key.J: if (!stopping && running && session?.Demo == false) session.FlushPhrase(); break;
            case Key.M: if(!e.IsRepeat) SetCompact(!compact); break;
            case Key.L: Input.Focus(); Input.SelectAll(); break;
            default: return;
        }
        e.Handled = true;
    }
    private void CloseApp(object? sender, EventArgs e)
    {
        closing = true;
        if (handle is { IsDisposed:false }) handle.RemoveHook(FollowWindows);
        timer.Stop();
        checkPrivacy.Stop();
        PauseWeb();
        answerService=storedService=null;
        confirmation?.TrySetResult(false);
        CancelPreparation();
        audioVersion++;
        session?.Stop(true);
        lifetime.Cancel();
        brain.Dispose();
        lifetime.Dispose();
        options = new Options();
        chats.Clear();
        currentChat=new();
    }
}
