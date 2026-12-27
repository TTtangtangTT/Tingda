using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SherpaOnnx;

namespace EchoDesk;

/// <summary>
/// One offline ASR session, called serially by the audio consumer. Silero detects
/// speech boundaries. SenseVoiceSmall decodes an utterance again at its endpoint
/// so that provisional text never becomes part of a question by accident.
/// </summary>
internal sealed partial class Transcriber : IDisposable
{
    internal const int Rate = 16_000;
    internal static int ThreadCount => Math.Clamp(Environment.ProcessorCount / 3, 1, 4);
    // The loader and the model information page share this release manifest.
    internal static readonly (string Name, long Bytes, string Hash)
        Recognition = ("model.int8.onnx", 239233841, "C71F0CE00BEC95B07744E116345E33D8CBBE08CEF896382CF907BF4B51A2CD51"),
        Vocabulary = ("tokens.txt", 315894, "F449EB28DC567533D7FA59BE34E2ABCA8784F771850C78A47FB731A31429A1DC"),
        Detector = ("silero_vad.onnx", 643854, "9E2449E1087496D8D4CABA907F23E0BD3F78D91FA552479BB9C23AC09CBB1FD6"),
        Sherpa = ("sherpa-onnx-c-api.dll", 4590592, "EB94A15429DCB830374E0AE5C9E646F98985C67DD7EFF9E8B802439EC4EA9388"),
        Onnx = ("onnxruntime.dll", 17378304, "B9F6713C3602A4742680A7E6A77E3F9AC4A676AD9447BCE609E53EFCDA795D7E");
    private const int Window = 512;
    private const int PreRoll = 12 * Window;
    private const int FirstPreview = Rate * 13 / 10;
    private const int HardLimit = Rate * 27;
    private static readonly string DirectoryPath = Path.Combine(AppContext.BaseDirectory, "speech");
    private static readonly Lazy<IntPtr> Native = new(LoadNative);

    private readonly VoiceActivityDetector _vad;
    private readonly OfflineRecognizer _asr;
    private readonly float[] _frame = new float[Window];
    private readonly float[] _preview = new float[HardLimit + Window];
    private int _filled, _length, _nextPreview = FirstPreview;
    private float _recentPeak;
    private string _lastPreview = "";
    private bool _disposed;

    public event Action<string>? Partial;
    public event Action<string>? Final;

    public Transcriber()
    {
        // sherpa-onnx 1.13.5 marshals filenames as LPStr, but interprets them
        // as UTF-8. app.manifest sets the process code page when launching the
        // exe. A legacy host can otherwise silently return null model handles.
        if (DirectoryPath.Any(c => c > 127) && GetACP() != 65001)
            throw new InvalidOperationException("当前启动方式无法读取中文目录，请直接启动软件的 .exe 文件，或将完整文件夹移到英文路径。");

        // A bad ONNX file can stop execution inside native code. Catch incomplete
        // copies before calling the recognizer, and keep manual questions usable.
        var model = Verified(Recognition);
        var tokens = Verified(Vocabulary);
        var detector = Verified(Detector);
        _ = Native.Value;

        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Tokens = tokens;
        config.ModelConfig.SenseVoice.Model = model;
        config.ModelConfig.SenseVoice.Language = "auto";
        config.ModelConfig.SenseVoice.UseInverseTextNormalization = 1;
        config.ModelConfig.NumThreads = ThreadCount;
        var vad = new VadModelConfig();
        vad.SileroVad.Model = detector;
        vad.SileroVad.Threshold = 0.46f;
        vad.SileroVad.WindowSize = Window;
        vad.SileroVad.MinSpeechDuration = 0.18f;
        vad.SileroVad.MinSilenceDuration = 0.68f;
        vad.SileroVad.MaxSpeechDuration = 18;
        _vad = new VoiceActivityDetector(vad, 35);
        try { _asr = new OfflineRecognizer(config); }
        catch { _vad.Dispose(); throw; }
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetACP();

    private static string Verified((string Name, long Bytes, string Hash) file)
    {
        var (name, _, expected) = file;
        var path = Path.Combine(DirectoryPath, name);
        if (!File.Exists(path))
            throw new FileNotFoundException($"缺少语音识别文件 speech/{name}，请完整解压程序。", path);
        using var input = File.OpenRead(path);
        if (Convert.ToHexString(SHA256.HashData(input)) != expected)
            throw new InvalidDataException($"语音识别文件 speech/{name} 已损坏，请重新解压程序。");
        return path;
    }

    private static IntPtr LoadNative()
    {
        var path = Verified(Sherpa);
        Verified(Onnx);
        IntPtr module;
        try
        {
            module = NativeLibrary.Load(path, typeof(Transcriber).Assembly,
                DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            throw new InvalidOperationException("语音运行库加载失败，请在 64 位 Windows 上完整解压软件后重试。", ex);
        }
        NativeLibrary.SetDllImportResolver(typeof(OfflineRecognizer).Assembly,
            (name, _, _) => name == "sherpa-onnx-c-api" ? module : IntPtr.Zero);
        return module;
    }

    public void Push(short[] pcm)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (var sample in pcm)
        {
            _frame[_filled++] = sample / 32768f;
            if (_filled == Window) ConsumeFrame();
        }
    }

    private void ConsumeFrame(bool flushing = false)
    {
        _filled = 0;
        // A quiet remote speaker can fall below Silero's detection threshold.
        // A fast attack and gradual release keep the limited boost clip-free.
        _recentPeak *= 0.96f;
        float framePeak = 0;
        foreach (var sample in _frame) framePeak = Math.Max(framePeak, Math.Abs(sample));
        _recentPeak = Math.Max(_recentPeak, framePeak);
        if (_recentPeak is > 0 and < 0.18f)
        {
            float gain = Math.Min(5f, 0.18f / _recentPeak);
            for (int i = 0; i < Window; i++) _frame[i] *= gain;
        }
        _position += Window;
        if (framePeak >= 0.002f) _lastSignal = _position;
        _frame.CopyTo(_preview, _length);
        _length += Window;
        _vad.AcceptWaveform(_frame);
        if (_length >= HardLimit || PhraseAtLimit)
        {
            // Silero favors shorter pauses after 18 s. Bound the native ring
            // buffer even if the speaker never pauses or there is constant noise.
            _vad.Flush();
            EmitCompleted(force: true);
            CommitPhrase();
            Reset(preserveBoundary: true);
            return;
        }
        EmitCompleted();
        if (!_vad.IsSpeechDetected())
        {
            CheckPause(flushing);
            if (_length > PreRoll)
            {
                Array.Copy(_preview, _length - PreRoll, _preview, 0, PreRoll);
                _length = PreRoll;
            }
            return;
        }

        _segmentOnset ??= VoiceStart(_preview.AsSpan(0, _length), _position - _length);
        // Leaving the wait because the detector found speech is different
        // from clearing it during Final, Flush or Dispose.
        if (_waiting && !_stablePending && !flushing) SpeechResumed?.Invoke();
        SetWaiting(false);
        if (flushing || Partial == null || _length < _nextPreview) return;
        // Decoding a long sentence repeatedly must not hold the audio queue up.
        // Increase the interval on slower machines and as the sentence grows.
        long start = Stopwatch.GetTimestamp();
        string text = DecodePreview(_preview.AsSpan(0, _length));
        double delay = Math.Max(1.35, Stopwatch.GetElapsedTime(start).TotalSeconds * 4);
        _nextPreview = _length + (int)(Rate * Math.Min(30, delay));
        if (text.Length > 0) PublishPreview(text);
    }

    private void PublishPreview(string text)
    {
        var gap = text.Length == 0 ? null : GapFromPrevious(_segments > 0 ? _phraseOnset : _segmentOnset);
        if (text == _lastPreview && gap == DraftGapMs) return;
        _lastPreview = text;
        DraftGapMs = gap;
        Partial?.Invoke(text);
    }

    private void EmitCompleted(bool force = false)
    {
        while (!_vad.IsEmpty())
        {
            var segment = _vad.Front();
            int start = segment.Start;
            var audio = segment.Samples;
            _vad.Pop();
            if (Volatile.Read(ref _pauseSamples) >= 0)
            {
                CapturePhrase(start, audio, force);
                ClearPreview(keepText: true);
                continue;
            }
            string text = Decode(audio);
            if (text.Length > 0)
                PublishFinal(text, _segmentOnset ?? VoiceStart(audio, start), VoiceEnd(audio, (long)start + audio.Length), split: false);
            else if (_lastPreview.Length > 0) PublishPreview("");
            ClearPreview();
        }
    }

    [GeneratedRegex(@"<\|[^|<>]*\|>")]
    private static partial Regex Tags();

    private string Decode(ReadOnlySpan<float> samples)
    {
        if (samples.Length < Rate / 6) return "";
        var padded = new float[samples.Length + Rate / 7];
        samples.CopyTo(padded);
        using var stream = _asr.CreateStream();
        stream.AcceptWaveform(Rate, padded);
        _asr.Decode(stream);
        string text = Tags().Replace(stream.Result.Text, "").Trim();
        return text.Any(char.IsLetterOrDigit) ? text : "";
    }

    public void Flush()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_filled > 0)
        {
            Array.Clear(_frame, _filled, Window - _filled);
            ConsumeFrame(flushing: true);
        }
        _vad.Flush();
        EmitCompleted(force: true);
        CommitPhrase();
        Reset();
    }

    // Called only on the decoder thread. A lost block or a change in what
    // may be submitted is not a request to decode the unfinished sentence.
    internal void DiscardPendingSpeech()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        DiscardPhrase();
        _filled = 0;
        Array.Clear(_frame);
        ContinuesCut = false;
        Reset();
    }

    private void ClearPreview(bool keepText = false)
    {
        Array.Clear(_preview, 0, _length);
        _length = 0;
        _segmentOnset = null;
        _nextPreview = FirstPreview;
        if (!keepText) _lastPreview = "";
    }

    private void Reset(bool preserveBoundary = false)
    {
        _vad.Reset();
        // Automatic safety cuts rebase the VAD clock. A manual boundary instead
        // ends the chain, even when it is sent during an already silent interval.
        _previousVoiceEnd = preserveBoundary ? _previousVoiceEnd - _position : null;
        PreviousGapMs = DraftGapMs = FinalSilenceMs = null;
        _position = _lastSignal = 0;
        _recentPeak = 0;
        ClearPreview();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DiscardPhrase();
        _asr.Dispose();
        _vad.Dispose();
        Array.Clear(_preview);
        Array.Clear(_frame);
    }
}
