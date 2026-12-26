using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace EchoDesk;

public partial class MainWindow
{
    private void EditNotes(object sender, RoutedEventArgs e) => Configure(true);
    private void EditSettings(object sender, RoutedEventArgs e) => Configure(false);
    private void Configure(bool editNotes)
    {
        Options cfg;
        if(editNotes)
        {
            var dialog = new ProjectWindow(options,brain,()=> session==null && active==null && !closing) { Owner=this };
            if(dialog.ShowDialog()!=true) return;
            cfg = options with { Project=dialog.Result };
        }
        else
        {
            var dialog = new Preferences(options) { Owner = this };
            bool apply = dialog.ShowDialog() == true;
            RefreshLocalEntry();
            if (!apply) return;
            cfg = dialog.Result;
        }
        bool restoringRemote=options.Remote && options.Project?.Strict==true && cfg.Remote && cfg.Project?.Strict!=true;
        if(restoringRemote)
        {
            var host=new Uri(cfg.Endpoint).Host;
            var prompt="已退出「仅依据资料回答」。是否恢复使用外部接口 "+host+"？\n\n"+
                (session!=null?"收听正在进行，后续自动回答也会生效。":"")+
                "问题和相关文字会发送至此服务。选择「否」将使用本地模型并清除密钥。";
            if(MessageBox.Show(this,prompt,"选择回答模型",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                cfg=cfg with {Remote=false,Key=""};
        }
        bool providerChanged=options.Remote != cfg.Remote || (options.Remote && (options.Endpoint != cfg.Endpoint || options.Key != cfg.Key || options.Model != cfg.Model));
        bool outboundChanged=(options.Remote && options.Project?.Strict!=true)!=(cfg.Remote && cfg.Project?.Strict!=true);
        if (providerChanged || !ReferenceEquals(options.Project,cfg.Project))
        {
            DropPending();
            generation?.Cancel();
            if(providerChanged || outboundChanged) consented = false;
            cfg = cfg with { Scope = options.Scope+1 };
        }
        if (cfg!=options) lastSpoken=null;
        options = cfg;
        UpdateOptions();
        if (current != null) UpdateAnswer();
    }
    private void PinClick(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        PinText.Text = Topmost ? "已置顶" : "置顶";
        PinIcon.Text = Topmost ? "\uE77A" : "\uE718";
        SetBack(Pin, Topmost ? "Wash" : "TransparentBrush");
        SetInk(Pin, Topmost ? "Sea" : "ButtonInk");
    }
    private void CompactClick(object sender, RoutedEventArgs e) => SetCompact(!compact);
    internal void SetCompact(bool enabled)
    {
        if (enabled == compact) return;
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
        ReferenceLabel.Visibility = ShowWhen(!enabled && AnswerHeader.ActualWidth>=488);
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
        ContentGrid.Margin = enabled ? new(8) : new(20, 18, 20, 0);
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
    }
    private void WindowKeys(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.OemComma: OpenLook(sender, e); break;
            case Key.B: EditNotes(sender,e); break;
            case Key.NumPad0:
            case Key.D0: CommitLook(look with { Opacity = 100 }); break;
            case Key.Add:
            case Key.OemPlus: ChangeSize(1); break;
            case Key.Subtract:
            case Key.OemMinus: ChangeSize(-1); break;
            case Key.R: if (Start.IsEnabled) StartClick(sender, e); break;
            case Key.J: if (!stopping && running && session?.Demo == false) session.FlushPhrase(); break;
            case Key.M: SetCompact(!compact); break;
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
        audioVersion++;
        session?.Stop(true);
        lifetime.Cancel();
        brain.Dispose();
        lifetime.Dispose();
        options = new Options();
    }
}
