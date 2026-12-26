using System.Diagnostics;
using System.IO;
using System.Reflection;
using EchoDesk;
using NAudio.CoreAudioApi;
using NAudio.Wave;

// --identity-test uses a silent child, without initializing any playback device.
// --process-test separately uses three low pilot tones (-80.8 dBFS per tone, 8–16 Hz, 200 ms fades).
internal static class ProcessProbe
{
    public static void Execute(string mode)
    {
        if (mode == "--silent-child")
        {
            Console.WriteLine("ready");
            Console.In.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25)).GetAwaiter().GetResult();
            return;
        }
        if (mode == "--identity-test") { VerifyIdentity(); return; }
        if (mode != "--process-test")
        {
            using var child = mode == "--target" ? Spawn("--descendant") : null;
            using var output = new WasapiOut(AudioClientShareMode.Shared, true, 50);
            output.Init(new Pilot(mode == "--target" ? 12 : mode == "--control" ? 8 : 16).ToWaveProvider());
            Console.WriteLine("ready");
            if (Console.In.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult() != "start") return;
            child?.StandardInput.WriteLine("start");
            output.Play();
            Console.WriteLine("playing");
            Thread.Sleep(2600);
            output.Stop();
            if (child != null && (!child.WaitForExit(5000) || child.ExitCode != 0))
                throw new Exception("Child player stopped unexpectedly");
            return;
        }
        Console.WriteLine($"Process loopback supported={ProcessAudio.Supported}");
        using var tree = new Probe();
        using var single = new Probe();
        try { tree.Audio.Start(0, 1); throw new Exception("Unexpected support for zero PID"); }
        catch (ArgumentOutOfRangeException) { }
        using var target = Spawn("--target");
        using var sibling = Spawn("--control");
        tree.Audio.Start(target.Id, target.StartTime.ToFileTimeUtc());
        single.Audio.Start(sibling.Id, sibling.StartTime.ToFileTimeUtc());
        Thread.Sleep(200);
        target.StandardInput.WriteLine("start");
        sibling.StandardInput.WriteLine("start");
        Expect(target, "playing");
        Expect(sibling, "playing");
        if (!target.WaitForExit(8500) || !sibling.WaitForExit(3500) || target.ExitCode != 0 || sibling.ExitCode != 0)
            throw new Exception("Silent player test failed");
        tree.Verify(true);
        single.Verify(false);
        // Reuse after automatic shutdown and exercise ordinary manual stops on a fresh child.
        using var quiet = Spawn("--silent-child");
        for (int i = 0; i < 3; i++)
        {
            tree.Audio.Start(quiet.Id, quiet.StartTime.ToFileTimeUtc());
            Thread.Sleep(70);
            tree.Audio.Stop();
            tree.Audio.Stop();
        }
        quiet.StandardInput.Close();
        if (!quiet.WaitForExit(3000)) throw new Exception("Quiet child did not exit");
        if (tree.Faults.Count != 1) throw new Exception("Redundant termination events");
        Console.WriteLine("Process-tree isolation, automatic shutdown, repeated activation, and manual stops passed.");
    }

    private static void VerifyIdentity()
    {
        using var child = Spawn("--silent-child");
        using var audio = new ProcessAudio();
        using var received = new ManualResetEventSlim();
        using var exited = new ManualResetEventSlim();
        int faults = 0, frames = 0, peak = 0;
        string reason = "";
        audio.Samples += b =>
        {
            frames++;
            peak = Math.Max(peak, b.Max(x => Math.Abs((int)x)));
            received.Set();
        };
        audio.Faulted += e => { reason = e; faults++; exited.Set(); };
        long created = child.StartTime.ToFileTimeUtc();
        try
        {
            try { audio.Start(child.Id, 0); throw new Exception("Zero startup time accepted"); }
            catch (ArgumentOutOfRangeException) { }
            try { audio.Start(child.Id, created + 1); throw new Exception("Incorrect UTC FILETIME accepted"); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("实例已变化")) { }
            if (frames != 0 || faults != 0) throw new Exception("Rejected source produced callbacks");
            audio.Start(child.Id, created);
            if (!received.Wait(3000)) throw new Exception("No frames from the verified silent child");
            audio.Stop();
            audio.Stop();
            if (faults != 0) throw new Exception("Manual stop unexpectedly raised a fault");
            audio.Start(child.Id, created);
            child.StandardInput.Close();
            if (!child.WaitForExit(3000) || child.ExitCode != 0 || !exited.Wait(3000))
                throw new Exception("Missing process exit notification");
            audio.Stop();
            if (faults != 1 || !reason.Contains("退出") || peak != 0)
                throw new Exception($"Faults={faults}, reason={reason}, peak={peak}");
            Console.WriteLine($"PASS: bad FILETIME rejected, exact match accepted, silent frames={frames}, peak={peak}, exit faults={faults}.");
        }
        finally
        {
            audio.Stop();
            if (!child.HasExited) { child.StandardInput.Close(); child.WaitForExit(3000); }
        }
    }

    private static Process Spawn(string mode)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
        };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        info.ArgumentList.Add(mode);
        var process = Process.Start(info)!;
        Expect(process, "ready");
        return process;
    }

    private static void Expect(Process process, string expected)
    {
        string? status = process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
        if (status != expected) throw new Exception($"Expected {expected}, got {status}.");
    }

    private sealed class Pilot(int frequency) : ISampleProvider
    {
        private int frame;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        public int Read(float[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i += 2, frame++)
            {
                double t = frame / 48000.0;
                double envelope = Math.Clamp(Math.Min(t, 2.1 - t) * 5, 0, 1);
                float x = (float)(3.0 / 32768 * envelope * Math.Sin(2 * Math.PI * frequency * t));
                buffer[offset + i] = buffer[offset + i + 1] = x;
            }
            return count;
        }
    }

    private sealed class Probe : IDisposable
    {
        public readonly ProcessAudio Audio = new();
        public readonly List<string> Faults = new();
        private readonly List<short> data = new();
        private readonly ManualResetEventSlim stopped = new();

        public Probe()
        {
            Audio.Faulted += e => { Faults.Add(e); stopped.Set(); };
            Audio.Samples += data.AddRange;
        }

        public void Verify(bool tree)
        {
            if (!stopped.Wait(2000)) throw new Exception("No automatic exit notification");
            Audio.Stop();
            if (Faults.Count != 1 || !Faults[0].Contains("退出")) throw new Exception(string.Join(", ", Faults));
            if (data.Count < 28000) throw new Exception("Audio stream ended early");
            double Strength(int hz)
            {
                const int n = 16000;
                double x = 0, y = 0;
                for (int i = 0; i < n; i++)
                {
                    double phase = 2 * Math.PI * hz * i / n;
                    x += data[i + 12000] * Math.Cos(phase);
                    y += data[i + 12000] * Math.Sin(phase);
                }
                return 2 * Math.Sqrt(x * x + y * y) / n;
            }
            double target = Strength(12), child = Strength(16), other = Strength(8);
            Console.WriteLine($"tree={tree} seconds={data.Count / 16000d:F2} target={target:F3}, child={child:F3}, control={other:F3}, faults={Faults.Count}");
            if (tree ? target < 0.7 || child < 0.7 || other > 0.2 : target > 0.2 || child > 0.2 || other < 0.7)
                throw new Exception("Failed process isolation or no pilot signal");
        }

        public void Dispose() { Audio.Dispose(); stopped.Dispose(); }
    }
}
