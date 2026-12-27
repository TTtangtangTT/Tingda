using System.Diagnostics;
using System.IO;
using System.Threading.Channels;
using NAudio.Wave;

namespace EchoDesk;

/// <summary>One recording interval. The capture callback never waits for ASR or the dispatcher.</summary>
internal sealed class ListeningSession(bool demo, string? device, bool fastDemo = false, PlaybackApp? application = null)
{
    internal int ExamplePauseMs { get; init; } = 2200;
    public bool Demo => demo;
    public event Action? Ready;
    public event Action<string,int?>? Interim;
    public event Action<bool>? WaitingChanged;
    public event Action<string,int?,bool>? Final;
    public event Action? Backlog;
    private readonly Channel<short[]> queue = Channel.CreateBounded<short[]>(
        new BoundedChannelOptions(320) { SingleReader = true, SingleWriter = false });
    private readonly CancellationTokenSource stop = new();
    private int level, dropped;
    private long lastSound, started;
    private volatile bool abort;

    public int TakeLevel() => Interlocked.Exchange(ref level, 0);
    public TimeSpan Elapsed => started == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(Interlocked.Read(ref started));
    public TimeSpan QuietFor => lastSound == 0 ? Elapsed : Stopwatch.GetElapsedTime(Interlocked.Read(ref lastSound));
    public void FlushPhrase() => queue.Writer.TryWrite([]);
    public void Stop(bool discard = false)
    {
        if (discard) abort = true;
        stop.Cancel();
        queue.Writer.TryComplete();
    }
    private void Feed(short[] samples)
    {
        if (stop.IsCancellationRequested) return;
        int peak = 0;
        for (int i = 0; i < samples.Length; i++) peak = Math.Max(peak, Math.Abs((int)samples[i]));
        if (peak > 90) Interlocked.Exchange(ref lastSound, Stopwatch.GetTimestamp());
        if (peak > Volatile.Read(ref level)) Interlocked.Exchange(ref level, peak);
        if (!queue.Writer.TryWrite(samples) && !stop.IsCancellationRequested && Interlocked.Increment(ref dropped) == 1) Backlog?.Invoke();
    }
    private async Task FeedExampleAsync()
    {
        try
        {
            using var resource = typeof(ListeningSession).Assembly.GetManifestResourceStream("EchoDesk.Example.wav")
                ?? throw new FileNotFoundException("找不到内置示例。");
            using var wav = new WaveFileReader(resource);
            var buffer = new byte[640];
            var clock = Stopwatch.StartNew();
            int played = 0;
            async ValueTask Step(short[] samples)
            {
                Feed(samples);
                played += 20;
                int remaining = played - (int)clock.ElapsedMilliseconds;
                if (!fastDemo && remaining > 0) await Task.Delay(remaining,stop.Token).ConfigureAwait(false);
            }
            while (!stop.IsCancellationRequested)
            {
                int count = wav.Read(buffer, 0, buffer.Length);
                if (count <= 0) break;
                var chunk = new short[320];
                Buffer.BlockCopy(buffer, 0, chunk, 0, count);
                await Step(chunk).ConfigureAwait(false);
                // Simulate an interviewer pausing after "为什么". This uses the
                // identical recognition path as a meeting, with no audio device.
                if (played == 2720)
                    for (int i=0; i<ExamplePauseMs/20 && !stop.IsCancellationRequested; i++)
                        await Step(new short[320]).ConfigureAwait(false);
            }
            if (!stop.IsCancellationRequested)
                for (int i = 0; i < 38; i++) Feed(new short[320]);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { queue.Writer.TryComplete(ex); }
        finally { queue.Writer.TryComplete(); }
    }

    public Task RunAsync() => Task.Run(async () =>
    {
        if (stop.IsCancellationRequested) return;
        if (!demo && application == null && string.IsNullOrWhiteSpace(device))
            throw new InvalidOperationException("请先选择收听来源。");
        using var source = !demo && application == null ? new AudioCapture() : null;
        using var program = !demo && application != null ? new ProcessAudio() : null;
        Exception? inputFailure = null;
        void OnFault(string text)
        {
            inputFailure = new InvalidOperationException(text);
            queue.Writer.TryComplete();
        }
        if (program != null)
        {
            if (!application!.IsCurrent()) throw new InvalidOperationException("此应用已退出，请刷新后重新选择。");
            program.Samples += Feed;
            program.Faulted += OnFault;
            program.Start(application.Id, application.Started);
        }
        if (source != null)
        {
            source.Samples += Feed;
            source.Faulted += OnFault;
            source.Start(device);
        }
        try
        {
            if (stop.IsCancellationRequested) return;
            Interlocked.Exchange(ref started, Stopwatch.GetTimestamp());
            Ready?.Invoke();
            var example = demo ? FeedExampleAsync() : Task.CompletedTask;
            using var stopAudio = stop.Token.Register(() =>
            {
                queue.Writer.TryComplete();
                _ = Task.Run(() => { source?.Stop(); program?.Stop(); });
            });
            // Buffer the first words while the local recognizer is loading.
            using var asr = new Transcriber(0);
            asr.Partial += s => { if (!abort) Interim?.Invoke(s,asr.DraftGapMs); };
            asr.WaitingChanged += waiting => { if (!abort) WaitingChanged?.Invoke(waiting); };
            asr.Final += s => { if (!abort && !string.IsNullOrWhiteSpace(s)) Final?.Invoke(s.Trim(),asr.PreviousGapMs,asr.ContinuesCut); };
            while (await queue.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                if (stop.IsCancellationRequested) { source?.Stop(); program?.Stop(); }
                while (queue.Reader.TryRead(out var samples))
                {
                    if (abort) return;
                    if (samples.Length == 0) asr.Flush();
                    else asr.Push(samples);
                }
            }
            await example.ConfigureAwait(false);
            source?.Stop();
            program?.Stop();
            if (!abort) asr.Flush();
            if (inputFailure != null && !stop.IsCancellationRequested) throw inputFailure;
        }
        finally { stop.Cancel(); }
    });
}
