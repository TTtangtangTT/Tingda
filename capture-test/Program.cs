using System.Buffers.Binary;
using EchoDesk;
using NAudio.CoreAudioApi;
using NAudio.Wave;

static void Check(bool result, string message)
{
    if (!result) throw new Exception(message);
}

if (args.Length == 1 && args[0] is "--process-test" or "--target" or "--descendant" or "--control" or "--identity-test" or "--silent-child")
{
    ProcessProbe.Execute(args[0]);
    return;
}

if (args.Contains("--self-silence"))
{
    using var source = new ProcessAudio();
    int frames = 0, nonzero = 0, peak = 0;
    var errors = new List<string>();
    source.Faulted += errors.Add;
    source.Samples += b => { frames++; if (b.Any(x => x != 0)) nonzero++; peak = Math.Max(peak, b.Max(x => Math.Abs((int)x))); };
    using var self = System.Diagnostics.Process.GetCurrentProcess();
    source.Start(self.Id, self.StartTime.ToFileTimeUtc());
    Thread.Sleep(800);
    source.Stop();
    Console.WriteLine($"silent application frames={frames} nonzero={nonzero} peak={peak}, faults={string.Join(", ", errors)}");
    Check(errors.Count == 0 && peak <= 1 && frames > 20, "Unexpected signal or activation error");
    return;
}

if (args.Contains("--list"))
{
    var endpoints = AudioCapture.ListDevices();
    Console.WriteLine($"Active render endpoints={endpoints.Count}, default endpoints={endpoints.Count(x => x.IsDefault)}");
    Check(endpoints.All(x => !string.IsNullOrWhiteSpace(x.Id) && !string.IsNullOrWhiteSpace(x.Name)), "Missing device data");
    Check(endpoints.Count(x => x.IsDefault) <= 1, "Too many default devices");
    using var enumerator = new MMDeviceEnumerator();
    foreach (var item in endpoints)
    {
        using var endpoint = enumerator.GetDevice(item.Id);
        Check(endpoint.DataFlow == DataFlow.Render, "Unexpected non-render device");
        using var client = endpoint.AudioClient;
        var mix = client.MixFormat;
        _ = new LoopbackPcm(mix, _ => { });
        Console.WriteLine($"Default={item.IsDefault} {mix.SampleRate}Hz {mix.BitsPerSample}bit {mix.Channels}ch {mix.Encoding} accepted");
    }
    using var broken = new AudioCapture();
    for (int i = 0; i < 2; i++)
    {
        try { broken.Start("not-a-real-endpoint"); throw new Exception("Invalid endpoint unexpectedly enabled"); }
        catch (InvalidOperationException e) when (e.InnerException != null) { }
    }
    Console.WriteLine("Endpoint checks and repeated invalid-device startup checks passed.");
    return;
}

static short[] Feed(int sampleRate, int bits, int channels, bool floating, int frequency,
    bool fragment = true, bool opposite = false, bool extended = false, bool injectNonFinite = false)
{
    WaveFormat format = extended ? new WaveFormatExtensible(sampleRate, bits, channels) : floating ?
        WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels) : new WaveFormat(sampleRate, bits, channels);
    var result = new List<short[]>();
    var pipe = new LoopbackPcm(format, b => { Check(b.Length == 320, "Wrong frame length"); result.Add(b); });
    int bps = bits / 8;
    var packet = new byte[sampleRate * format.BlockAlign];
    for (int i = 0; i < sampleRate; i++)
    {
        double y = 0.6 * Math.Sin(2 * Math.PI * frequency * i / sampleRate);
        for (int ch = 0; ch < channels; ch++)
        {
            double x = opposite && (ch % 2 == 1) ? -y : y;
            var data = packet.AsSpan((i * channels + ch) * bps, bps);
            if (floating) BinaryPrimitives.WriteSingleLittleEndian(data,
                injectNonFinite && i == 100 ? float.NaN : (float)x);
            else if (bits == 8) data[0] = (byte)Math.Round(128 + 128 * x);
            else
            {
                int z = (int)Math.Round(x * (1L << (bits - 1)));
                for (int k = 0; k < bps; k++) data[k] = (byte)(z >> (8 * k));
            }
        }
    }
    var rand = new Random(1);
    for (int start = 0; start < sampleRate;)
    {
        int n = Math.Min(fragment ? rand.Next(1, sampleRate / 24) : sampleRate, sampleRate - start);
        pipe.Push(packet.AsSpan(start * format.BlockAlign, n * format.BlockAlign));
        pipe.PadIdle(TimeSpan.FromMilliseconds(25));
        start += n;
    }
    int original = result.Count;
    Check(original is 49 or 50, $"Initial duration: {original} blocks");
    for (int ms = 0; ms <= 1250; ms += 10) pipe.PadIdle(TimeSpan.FromMilliseconds(ms));
    Check(result.Count is >= 108 and <= 110, $"Padded duration: {result.Count} blocks");
    Check(result.Skip(52).All(b => b.All(x => x == 0)), "Nonzero after tail");
    Check(result.Distinct().Count() == result.Count, "Shared mutable output blocks");
    int beforeSleep = result.Count;
    pipe.PadIdle(TimeSpan.FromHours(2));
    Check(result.Count - beforeSleep is 49 or 50 or 51, "Excessive backlog");
    pipe.Push(packet);
    Check(result.Count - beforeSleep is >= 99 and <= 101, "No recovery from gaps");
    return result.SelectMany(x => x).Take(16000).ToArray();
}

static double Rms(short[] data) => Math.Sqrt(data.Skip(1600).Take(12800).Average(x => (double)x * x)) / 32768;
static double Hertz(short[] data) => Enumerable.Range(1601, 12800).Count(i => data[i-1] <= 0 && data[i] > 0) / 0.8;

foreach (var (hz, bits, channels, fp, ext) in new (int, int, int, bool, bool)[] {
    (8000, 8, 1, false, false), (11025, 16, 1, false, false), (16000, 16, 1, false, false),
    (22050, 16, 2, false, false), (32000, 24, 2, false, false), (44100, 32, 2, true, false),
    (48000, 32, 2, true, true), (48000, 32, 2, false, false), (48000, 24, 6, false, true),
    (96000, 32, 2, true, false), (192000, 32, 2, true, false), (384000, 32, 2, true, false) })
{
    short[] data = Feed(hz, bits, channels, fp, 1000, true, false, ext, fp);
    double rms = Rms(data), freq = Hertz(data);
    Console.WriteLine($"{hz,6}Hz {bits,2}bit {(fp?"float":"PCM  ")} {channels}ch rms={rms:F5} freq={freq:F1}");
    Check(Math.Abs(rms - .424264) < .015 && Math.Abs(freq - 1000) <= 2, "Frequency or gain drift");
    var whole = Feed(hz, bits, channels, fp, 1000, false, false, ext, fp);
    Check(data.Zip(whole, (x,y) => Math.Abs(x-y)).Max() <= 2, "Packet boundary drift");
}
var cancel = Feed(48000, 32, 2, true, 1000, opposite:true);
Check(cancel.All(x => x == 0), "Stereo channels not mixed");
foreach(int hz in new[] { 44100, 48000, 96000, 192000, 384000 })
{
    double rejected = Rms(Feed(hz, 32, 2, true, 12000));
    Console.WriteLine($"{hz}Hz 12kHz aliased rms={rejected:F6}");
    Check(rejected < .020, "Excessive aliasing");
}
using (var ac = new AudioCapture())
{
    ac.Stop(); ac.Stop(); ac.Dispose(); ac.Dispose();
    try { ac.Start("invalid"); throw new Exception("Disposed object allowed Start"); }
    catch (ObjectDisposedException) { }
}
Console.WriteLine("All synthetic audio checks passed.");
