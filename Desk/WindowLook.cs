using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace EchoDesk;

public partial class MainWindow
{
    private Appearance look = Palette.Current;
    private HwndSource? handle;
    private bool editingLook;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        handle = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        handle?.AddHook(FollowWindows);
        Palette.SetCaption(this);
        if (!PreviewLook(look)) Notify("当前窗口不支持透明效果，仍可使用主题和字体设置。");
    }

    private nint FollowWindows(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message is 0x001A or 0x031A && Palette.Current.Mode == "System")
            Post(() => Palette.Apply(Palette.Current));
        if(stealth && message is 0x031E or 0x007E or 0x02E0) Post(RecheckPrivacy);
        return 0;
    }

    private bool PreviewLook(Appearance value)
    {
        bool changeAlpha = value.Opacity != Palette.Current.Opacity || value == look;
        Palette.Apply(value);
        FitReadingSpace();
        Larger.IsEnabled = value.Size < 34;
        Smaller.IsEnabled = value.Size > 14;
        LookButton.ToolTip = $"外观与字体   Ctrl+,\n窗口透明度 {100-value.Opacity}%   ·   Ctrl+0 恢复不透明";
        if (!changeAlpha || handle == null || handle.IsDisposed) return true;
        return WindowEffects.ApplyOpacity(this, value.Opacity);
    }

    private void CommitLook(Appearance value)
    {
        var next = AppearanceData.Normalize(value);
        if (!PreviewLook(next))
        {
            next = next with { Opacity = 100 };
            PreviewLook(next);
            Notify("此环境不支持窗口透明，已恢复不透明。");
        }
        look = next;
        if (!AppearanceData.Save(next))
            Notify("外观已应用，本次无法保存到电脑。请检查本地用户目录的写入权限。");
    }

    private void OpenLook(object sender, RoutedEventArgs e)
    {
        if (editingLook || stealth) return;
        editingLook = true;
        try
        {
            var dialog = new LookWindow(look, PreviewLook) { Owner = this };
            if (dialog.ShowDialog() == true) CommitLook(dialog.Value);
            else PreviewLook(look);
        }
        finally { editingLook = false; }
    }

    private void ResizeFont(object sender, RoutedEventArgs e) => ChangeSize(sender == Larger ? 1 : -1);
    private void ChangeSize(int delta)
    {
        int desired = Math.Clamp(look.Size + delta,14,34);
        if (look.Size != desired) CommitLook(look with { Size = desired });
    }
    private void ScaleByWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.Delta == 0) return;
        ChangeSize(Math.Sign(e.Delta));
        e.Handled = true;
    }

    private static void SetInk(Control target, string key) => target.SetResourceReference(Control.ForegroundProperty, key);
    private static void SetBack(Control target, string key) => target.SetResourceReference(Control.BackgroundProperty, key);
    private static void LabelInk(TextBlock target, string key) => target.SetResourceReference(TextBlock.ForegroundProperty, key);
}
