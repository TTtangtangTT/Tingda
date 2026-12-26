using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EchoDesk;

internal static class Program
{
    private const int Layered = 0x80000;

    [STAThread]
    public static void Main()
    {
        // Only our two invisible WPF windows are used. No call to Show, ShowWindow or application.Run.
        var window = NewWindow();
        var other = NewWindow();
        window.Topmost = true;
        try
        {
            Assert(!WindowEffects.ApplyOpacity(window, 75), "must not create a missing HWND");
            var handle = new WindowInteropHelper(window).EnsureHandle();
            var untouched = new WindowInteropHelper(other).EnsureHandle();
            CheckHidden(handle);
            CheckHidden(untouched);
            nint initial = Style(handle);
            nint basic = GetWindowLongPtrW(handle, -16);
            nint untouchedStyle = Style(untouched);
            Console.WriteLine($"OS={Environment.OSVersion.Version}, initial ex=0x{initial:X}, style=0x{basic:X}, contrast={SystemParameters.HighContrast}.");
            Assert((initial & Layered) == 0, "expected a standard WPF HWND");
            Assert((initial & 8) == 8, "expected topmost HWND");
            Assert((basic & 0x00CF0000) == 0x00CF0000, "OS caption, menu, resize, minimize, maximize styles missing");
            Assert(!WindowEffects.ApplyOpacity(window, 0) && !WindowEffects.ApplyOpacity(window, 34) &&
                   !WindowEffects.ApplyOpacity(window, 101), "out-of-range opacity accepted");
            Assert(Style(handle) == initial, "invalid input changed extended style");
            Assert(WindowEffects.ApplyOpacity(window, 100), "initial opaque failed");
            CheckCaption(window, handle, true);
            foreach (int percent in new[] { 35, 36, 50, 61, 85, 99, 100, 100, 80 })
            {
                Assert(WindowEffects.ApplyOpacity(window, percent), $"setting {percent}% failed, style=0x{Style(handle):X}");
                CheckAlpha(handle, percent, initial);
                Assert(GetWindowLongPtrW(handle, -16) == basic, "unexpected change to frame styles");
                Assert(Style(untouched) == untouchedStyle, "other window affected");
                Assert(window.Opacity == 1 && !window.AllowsTransparency, "WPF transparency settings changed");
            }
            // Keep the HWND hidden while resizing it and changing its other extended styles.
            Assert(SetWindowPos(handle, 0, 0, 0, 646, 380, 0x0002 | 0x0004 | 0x0010 | 0x0020), "hidden resize");
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            CheckAlpha(handle, 80, initial);
            CheckCaption(window, handle, false);
            CheckAlpha(handle, 80, initial);
            const int AcceptFiles = 0x10;
            SetWindowLongPtrW(handle, -20, initial | AcceptFiles); // exercise WPF attempts to strip layered bit
            CheckAlpha(handle, 80, initial | AcceptFiles);
            Assert(WindowEffects.ApplyOpacity(window, 100), "failed to restore display");
            CheckAlpha(handle, 100, initial | AcceptFiles);
            SetWindowLongPtrW(handle, -20, initial);
            Assert(Style(handle) == initial, "stale window hook");
            CheckHidden(handle);
            CheckHidden(untouched);
            CheckPreexistingLayer(other, untouched, untouchedStyle);
            Assert(Style(handle) == initial, "independent layer altered first window");
            Assert(!Task.Run(() => WindowEffects.ApplyOpacity(window, 45)).GetAwaiter().GetResult(), "allowed wrong thread");
            Console.WriteLine("PASS: opacity range, HWND alpha, style preservation, hidden resize, caption, isolation and cleanup.");
        }
        finally { window.Close(); other.Close(); }
    }

    // Simulate another component that uses a uniformly layered window with its own color key.
    private static void CheckPreexistingLayer(Window window, nint hwnd, nint style)
    {
        static nint ExistingHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
        {
            if (msg == 0x007c && (int)wParam == -20) handled = true;
            return 0;
        }
        var source = HwndSource.FromHwnd(hwnd)!;
        source.AddHook(ExistingHook);
        try
        {
            SetWindowLongPtrW(hwnd, -20, style | Layered);
            Assert(SetLayeredWindowAttributes(hwnd, 0x123456, 255, 3), "failed to simulate existing layer");
            foreach (int percent in new[] { 65, 100 })
            {
                Assert(WindowEffects.ApplyOpacity(window, percent), $"preexisting layer {percent}%");
                Assert(GetLayeredWindowAttributes(hwnd, out uint key, out byte alpha, out uint flags) &&
                    key == 0x123456 && flags == 3 && alpha == (percent == 100 ? 255 : 166),
                    "preexisting layer or color key lost");
                Assert(Style(hwnd) == (style | Layered), "preexisting layer flag removed");
                CheckHidden(hwnd);
            }
            Console.WriteLine("Preexisting WS_EX_LAYERED and color key preserved.");
        }
        finally
        {
            source.RemoveHook(ExistingHook);
            SetWindowLongPtrW(hwnd, -20, style);
        }
    }

    private static Window NewWindow() => new()
    {
        Width = 515, Height = 350, ShowActivated = false, ShowInTaskbar = false,
        WindowStyle = WindowStyle.SingleBorderWindow, ResizeMode = ResizeMode.CanResize,
        Visibility = Visibility.Hidden
    };

    private static void CheckCaption(Window window, nint hwnd, bool dark)
    {
        var bg = dark ? Color.FromRgb(0x13, 0x26, 0x38) : Color.FromRgb(0xEE, 0xF1, 0xE8);
        var fg = dark ? Color.FromRgb(0xDE, 0xF6, 0xFE) : Color.FromRgb(0x0A, 0x24, 0x3E);
        WindowEffects.ApplyCaption(window, dark, bg, fg);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || SystemParameters.HighContrast) return;
        foreach ((int attr, uint expected) in new (int, uint)[] { (20, dark ? 1u : 0u), (33, 2),
                 (35, dark ? 0x382613u : 0xE8F1EEu), (36, dark ? 0xFEF6DEu : 0x3E240Au) })
        {
            int hr = DwmGetWindowAttribute(hwnd, attr, out uint value, 4);
            Console.WriteLine($"DWM attr={attr} HRESULT=0x{hr:X8} read=0x{value:X8} expected=0x{expected:X8}");
            if (hr == 0) Assert(value == expected, "DWM mismatch");
            else
            {
                // Windows documents some caption attributes as write-only.
                Assert(attr is 35 or 36, "Failed to read dark/corner policy");
                uint requested = expected;
                int applied = DwmSetWindowAttribute(hwnd, attr, ref requested, 4);
                Console.WriteLine($"DWM attr={attr} explicit write-only check HRESULT=0x{applied:X8}");
                Assert(applied == 0, "DWM rejected the caption color");
            }
        }
    }

    private static void CheckAlpha(nint hwnd, int percent, nint original)
    {
        CheckHidden(hwnd);
        nint expected = percent == 100 ? original : original | Layered;
        bool readable = GetLayeredWindowAttributes(hwnd, out _, out byte alpha, out uint flags);
        Console.WriteLine($"Opacity={percent}% ex=0x{Style(hwnd):X} alpha={alpha} flags={flags}.");
        Assert(Style(hwnd) == expected, $"style 0x{expected:X} expected, got 0x{Style(hwnd):X}");
        if (percent == 100) Assert(!readable, "still layered");
        else Assert(readable && flags == 2 && alpha == Math.Round(percent * 2.55m, 0, MidpointRounding.AwayFromZero),
            $"alpha mismatch: {alpha}");
    }

    private static nint Style(nint hwnd) => GetWindowLongPtrW(hwnd, -20);
    private static void CheckHidden(nint hwnd) => Assert(!IsWindowVisible(hwnd), "window became visible");
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out uint value, int size);
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref uint value, int size);
}
