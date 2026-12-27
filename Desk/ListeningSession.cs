using System.Diagnostics;
using System.IO;
using NAudio.Wave;

namespace EchoDesk;

/// <summary>One recording interval. The capture callback never waits for ASR or the dispatcher.</summary>
internal sealed class ListeningSession(bool demo, string? device, bool fastDemo = false, PlaybackApp? application = null)
{
    internal int ExamplePauseMs { get; init; } = 2200;
#if VERIFICATION
    internal bool RealTimeTail { get; init; }
    internal long ExampleStartTimestamp { get; private set; }
    internal double ExampleVoiceEndMs { get; private set; }
    private int exampleFinals;
#endif
    public bool Demo => demo;
    public event Action? Ready;
    public event Action<string,int?>? Interim;
    public event Action<bool>? WaitingChanged;
    public event Action<string,int?,bool>? StablePhrase;
    public event Action? SpeechResumed;
    public event Action<string,int?,bool>? Final;
    // Sample-clock age at the corresponding Final. Read before dispatching.
    internal int? FinalSilenceMs { get; private set; }
    private readonly SpeechQueue queue = new();
    public event Action? Backlog { add=>queue.Backlog+=value; remove=>queue.Backlog-=value; }
    internal int SegmentVersion=>queue.SegmentVersion;
    // Capture this inside ASR callbacks, then compare with SegmentVersion
    // again on the UI thread before using the text or starting any work.
    internal int RecognizingVersion=>queue.RecognizingVersion;
    internal void DiscardPendingSpeech()=>queue.DiscardPendingSpeech();
    private readonly CancellationTokenSource stop = new();
    private int level;
    private long lastSound, started;
    private volatile bool abort;

    public int TakeLevel() => Interlocked.Exchange(ref level, 0);
    public TimeSpan Elapsed => started == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(Interlocked.Read(ref started));
    public TimeSpan QuietFor => lastSound == 0 ? Elapsed : Stopwatch.GetElapsedTime(Interlocked.Read(ref lastSound));
    public void FlushPhrase() => queue.FlushPhrase();
    public void Stop(bool discard = false)
    {
        if (discard) abort = true;
        stop.Cancel();
        queue.Complete();
    }
    private void Feed(short[] samples)
    {
        int version=SegmentVersion;
        if (stop.IsCancellationRequested) return;
        int peak = 0;
        for (int i = 0; i < samples.Length; i++) peak = Math.Max(peak, Math.Abs((int)samples[i]));
        if (peak > 90) Interlocked.Exchange(ref lastSound, Stopwatch.GetTimestamp());
        if (peak > Volatile.Read(ref level)) Interlocked.Exchange(ref level, peak);
        queue.Push(samples,version);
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
            bool paced = !fastDemo;
#if VERIFICATION
            ExampleStartTimestamp = Stopwatch.GetTimestamp();
            paced |= RealTimeTail;
#endif
            async ValueTask Step(short[] samples,bool tail=false)
            {
                // A fast offline replay can fill the queue before RunAsync
                // even starts the decoder. Only this synthetic source can wait.
                if(!paced && !await queue.WaitForDemoSpaceAsync(stop.Token).ConfigureAwait(false))return;
                Feed(samples);
                played += 20;
                int remaining = played - (int)clock.ElapsedMilliseconds;
                if (paced && !tail && remaining > 0) await Task.Delay(remaining,stop.Token).ConfigureAwait(false);
            }
            while (!stop.IsCancellationRequested)
            {
                int count = wav.Read(buffer, 0, buffer.Length);
                if (count <= 0) break;
                var chunk = new short[320];
                Buffer.BlockCopy(buffer, 0, chunk, 0, count);
#if VERIFICATION
                // Track raw PCM before any VAD gain or zero padding. 'played'
                // already includes the actual length of an inserted pause.
                int last = Array.FindLastIndex(chunk, x => Math.Abs((int)x) >= 82);
                if (last >= 0) ExampleVoiceEndMs = played + (last + 1) / 16d;
#endif
                await Step(chunk).ConfigureAwait(false);
                // Simulate an interviewer pausing after "为什么". This uses the
                // identical recognition path as a meeting, with no audio device.
                if (played == 2720)
                    for (int i=0; i<ExamplePauseMs/20 && !stop.IsCancellationRequested; i++)
                        await Step(new short[320]).ConfigureAwait(false);
            }
#if VERIFICATION
            if (RealTimeTail)
            {
                // Let the ordinary pause detector finish the question at
                // recording speed. Bound the wait if no speech was decoded.
                int before = Volatile.Read(ref exampleFinals);
                for (int i=0; i<340 && Volatile.Read(ref exampleFinals)==before && !stop.IsCancellationRequested; i++)
                    await Step(new short[320]).ConfigureAwait(false);
            }
            else
#endif
            if (!stop.IsCancellationRequested)
                for (int i = 0; i < 38; i++) await Step(new short[320],tail:true).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { queue.Complete(ex); }
        finally { queue.Complete(); }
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
            queue.Complete();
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
                queue.Complete();
                _ = Task.Run(() => { source?.Stop(); program?.Stop(); });
            });
            // Buffer the first words while the local recognizer is loading.
            using var asr = new Transcriber(0);
            bool Current()=>!abort && queue.Current;
            queue.Interrupted += () =>
            {
                if(!Current())return;
                SpeechResumed?.Invoke();
                Interim?.Invoke("",null);
            };
            asr.Partial += s => { if (Current()) Interim?.Invoke(s,asr.DraftGapMs); };
            asr.WaitingChanged += waiting => { if (Current()) WaitingChanged?.Invoke(waiting); };
            // Stop still drains a pending Final. Do not start new speculative
            // work for buffered samples once the user stopped listening.
            asr.StablePhrase += (text,gap,cut) => { if (Current() && !stop.IsCancellationRequested) StablePhrase?.Invoke(text,gap,cut); };
            asr.SpeechResumed += () => { if (Current() && !stop.IsCancellationRequested) SpeechResumed?.Invoke(); };
            asr.Final += s =>
            {
                if (!Current() || string.IsNullOrWhiteSpace(s)) return;
                FinalSilenceMs=asr.FinalSilenceMs;
#if VERIFICATION
                if (demo && RealTimeTail) Interlocked.Increment(ref exampleFinals);
#endif
                Final?.Invoke(s.Trim(),asr.PreviousGapMs,asr.ContinuesCut);
            };
            while (await queue.WaitToReadAsync().ConfigureAwait(false))
            {
                if (stop.IsCancellationRequested) { source?.Stop(); program?.Stop(); }
                while (!abort && queue.TryProcess(asr)) { }
                if (abort) return;
            }
            await example.ConfigureAwait(false);
            source?.Stop();
            program?.Stop();
            if (!abort) queue.Finish(asr);
            if (inputFailure != null && !stop.IsCancellationRequested) throw inputFailure;
        }
        finally { stop.Cancel(); }
    });
}
