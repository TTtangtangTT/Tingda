#if VERIFICATION
using System.Windows;
using System.Windows.Interop;
using static EchoDesk.CapturePrivacy;

namespace EchoDesk;

internal static class CapturePrivacyChecks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException($"Capture privacy: {message}");
    }

    internal static void Run(Action<string> log)
    {
        static bool Call(Fake api, Request request)
        {
            bool ok = Apply(api, 42, request, out string reason);
            Require(ok == string.IsNullOrEmpty(reason), "missing or unexpected explanation");
            return ok;
        }

        Require(!TrySet(0, true, out string reason) && reason.Length > 0, "missing window");
        foreach (var blocked in new Fake[]
        {
            new() { SupportsExclusion = false }, new() { Own = false }, new() { Composing = false },
            new() { FailRead = 1 }, new() { MissingApi = true }
        })
            Require(!Call(blocked, Request.Enable) && blocked.Writes == 0, "wrote without verifying prerequisites");

        var api = new Fake();
        Require(Call(api, Request.Enable) && api.Value == 0x11, "enable");
        Require(Call(api, Request.Enable) && Call(api, Request.Check) && api.Writes == 1, "idempotent enable");
        api.Composing = false;
        Require(!Call(api, Request.Check), "missed disabled compositor");
        Require(Call(api, Request.Disable) && api.Value == 0, "clear after compositor loss");
        Require(Call(api, Request.Disable) && api.Writes == 2, "idempotent disable");
        api = new Fake { Value = 1 };
        Require(!Call(api, Request.Check) && api.Writes == 0, "accepted monitor-only mode");
        api = new Fake { FailWrite = 1 };
        Require(!Call(api, Request.Enable) && api.Value == 0, "accepted rejected call");
        api = new Fake { SubstituteMonitor = true };
        Require(!Call(api, Request.Enable) && api.Value == 0 && api.Writes == 2, "did not revert monitor-only fallback");
        api = new Fake { Value = 0x11, FailRead = 2 };
        Require(!Call(api, Request.Disable) && api.Value == 0x11 && api.Writes == 2, "failed to restore after unreadable change");
        api = new Fake { FailRead = 2, FailWrite = 2 };
        Require(!Call(api, Request.Enable) && api.Writes == 2, "silently accepted rollback failure");
        log("PASS privacy: prerequisites, exact flags, recheck, rollback, disable");

        // Exercise only a fresh, never-shown HWND. No pixels are captured.
        var window = new Window { Width = 160, Height = 120, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            nint hwnd = new WindowInteropHelper(window).EnsureHandle();
            Require(!window.IsVisible && !Check(hwnd, out _), "unexpected initial window state");
            if (!TrySet(hwnd, true, out reason))
            {
                log("SKIP native privacy: " + reason);
                return;
            }
            Require(Check(hwnd, out reason), reason);
            Require(TrySet(hwnd, false, out reason) && !Check(hwnd, out _), "clear flag");
            if (WindowEffects.ApplyOpacity(window, 70))
            {
                Require(TrySet(hwnd, true, out reason) && Check(hwnd, out reason), "layered window: " + reason);
                Require(TrySet(hwnd, false, out reason) && !Check(hwnd, out _), "layered window clear");
                Require(WindowEffects.ApplyOpacity(window, 100), "restore opacity");
                log("PASS native privacy: layered HWND");
            }
            Require(!window.IsVisible, "window was shown");
            log("PASS native privacy: hidden HWND, exclusion readback and removal");
        }
        finally { window.Close(); }
    }

    private sealed class Fake : IWindows
    {
        public bool SupportsExclusion { get; init; } = true;
        public bool Composing { get; set; } = true;
        public bool Own = true, MissingApi, SubstituteMonitor;
        public uint Value;
        public int FailRead, FailWrite, Writes;
        private int reads;
        public bool OwnsWindow(nint hwnd) => Own;

        public bool Read(nint hwnd, out uint value)
        {
            if (MissingApi) throw new EntryPointNotFoundException();
            value = Value;
            return ++reads != FailRead;
        }

        public bool Write(nint hwnd, uint value)
        {
            if (++Writes == FailWrite) return false;
            Value = SubstituteMonitor && value == 0x11 ? 1 : value;
            return true;
        }
    }
}
#endif
