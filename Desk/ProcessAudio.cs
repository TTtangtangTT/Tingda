using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace EchoDesk;

/// <summary>Windows process-tree loopback. No endpoint or microphone fallback is allowed.</summary>
internal sealed class ProcessAudio : IDisposable
{
    public static bool Supported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
    public event Action<short[]>? Samples;
    public event Action<string>? Faulted;

    private readonly object gate = new();
    private Run? current;
    private bool disposed;

    public void Start(int processId, long expectedStarted)
    {
        if (!Supported) throw new PlatformNotSupportedException("按应用收听需要 Windows 11。");
        if (processId <= 0) throw new ArgumentOutOfRangeException(nameof(processId), "请选择正在运行的会议应用。");
        if (expectedStarted <= 0) throw new ArgumentOutOfRangeException(nameof(expectedStarted), "无法确认应用实例，请刷新后重新选择。");
        var run = new Run();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (current != null) throw new InvalidOperationException("已开始收听，请先停止。");
            run.Worker = new Thread(() => Capture(run, processId, expectedStarted)) { IsBackground = true, Name = "EchoDesk application audio" };
            run.Worker.SetApartmentState(ApartmentState.MTA);
            current = run;
            try { run.Worker.Start(); }
            catch { current = null; throw; }
        }
        try { run.Ready.Task.WaitAsync(TimeSpan.FromSeconds(7)).GetAwaiter().GetResult(); }
        catch (TimeoutException ex)
        {
            End(run);
            throw new InvalidOperationException("应用声音初始化超时，请重新选择会议应用。", ex);
        }
        catch { End(run); throw; }
    }

    private const string Exited = "所选应用已退出，已停止收听。请重新选择会议应用。";

    private void Capture(Run run, int processId, long expectedStarted)
    {
        try
        {
            using var target = new ProcessExit(processId, expectedStarted);
            if (run.Stopping) { run.Ready.TrySetCanceled(); return; }
            if (target.WaitOne(0)) throw new InvalidOperationException(Exited);
            using var available = new AutoResetEvent(false);
            using var client = Activate(processId);
            // Keep the Windows mix in float until our final conversion, avoiding PCM16 dither.
            var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
            var pipe = new LoopbackPcm(format, block =>
            {
                if (!run.Stopping) Samples?.Invoke(block);
            });
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback |
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm,
                0, 0, format, Guid.Empty);
            var input = client.AudioCaptureClient;
            client.SetEventHandle(available.SafeWaitHandle.DangerousGetHandle());
            var buffer = new byte[checked(client.BufferSize * format.BlockAlign)];
            WaitHandle[] handles = [target, available];
            if (run.Stopping) { run.Ready.TrySetCanceled(); return; }
            if (target.WaitOne(0)) throw new InvalidOperationException(Exited);
            client.Start();
            try
            {
                long lastPacket = Stopwatch.GetTimestamp();
                run.Ready.TrySetResult();
                while (!run.Stopping)
                {
                    // Test process termination before audio readiness, even if both are signaled.
                    if (WaitHandle.WaitAny(handles, 25) == 0) throw new InvalidOperationException(Exited);
                    for (int i = 0; i < 32 && !run.Stopping && input.GetNextPacketSize() > 0; i++)
                    {
                        var ptr = input.GetBuffer(out int frames, out AudioClientBufferFlags flags);
                        if (frames <= 0) break;
                        int bytes = checked(frames * format.BlockAlign);
                        try
                        {
                            if ((flags & AudioClientBufferFlags.Silent) != 0) Array.Clear(buffer, 0, bytes);
                            else Marshal.Copy(ptr, buffer, 0, bytes);
                        }
                        finally { input.ReleaseBuffer(frames); }
                        lastPacket = Stopwatch.GetTimestamp();
                        pipe.Push(buffer.AsSpan(0, bytes));
                    }
                    pipe.PadIdle(Stopwatch.GetElapsedTime(lastPacket));
                }
            }
            finally { client.Stop(); }
        }
        catch (Exception ex)
        {
            string reason = ex switch
            {
                COMException => $"无法收听所选应用 (0x{ex.HResult:X8})，请检查应用是否正在运行。",
                TimeoutException => "应用音频接口响应超时，请稍后重试。",
                _ => ex.Message
            };
            if (!run.Ready.TrySetException(new InvalidOperationException(reason, ex)) && !run.Stopping)
                Faulted?.Invoke(reason);
        }
        finally { lock (gate) { if (current == run) current = null; } }
    }

    public void Stop() => End(null);
    public void Dispose() => End(null, true);

    private void End(Run? expected, bool dispose = false)
    {
        Run? run;
        lock (gate)
        {
            disposed |= dispose;
            run = current;
            if (run == null || (expected != null && run != expected)) return;
            current = null;
            run.Stopping = true;
            run.Ready.TrySetCanceled();
        }
        if (run.Worker != Thread.CurrentThread) run.Worker.Join(750);
    }

    private sealed class Run
    {
        public volatile bool Stopping;
        public Thread Worker = null!;
        public readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Verify the exact UTC FILETIME on the same process handle we wait on during capture.
    // A recycled PID or inaccessible process must never substitute for the selected instance.
    private sealed class ProcessExit : WaitHandle
    {
        public ProcessExit(int pid, long expectedStarted)
        {
            const uint Synchronize = 0x00100000, QueryLimitedInformation = 0x1000;
            var handle = OpenProcess(Synchronize | QueryLimitedInformation, false, pid);
            try
            {
                if (handle.IsInvalid || !GetProcessTimes(handle, out long created, out _, out _, out _))
                {
                    int code = Marshal.GetLastWin32Error();
                    throw new InvalidOperationException(code == 5 ? "无法访问所选应用，请选择当前用户的会议窗口。" : Exited,
                        new Win32Exception(code));
                }
                if (created != expectedStarted)
                    throw new InvalidOperationException("所选应用实例已变化，请刷新后重新选择。");
                SafeWaitHandle = handle;
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }
    }

    private static AudioClient Activate(int pid)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS is a three-DWORD VT_BLOB. Mode 0 includes only the
        // given process and its descendants. Mode 1 would invert the filter and is never used.
        int[] parameters = [1 /* PROCESS_LOOPBACK */, pid, 0 /* INCLUDE_TARGET_PROCESS_TREE */];
        var pinned = GCHandle.Alloc(parameters, GCHandleType.Pinned);
        var completion = new Completion();
        nint operation = 0;
        try
        {
            var blob = new PropVariant
            {
                vt = (short)VarEnum.VT_BLOB,
                blobVal = new Blob { Length = parameters.Length * sizeof(int), Data = pinned.AddrOfPinnedObject() }
            };
            var iid = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",
                ref iid, ref blob, completion, out operation));
            return completion.Result.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        catch
        {
            // Dispose a late activation result without ever starting that stream.
            if (!completion.Result.TrySetCanceled() && completion.Result.Task.IsCompletedSuccessfully)
                completion.Result.Task.Result.Dispose();
            throw;
        }
        finally
        {
            if (operation != 0) Marshal.Release(operation);
            pinned.Free();
            GC.KeepAlive(completion);
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly TaskCompletionSource<AudioClient> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            try
            {
                operation.GetActivateResult(out int status, out object value);
                Marshal.ThrowExceptionForHR(status);
                var client = new AudioClient((IAudioClient)value);
                if (!Result.TrySetResult(client)) client.Dispose();
            }
            catch (Exception ex) { Result.TrySetException(ex); }
        }
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
    private interface IAgileObject { }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string path, ref Guid iid, ref PropVariant activation,
        IActivateAudioInterfaceCompletionHandler handler, out nint operation);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern SafeWaitHandle OpenProcess(uint access, bool inheritHandle, int processId);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool GetProcessTimes(SafeWaitHandle process, out long created, out long exited, out long kernel, out long user);
}
