using System.Diagnostics;
using System.Runtime.InteropServices;
using EchoDesk;

static short[] ReadWave(string name)
{
    using var stream = File.OpenRead(name + ".wav");
    using var bytes = new BinaryReader(stream);
    if (bytes.ReadUInt32() != 0x46464952) throw new Exception("Not RIFF");
    stream.Position = 12;
    while (stream.Position < stream.Length)
    {
        int chunk = bytes.ReadInt32();
        int size = bytes.ReadInt32();
        long next = stream.Position + size + (size & 1);
        if (chunk == 0x20746D66 && (bytes.ReadInt16() != 1 || bytes.ReadInt16() != 1 || bytes.ReadInt32() != 16000))
            throw new Exception("Unexpected WAV format");
        if (chunk == 0x61746164) return MemoryMarshal.Cast<byte,short>(bytes.ReadBytes(size)).ToArray();
        stream.Position = next;
    }
    throw new Exception("No data");
}

var sw = Stopwatch.StartNew();
Console.WriteLine(RuntimeInformation.FrameworkDescription);
if (args is ["--gap-test"])
{
    LateGapRegression.Run(ReadWave(Path.Combine(AppContext.BaseDirectory, "Example")));
    return;
}
if (args is ["--pause-test"] or ["--pause-stress"])
{
    PauseRegression.Run(ReadWave(Path.Combine(AppContext.BaseDirectory, "Example")), args[0] == "--pause-stress");
    return;
}
if (args.Length > 0 && args[0] == "--invalid")
{
    try
    {
        using var invalid = new Transcriber();
        Environment.ExitCode = 1;
    }
    catch (Exception ex) when (ex is InvalidDataException or FileNotFoundException or InvalidOperationException)
    {
        Console.WriteLine($"Rejected: {ex.Message}");
    }
    return;
}
using var asr = new Transcriber();
Console.WriteLine($"load {sw.ElapsedMilliseconds} ms");
var segment = new List<string>();
int partials = 0, offset = 0;
double maxChunk = 0;
long click = 0;
double duration = 0;
int failures = 0;
asr.Partial += s => { ++partials; Console.WriteLine($"P {offset / 16000.0:F2} s  {Stopwatch.GetElapsedTime(click).TotalMilliseconds:F0} ms  {s}"); };
asr.Final += s =>
{
    segment.Add(s);
    Console.WriteLine($"F {offset / 16000.0:F2} s  {Stopwatch.GetElapsedTime(click).TotalMilliseconds:F0} ms  {s}");
};
void Feed(short[] samples, int block = 320)
{
    for (int i = 0; i < samples.Length; i += block)
    {
        var chunk = samples[i..Math.Min(samples.Length, i + block)];
        offset += chunk.Length;
        click = Stopwatch.GetTimestamp();
        asr.Push(chunk);
        maxChunk = Math.Max(maxChunk, Stopwatch.GetElapsedTime(click).TotalMilliseconds);
    }
}

void Check(string name, Func<string,bool> verify, short[] pcm, int pad = 18000, int block = 320)
{
    offset = 0; maxChunk = 0; partials = 0; segment.Clear();
    Console.WriteLine($"\n{name}");
    sw.Restart();
    Feed(pcm, block);
    if (pad > 0) Feed(new short[pad], block);
    int before = segment.Count;
    click = Stopwatch.GetTimestamp();
    asr.Flush();
    asr.Flush();
    duration += sw.Elapsed.TotalSeconds;
    bool ok = verify(string.Join("", segment)) && (pad == 0 || segment.Count == before);
    if (!ok) ++failures;
    Console.WriteLine($"{(ok ? "OK" : "FAIL")}  audio {offset / 16000.0:F2}s  processing {sw.ElapsedMilliseconds}ms  longest block {maxChunk:F1}ms  previews {partials}  results {segment.Count}");
}
var voice = ReadWave("voice");
var tech = ReadWave("tech");
var random = new Random(13);
if (args.Length > 0 && args[0] == "--cycles")
{
    asr.Dispose();
    for (int i = 1; i <= 10; i++)
    {
        long t = Stopwatch.GetTimestamp();
        int n = 0;
        using (var session = new Transcriber())
        {
            session.Final += s => { if (s.Contains("研究方向")) n++; };
            session.Push(voice);
            session.Flush();
        }
        if (n != 1) ++failures;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var proc = Process.GetCurrentProcess();
        Console.WriteLine($"Session {i}, {n}/1  duration {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F1}ms  working set {proc.WorkingSet64 / 1024 / 1024} MiB, private {proc.PrivateMemorySize64 / 1024 / 1024} MiB");
    }
    Environment.ExitCode = failures;
    return;
}
if (args.Length > 0 && args[0] == "--stress")
{
    var trimmed = voice[1600..^13000];
    var endless = Enumerable.Repeat(trimmed, 13).SelectMany(samples => samples).ToArray();
    Check("very long question", s => s.Contains("研究方向") && segment.Count >= 2, endless, 24000, 780);
    Check("recover after long speech", s => s.Contains("数据库") && segment.Count == 1, tech);
    asr.Dispose();
    asr.Dispose();
    try { asr.Push([1]); ++failures; } catch (ObjectDisposedException) {}
    for (int i = 1; i <= 3; i++)
    {
        using var session = new Transcriber();
        int n = 0;
        session.Final += s => { if (s.Contains("研究方向")) n++; };
        for (int m = 0; m < 5; ++m)
        {
            session.Push(voice);
            session.Flush();
            session.Flush();
        }
        if (n != 5) ++failures;
        Console.WriteLine($"Session {i}, {n}/5  working set {Environment.WorkingSet / 1024 / 1024} MiB");
    }
    Environment.ExitCode = failures;
    return;
}
if(args.Length > 0)
{
    foreach(var f in args) Check(f,s=>s.Length>0, ReadWave(f));
    Environment.ExitCode = failures;
    return;
}
Check("silence", s => s.Length == 0 && partials == 0, new short[160000]);
Check("white noise", s => s.Length == 0 && partials == 0, Enumerable.Range(0,160000).Select(_ => (short)random.Next(-3200,3201)).ToArray());
Check("tone", s => s.Length == 0 && partials == 0, Enumerable.Range(0,160000).Select(i => (short)(9000*Math.Sin(2*Math.PI*900*i/16000))).ToArray());
Check("voice", s => s.Contains("研究方向") && partials > 0 && segment.Count == 1, voice);
Check("tech", s => s.Contains("数据库") && s.Contains("排查") && segment.Count == 1, tech);
Check("manual endpoint", s => s.Contains("数据库") && s.Contains("排查") && segment.Count == 1, tech[..^8200], 0, 497);
Check("short follow-up", s => s.Contains("为什么") && segment.Count == 1, ReadWave("short"));
Check("english", s => s.Contains("performance", StringComparison.OrdinalIgnoreCase) && segment.Count == 1, ReadWave("english"));
Check("long sentence", s => s.Contains("变量") && s.Contains("验证"), ReadWave("long"));
Check("two questions", s => s.Contains("研究方向") && s.Contains("数据库") && segment.Count == 2, [..voice, ..new short[16000], ..tech], 20000, 601);
Check("quiet voice", s => s.Contains("请问") && s.Contains("研究方向") && segment.Count == 1, voice.Select(x => (short)(x * .05)).ToArray());
Check("very quiet voice", s => s.Contains("研究方向") && segment.Count == 1, voice.Select(x => (short)(x * .012)).ToArray());
Check("noisy speech", s => s.Contains("研究方向") && segment.Count == 1, voice.Select(x => (short)(x + random.Next(-300,301))).ToArray());
Check("demo",s=>s.Length>0,ReadWave("../Desk/Example"));
Console.WriteLine($"Total decoding {duration:F2} s, failures {failures}");
Environment.ExitCode = failures;
