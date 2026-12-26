using System.Runtime.InteropServices;

namespace EchoDesk;

/// <summary>Only the calling UI thread's own top-level window. Readback verifies the Windows setting, not any particular meeting app.</summary>
internal static class CapturePrivacy
{
    private const uint None = 0, ExcludeFromCapture = 0x11;
    private static readonly IWindows Native = new Windows();

    internal static bool TrySet(nint hwnd, bool enabled, out string error) =>
        Apply(Native, hwnd, enabled ? Request.Enable : Request.Disable, out error);

    internal static bool Check(nint hwnd, out string error) =>
        Apply(Native, hwnd, Request.Check, out error);

    internal enum Request { Check, Enable, Disable }

    internal interface IWindows
    {
        bool SupportsExclusion { get; }
        bool Composing { get; }
        bool OwnsWindow(nint hwnd);
        bool Read(nint hwnd, out uint value);
        bool Write(nint hwnd, uint value);
    }

    internal static bool Apply(IWindows api, nint hwnd, Request request, out string error)
    {
        error = "";
        try
        {
            // Older builds silently interpret 0x11 as WDA_MONITOR, which may leave a black rectangle.
            if (request != Request.Disable && !api.SupportsExclusion)
                error = "隐身模式需要 Windows 10 2004 或更高版本。";
            else if (hwnd == 0 || !api.OwnsWindow(hwnd))
                error = "听答主窗口尚未就绪，请稍后重试。";
            else if (request != Request.Disable && !api.Composing)
                error = "Windows 桌面合成不可用，主窗口可能出现在共享画面中。";
            else if (!api.Read(hwnd, out uint previous))
                error = "无法读取窗口保护状态，请先暂停共享。";
            else if (request == Request.Check)
            {
                if (previous != ExcludeFromCapture)
                    error = "窗口保护已失效，请暂停共享并重新开启隐身模式。";
            }
            else
            {
                uint target = request == Request.Enable ? ExcludeFromCapture : None;
                if (previous == target) return true;
                if (!api.Write(hwnd, target))
                    error = request == Request.Enable ? "Windows 未能排除主窗口，请勿直接共享桌面。" : "Windows 未能关闭窗口保护，请重试。";
                else if (!api.Read(hwnd, out uint actual) || actual != target)
                {
                    // A successful call alone is insufficient. Restore and verify the exact prior state.
                    bool restored = api.Write(hwnd, previous) && api.Read(hwnd, out actual) && actual == previous;
                    error = restored ? "Windows 未确认更改，已恢复原设置。请先暂停共享。" : "窗口保护状态未知，请暂停共享并重启听答。";
                }
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            error = "Windows 窗口保护组件不可用，请勿直接共享桌面。";
        }
        return error.Length == 0;
    }

    private sealed class Windows : IWindows
    {
        public bool SupportsExclusion => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);
        public bool Composing => DwmIsCompositionEnabled(out bool enabled) == 0 && enabled;

        public bool OwnsWindow(nint hwnd)
        {
            const uint GA_ROOT = 2;
            return GetWindowThreadProcessId(hwnd, out uint process) == GetCurrentThreadId()
                && process == Environment.ProcessId && GetAncestor(hwnd, GA_ROOT) == hwnd;
        }

        public bool Read(nint hwnd, out uint value) => GetWindowDisplayAffinity(hwnd, out value);
        public bool Write(nint hwnd, uint value) => SetWindowDisplayAffinity(hwnd, value);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint GetAncestor(nint hwnd, uint flags);
        [DllImport("dwmapi.dll", ExactSpelling = true)]
        private static extern int DwmIsCompositionEnabled(out bool enabled);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    }
}
