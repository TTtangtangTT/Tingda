using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace EchoDesk;

internal sealed record PlaybackDevice(string Id, string Name, bool IsDefault);

/// <summary>Only the selected playback endpoint is opened. Callbacks run on a background thread.</summary>
internal sealed class AudioCapture : IDisposable
{
    private readonly object gate = new();
    private Run? current;
    private bool disposed;

    public event Action<short[]>? Samples;
    public event Action<string>? Faulted;

    public static IReadOnlyList<PlaybackDevice> ListDevices()
    {
        using var devices = new MMDeviceEnumerator();
        using var preferred = devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : null;
        string? defaultId = preferred?.ID;
        var result = new List<PlaybackDevice>();
        foreach (var endpoint in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (endpoint)
            {
                try
                {
                    string id = endpoint.ID;
                    result.Add(new(id, endpoint.FriendlyName,
                        string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)));
                }
                catch (COMException) { /* An endpoint may go away while the list is being read. */ }
            }
        }
        return result.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name).ToList();
    }

    public void Start(string? deviceId)
    {
        var run = new Run();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (current != null) throw new InvalidOperationException("已开始采集，请先停止。");
            run.Worker = new Thread(() => Capture(run, deviceId)) { IsBackground = true, Name = "EchoDesk loopback" };
            run.Worker.SetApartmentState(ApartmentState.MTA);
            current = run;
            try { run.Worker.Start(); }
            catch { current = null; throw; }
        }
        try { run.Ready.Task.WaitAsync(TimeSpan.FromSeconds(6)).GetAwaiter().GetResult(); }
        catch (TimeoutException ex)
        {
            End(run);
            throw new InvalidOperationException("扬声器初始化超时，请检查设备后重试。", ex);
        }
        catch { End(run); throw; }
    }

    private void Capture(Run run, string? deviceId)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var endpoint = string.IsNullOrWhiteSpace(deviceId)
                ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                : devices.GetDevice(deviceId);
            if (endpoint.DataFlow != DataFlow.Render || endpoint.State != DeviceState.Active)
                throw new InvalidOperationException("请选择已连接的播放设备。");

            using var client = endpoint.AudioClient;
            var format = client.MixFormat;
            var pipe = new LoopbackPcm(format, block =>
            {
                if (!run.Stopping) Samples?.Invoke(block);
            });
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback,
                TimeSpan.FromMilliseconds(240).Ticks, 0, format, Guid.Empty);
            var input = client.AudioCaptureClient; // Disposed by AudioClient on this same thread.
            var buffer = new byte[checked(client.BufferSize * format.BlockAlign)];
            if (run.Stopping) { run.Ready.TrySetCanceled(); return; }
            client.Start();
            try
            {
                long lastPacket = Stopwatch.GetTimestamp();
                run.Ready.TrySetResult();
                while (!run.Stopping)
                {
                    while (!run.Stopping && input.GetNextPacketSize() > 0)
                    {
                        var ptr = input.GetBuffer(out int frames, out AudioClientBufferFlags flags);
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
                    // A WASAPI loopback stream can stop delivering packets entirely during silence.
                    // Hold back a short grace period for driver scheduling jitter.
                    pipe.PadIdle(Stopwatch.GetElapsedTime(lastPacket));
                    Thread.Sleep(12);
                }
            }
            finally { client.Stop(); }
        }
        catch (Exception ex)
        {
            string reason = ex switch
            {
                COMException => $"播放设备不可用 (0x{ex.HResult:X8})，请检查会议扬声器并重新选择。",
                _ => $"无法采集系统声音。{ex.Message}"
            };
            if (!run.Ready.TrySetException(new InvalidOperationException(reason, ex)) && !run.Stopping)
                Faulted?.Invoke(reason);
        }
        finally
        {
            lock (gate) { if (current == run) current = null; }
        }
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
            if (run == null || (expected != null && expected != run)) return;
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
}

/// <summary>Stateful downmix and band-limited resampling. Emits new, contiguous 20 ms PCM16 blocks.</summary>
internal sealed class LoopbackPcm
{
    private const int Rate = 16000, BlockSize = Rate / 50;
    private readonly Action<short[]> emit;
    private readonly int inputRate, channels, width;
    private readonly bool floating;
    private readonly WdlResampler resampler = new();
    private readonly float[] scratch = new float[Rate / 10 + 128];
    private short[] block = new short[BlockSize];
    private int used;
    private long padded;

    public LoopbackPcm(WaveFormat format, Action<short[]> emit)
    {
        this.emit = emit;
        if (format is WaveFormatExtensible extensible) format = extensible.ToStandardWaveFormat();
        inputRate = format.SampleRate;
        channels = format.Channels;
        width = format.BitsPerSample / 8;
        floating = format.Encoding == WaveFormatEncoding.IeeeFloat;
        if (inputRate is < 8000 or > 384000 || channels < 1 || format.BlockAlign != width * channels ||
            (floating ? format.BitsPerSample != 32 :
            format.Encoding != WaveFormatEncoding.Pcm || format.BitsPerSample is not (8 or 16 or 24 or 32)))
            throw new NotSupportedException("设备格式不受支持，请将扬声器格式设为 48 kHz 立体声。");
        // Preserve a comparable cutoff even on high-rate USB audio interfaces.
        int filterLength = Math.Max(96, (inputRate + Rate - 1) / Rate * 32);
        resampler.SetMode(true, 0, true, filterLength, 64);
        resampler.SetFeedMode(true);
        resampler.SetRates(inputRate, Rate);
    }

    public void Push(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length % (channels * width) != 0) throw new ArgumentException("音频数据未按帧对齐。");
        padded = 0;
        Convert(bytes, bytes.Length / (channels * width));
    }

    public void PadIdle(TimeSpan idle)
    {
        // Pad through the same filter as real input, including its pending tail. Bound work after sleep.
        long target = (long)((idle.TotalSeconds - 0.060) * inputRate);
        long missing = target - padded;
        if (missing < inputRate / 50) return;
        padded = target;
        Convert(default, (int)Math.Min(missing, inputRate));
    }

    private void Convert(ReadOnlySpan<byte> bytes, int frames)
    {
        while (frames > 0)
        {
            int count = Math.Min(frames, inputRate / 10);
            int n = resampler.ResamplePrepare(count, 1, out float[] input, out int offset);
            if (n != count) throw new InvalidOperationException("重采样缓冲区初始化失败。");
            if (bytes.IsEmpty) Array.Clear(input, offset, count);
            else
            {
                for (int i = 0; i < count; i++)
                {
                    float sum = 0;
                    for (int ch = 0; ch < channels; ch++, bytes = bytes[width..])
                    {
                        float value = floating ? BinaryPrimitives.ReadSingleLittleEndian(bytes) : width switch
                        {
                            1 => (bytes[0] - 128) / 128f,
                            2 => BinaryPrimitives.ReadInt16LittleEndian(bytes) / 32768f,
                            3 => (bytes[0] | bytes[1] << 8 | (sbyte)bytes[2] << 16) / 8388608f,
                            _ => BinaryPrimitives.ReadInt32LittleEndian(bytes) / 2147483648f
                        };
                        if (float.IsFinite(value)) sum += Math.Clamp(value, -1, 1);
                    }
                    input[offset + i] = sum / channels;
                }
            }
            int produced = resampler.ResampleOut(scratch, 0, count, scratch.Length, 1);
            for (int i = 0; i < produced; i++)
            {
                block[used++] = (short)Math.Clamp(MathF.Round(scratch[i] * 32768f), short.MinValue, short.MaxValue);
                if (used != BlockSize) continue;
                emit(block);
                used = 0;
                block = new short[BlockSize];
            }
            frames -= count;
        }
    }
}
