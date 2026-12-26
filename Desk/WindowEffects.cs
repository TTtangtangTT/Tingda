using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace EchoDesk;

/// <summary>Window-local effects for a standard, system-framed WPF window. Call on the window's UI thread.</summary>
internal static class WindowEffects
{
    private const int ExStyle = -20, Layered = 0x00080000, StyleChanging = 0x007C;
    private const uint Alpha = 2;
    private static readonly ConditionalWeakTable<Window, HwndSource> OwnedLayers = new();
    private static readonly HwndSourceHook LayerHook = KeepLayered;

    public static bool ApplyOpacity(Window window, int percent)
    {
        if (percent is < 35 or > 100 || !window.CheckAccess() || window.AllowsTransparency) return false;
        nint hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0 || HwndSource.FromHwnd(hwnd) is not { IsDisposed: false } source) return false;
        nint style = GetWindowLongPtrW(hwnd, ExStyle);
        if (style == 0 && Marshal.GetLastPInvokeError() != 0) return false;

        bool ours = OwnedLayers.TryGetValue(window, out var owner) && owner == source;
        bool layered = (style & Layered) != 0;
        byte opacity = (byte)((percent * 255 + 50) / 100);
        if (layered && !ours)
        {
            // Retain another owner's color key. Never interfere with a per-pixel UpdateLayeredWindow surface.
            if (!GetLayeredWindowAttributes(hwnd, out uint key, out _, out uint flags)) return false;
            return SetLayeredWindowAttributes(hwnd, key, opacity, flags | Alpha);
        }
        if (percent == 100)
        {
            if (!ours) return true;
            return Restore(window, source, hwnd);
        }
        if (!ours)
        {
            OwnedLayers.Remove(window);
            OwnedLayers.Add(window, source);
            source.AddHook(LayerHook);
        }
        if (!layered)
            SetWindowLongPtrW(hwnd, ExStyle, style | Layered);
        if ((GetWindowLongPtrW(hwnd, ExStyle) & Layered) != 0 &&
            SetLayeredWindowAttributes(hwnd, 0, opacity, Alpha))
            return true;
        Restore(window, source, hwnd);
        return false;
    }

    private static bool Restore(Window window, HwndSource source, nint hwnd)
    {
        source.RemoveHook(LayerHook);
        OwnedLayers.Remove(window);
        nint style = GetWindowLongPtrW(hwnd, ExStyle);
        if ((style & Layered) == 0) return true;
        SetLayeredWindowAttributes(hwnd, 0, 255, Alpha);
        // Re-read current styles rather than undoing unrelated changes such as a new topmost setting.
        SetWindowLongPtrW(hwnd, ExStyle, style & ~Layered);
        RedrawWindow(hwnd, 0, 0, 0x0001 | 0x0004 | 0x0080 | 0x0400); // invalidate, erase, all children, frame
        return (GetWindowLongPtrW(hwnd, ExStyle) & Layered) == 0;
    }

    // WPF's opaque HwndTarget normally removes WS_EX_LAYERED during style changes and resizes.
    // Keep just this bit in STYLESTRUCT.styleNew while our per-window alpha is active.
    private static nint KeepLayered(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == StyleChanging && unchecked((int)wParam) == ExStyle && lParam != 0)
        {
            int styleNew = Marshal.ReadInt32(lParam, sizeof(int));
            Marshal.WriteInt32(lParam, sizeof(int), styleNew | Layered);
            handled = true;
        }
        return 0;
    }

    public static void ApplyCaption(Window window, bool dark, Color background, Color foreground)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || !window.CheckAccess()) return;
        nint hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0) return;
        bool contrast = SystemParameters.HighContrast;
        // DWM controls the final appearance. Unsupported attributes leave the system default intact.
        Set(20, dark && !contrast ? 1u : 0u); // DWMWA_USE_IMMERSIVE_DARK_MODE
        Set(33, 2);                          // DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND
        Set(35, contrast ? uint.MaxValue : ColorRef(background)); // DWMWA_CAPTION_COLOR
        Set(36, contrast ? uint.MaxValue : ColorRef(foreground)); // DWMWA_TEXT_COLOR

        void Set(int attribute, uint value) => DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(uint));
        static uint ColorRef(Color c) => (uint)(c.R | c.G << 8 | c.B << 16);
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool RedrawWindow(nint hwnd, nint rect, nint region, uint flags);
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref uint value, int bytes);
}
