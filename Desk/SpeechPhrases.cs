using System.Threading.Channels;

namespace EchoDesk;

/// <summary>Hold verified VAD segments across short pauses. Only the audio consumer changes phrase state.</summary>
internal sealed partial class Transcriber
{
    private const int MaxSpan = 54 * Rate, MaxJoint = 12 * Rate, MaxText = 680, MaxFinalText = 12_000;
    private int _pauseSamples = -1, _automaticWait, _segments;
    private long _position, _phraseStart, _speechEnd, _lastSignal;
    private long? _segmentOnset, _phraseOnset, _phraseVoiceEnd, _previousVoiceEnd;
    private bool _waiting, _stablePending;
    private string _phrase = "";
    private float[]? _joint;
    private bool PhraseAtLimit => _segments > 0 && _position - _phraseStart >= MaxSpan;

    public event Action<bool>? WaitingChanged;
    // Stable is a reversible endpoint, never a transcript or submission.
    // It carries the same onset and safety-cut information as its Final.
    public event Action<string,int?,bool>? StablePhrase;
    public event Action? SpeechResumed;

    // Read synchronously in the matching Final / Partial callback, before dispatching to the UI.
    internal int? PreviousGapMs { get; private set; }
    internal bool ContinuesCut { get; private set; }
    internal int? DraftGapMs { get; private set; }
    // Audio-clock age of this phrase's last voiced sample at Final. This
    // excludes wall-clock backlog and may include speech from a new phrase.
    internal int? FinalSilenceMs { get; private set; }

    // A VAD onset arrives after several voiced frames. Locate the start once in
    // its retained pre-roll, then freeze it through all previews and continuations.
    private static long? VoiceStart(ReadOnlySpan<float> signal, long origin)
    {
        for (int i = 0; i < signal.Length; ++i)
            if (Math.Abs(signal[i]) >= 0.0025f) return origin + i;
        return null;
    }

    private static long? VoiceEnd(ReadOnlySpan<float> signal, long end)
    {
        for (int i = signal.Length - 1; i >= 0; --i)
            if (Math.Abs(signal[i]) >= 0.0025f) return end - (signal.Length - 1 - i);
        return null;
    }

    private int? GapFromPrevious(long? onset)
    {
        if (onset is not long start || _previousVoiceEnd is not long end) return null;
        long ms = Math.Max(0, start - end) / (Rate / 1000);
        return ms <= int.MaxValue ? (int)ms : null;
    }

    // -1 preserves per-segment output in the parameterless constructor. 0 adapts to
    // the recognized phrase. Positive delays give reproducible boundaries in tests.
    public Transcriber(int pauseMs) : this() => SetPause(pauseMs);
    public void SetPause(int pauseMs) =>
        Volatile.Write(ref _pauseSamples, pauseMs == 0 ? 0 : Math.Clamp(pauseMs, 1200, 6000) * (Rate / 1000));

    private void SetWaiting(bool value)
    {
        if (_waiting == value) return;
        _waiting = value;
        WaitingChanged?.Invoke(value);
    }

    private void CheckPause(bool flushing)
    {
        if (_segments == 0) return;
        int delay = Volatile.Read(ref _pauseSamples);
        var deadline = _speechEnd + (delay == 0 ? _automaticWait : delay);
        // Silero needs ~180 ms of speech to confirm a new onset. Allow it to catch up if
        // a sound has just begun. Stationary background noise cannot extend a pause indefinitely.
        if (_position >= deadline && (_position - _lastSignal >= Rate / 4 || _position - deadline >= Rate / 3))
        {
            CommitPhrase();
            return;
        }
        // Send one hint per verified endpoint, never per preview or silence
        // frame. A manual flush and an immediately committed phrase skip it.
        if (!_stablePending || flushing) return;
        _stablePending = false;
        var gap = GapFromPrevious(_phraseOnset);
        StablePhrase?.Invoke(_phrase, gap, FollowsSafetyCut(gap));
    }

    private string DecodePreview(ReadOnlySpan<float> speech)
    {
        // A resumed syllable can sound like a whole word on its own. Use a short
        // shared context for previews too, provided the confirmed prefix survives.
        if (_joint is { Length: <= 6 * Rate } && Splice(_joint, speech) is { } clip)
        {
            var revised = Decode(clip);
            Array.Clear(clip);
            var prefix = Content(_phrase);
            var combined = Content(revised);
            int keep = prefix.Length >= 5 ? prefix.Length - 2 : prefix.Length;
            if (combined.Length > prefix.Length && combined.StartsWith(prefix[..keep], StringComparison.Ordinal))
                return revised;
        }
        string next = Decode(speech);
        return next.Length > 0 ? JoinText(_phrase, next) : "";
    }

    private void CapturePhrase(int start, float[] samples, bool force)
    {
        // Front().Start is in the same sample clock as AcceptWaveform(). The segment ends
        // before the 680 ms of silence that triggered its publication, not at callback time.
        long end = (long)start + samples.Length;
        if (end > _position || end < _position - Rate * 2) end = _position;
        int stop = _length - (int)(_position - end);
        // Preserve the consonant before a delayed VAD onset using the existing pre-roll.
        ReadOnlySpan<float> speech = stop >= samples.Length ? _preview.AsSpan(0, stop) : samples;
        var text = Decode(speech);
        if (text.Length == 0)
        {
            if (_phrase.Length > 0) { PublishPreview(_phrase); SetWaiting(!force); }
            else PublishPreview("");
            return;
        }
        if (_segments > 0 && (_phrase.Length + text.Length > MaxText || PhraseTiming.Separate(_phrase, text)))
            CommitPhrase();
        if (_segments == 0)
        {
            _phraseStart = end - speech.Length;
            _phraseOnset = _segmentOnset ?? VoiceStart(speech, _phraseStart);
        }
        _segments++;
        _speechEnd = end;
        _phraseVoiceEnd = VoiceEnd(speech, end);
        var assembled = JoinText(_phrase, text);
        if (_segments == 1 || _joint != null)
        {
            // A pause can fall inside a word. Re-decode a bounded contiguous audio clip so the
            // recognizer sees both sides, without ever feeding provisional text back into ASR.
            var previous = _joint;
            _joint = Splice(previous, speech);
            if (previous != null) Array.Clear(previous);
            if (_segments > 1 && _joint != null)
            {
                var revised = Decode(_joint);
                if (KeepsBothSides(_phrase, text, revised)) assembled = revised;
            }
        }
        _phrase = assembled;
        if (force || _phrase.Length >= MaxText || _segments >= 16) { CommitPhrase(); return; }
        _automaticWait = Math.Clamp(PhraseTiming.WaitMs(_phrase), 1200, 6000) * (Rate / 1000);
        PublishPreview(_phrase);
        _stablePending = true;
        SetWaiting(true);
    }

    private static float[]? Splice(float[]? first, ReadOnlySpan<float> second)
    {
        // Trim only quiet rims. Keep a small ramp of real samples at both sides of the splice.
        int left = 0, right = second.Length;
        while (left < right && Math.Abs(second[left]) < 0.0025f) left++;
        while (right > left && Math.Abs(second[right - 1]) < 0.0025f) right--;
        if (right <= left) return null;
        left = Math.Max(0, left - Rate / 50);
        right = Math.Min(second.Length, right + Rate / 50);
        while (left < right && second[left] == 0) left++;
        while (right > left && second[right - 1] == 0) right--;
        var piece = second[left..right];
        int prefix = first?.Length ?? 0;
        if (prefix + piece.Length > MaxJoint) return null;
        var joined = new float[prefix + piece.Length];
        first?.CopyTo(joined, 0);
        piece.CopyTo(joined.AsSpan(prefix));
        return joined;
    }

    private static string Content(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static bool KeepsBothSides(string first, string second, string revised)
    {
        var a = Content(first);
        var b = Content(second);
        var combined = Content(revised);
        if (combined.Length < (a.Length + b.Length) * 0.7 || combined.Length > a.Length + b.Length + 5) return false;
        // The syllables at the joint may need correction. The rest must remain recognizable.
        return combined.StartsWith(a[..Math.Min(3, a.Length)], StringComparison.Ordinal) &&
            (b.Length < 3 ? combined.Length > a.Length : combined.EndsWith(b[^Math.Min(3, b.Length - 1)..], StringComparison.Ordinal));
    }

    internal static string JoinText(string first, string next)
    {
        if (first.Length == 0) return next;
        if (next.Length == 0) return first;
        string left = first.TrimEnd(' ', '。', '？', '！', '?', '!', '.', '…');
        string right = next.TrimStart(' ', '，', ',', '。', '？', '?');
        if (left.Length == 0) return right;
        if (right.Length == 0) return first;
        bool space = (char.IsAsciiLetterOrDigit(left[^1]) || left[^1] is ',' or ';' or ':') && char.IsAsciiLetterOrDigit(right[0]);
        return left + (space ? " " : "") + right;
    }

    private void CommitPhrase()
    {
        if (_segments == 0) return;
        string text = _phrase;
        var onset = _phraseOnset;
        var end = _phraseVoiceEnd;
        DiscardPhrase();
        _lastPreview = "";
        PublishFinal(text, onset, end, split: true);
    }

    // Only an automatic safety cut rebases the previous end into the
    // preceding sample clock. A manual flush sets it to null.
    private bool FollowsSafetyCut(int? gap) => _previousVoiceEnd is <= 0 && gap is >= 0 and <= 200;

    private void PublishFinal(string text, long? onset, long? end, bool split)
    {
        PreviousGapMs = GapFromPrevious(onset);
        ContinuesCut = FollowsSafetyCut(PreviousGapMs);
        FinalSilenceMs = end.HasValue ? (int)Math.Max(0, _position - end.Value) / (Rate / 1000) : null;
        DraftGapMs = null;
        _previousVoiceEnd = end;
        // 680 characters bounds the ASR working phrase, not a question. Keep
        // a dense single recognition result intact for the downstream reader.
        if (!split || text.Length <= MaxFinalText) Final?.Invoke(text);
        else foreach (var part in SplitLongText(text,MaxFinalText))
        {
            Final?.Invoke(part);
            PreviousGapMs = 0; // A text-only split does not end this capture.
            ContinuesCut = true;
        }
    }

    // Even a single dense 27-second segment can exceed the combined text budget.
    // Split it without dropping words or dividing a surrogate pair.
    internal static IEnumerable<string> SplitLongText(string text,int max=MaxText)
    {
        if(max<2)throw new ArgumentOutOfRangeException(nameof(max));
        while (text.Length > max)
        {
            int n = text.AsSpan(0, max).LastIndexOfAny("。？！；，.!?,; ") + 1;
            if (n < max / 2) n = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
            yield return text[..n];
            text = text[n..];
        }
        if (text.Length > 0) yield return text;
    }

    private void DiscardPhrase()
    {
        _stablePending = false;
        SetWaiting(false);
        if (_joint != null) Array.Clear(_joint);
        _joint = null;
        _segments = 0;
        _phrase = "";
        _phraseStart = _speechEnd = 0;
        _phraseOnset = _phraseVoiceEnd = null;
    }
}

// One PCM producer, one recognizer and occasional UI control messages.
// Tag the block following a loss instead of clearing the whole backlog.
// This keeps complete utterances ahead of a hole, even on a slow CPU.
internal sealed class SpeechQueue(int capacity=320)
{
    private readonly record struct Block(short[]? Samples,int Version,int Losses);
    private readonly Channel<Block> blocks=Channel.CreateBounded<Block>(
        new BoundedChannelOptions(capacity) { SingleReader=true, SingleWriter=false });
    private int version, losses, observedLosses;
    private volatile bool completed;
    internal event Action? Backlog;
    internal event Action? Interrupted;
    internal int SegmentVersion=>Volatile.Read(ref version);
    internal int RecognizingVersion { get; private set; }
    internal bool Current=>RecognizingVersion==SegmentVersion;

    internal void Push(short[] samples,int captureVersion)
    {
        if(blocks.Writer.TryWrite(new(samples,captureVersion,Volatile.Read(ref losses))))return;
        if(!completed && Interlocked.Increment(ref losses)==1)Backlog?.Invoke();
    }

    internal void FlushPhrase()=>blocks.Writer.TryWrite(new([],SegmentVersion,Volatile.Read(ref losses)));
    internal void DiscardPendingSpeech()
    {
        int next=Interlocked.Increment(ref version);
        // Wake an idle consumer. If full, it is already awake and will see
        // the version change before it can accept any newer audio.
        blocks.Writer.TryWrite(new(null,next,Volatile.Read(ref losses)));
    }

    internal void Complete(Exception? reason=null)
    {
        completed=true;
        blocks.Writer.TryComplete(reason);
    }

    internal ValueTask<bool> WaitToReadAsync()=>blocks.Reader.WaitToReadAsync();
    internal ValueTask<bool> WaitForDemoSpaceAsync(CancellationToken ct)=>blocks.Writer.WaitToWriteAsync(ct);
    internal bool TryProcess(Transcriber asr)
    {
        if(!blocks.Reader.TryRead(out var block))return false;
        int current=SegmentVersion;
        // Even a full queue (where the wake-up marker did not fit) releases
        // held audio as soon as the consumer returns from a native decode.
        if(block.Version==current || current!=RecognizingVersion)
            CheckBoundary(asr,current,block.Losses);
        if(block.Version!=current)return true;
        if(block.Samples is {Length:0})asr.Flush();
        else if(block.Samples!=null)asr.Push(block.Samples);
        return true;
    }

    internal void Finish(Transcriber asr)
    {
        // The capture may have ended immediately after the missing block.
        CheckBoundary(asr,SegmentVersion,Volatile.Read(ref losses));
        asr.Flush();
    }

    private void CheckBoundary(Transcriber asr,int current,int missing)
    {
        bool switched=current!=RecognizingVersion;
        if(!switched && missing<=observedLosses)return;
        asr.DiscardPendingSpeech();
        RecognizingVersion=current;
        observedLosses=Math.Max(observedLosses,missing);
        if(!switched)Interrupted?.Invoke();
    }
}
