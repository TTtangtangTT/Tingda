using EchoDesk;

// Synthetic samples only. Vary consumer block size and feed audio faster than
// realtime so the preview and final offsets cannot come from a wall clock.
internal static class LateGapRegression
{
    internal static void Run(short[] example)
    {
        using var engine = new Transcriber(0);
        const int split = 2720 * 16;
        int first = Array.FindIndex(example, x => Math.Abs((int)x) >= 82);
        int stop = Array.FindLastIndex(example, x => Math.Abs((int)x) >= 82) + 1;
        var finals = new List<(int? Gap, string Text)>();
        var drafts = new List<(int? Gap, string Text)>();
        int position = 0, checks = 0, failures = 0;
        static string Content(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
        static bool Near(int? measured, int expected, int tolerance = 180) =>
            measured.HasValue && Math.Abs(measured.Value - expected) <= tolerance;
        void Log(string kind, int? gap, string text) =>
            Console.WriteLine($"  {position / 16,6} ms {kind} gap={gap?.ToString() ?? "null"} {text}");
        engine.Partial += s => { drafts.Add((engine.DraftGapMs, s)); Log("P", engine.DraftGapMs, s); };
        engine.Final += s => { finals.Add((engine.PreviousGapMs, s)); Log("F", engine.PreviousGapMs, s); };
        void Start(string description)
        {
            engine.Flush();
            position = 0;
            drafts.Clear();
            finals.Clear();
            Console.WriteLine(description);
        }
        void Expect(bool ok, string message)
        {
            checks++;
            if (ok) return;
            Console.WriteLine("  FAIL " + message);
            failures++;
        }
        void Feed(ReadOnlySpan<short> signal, int block = 320)
        {
            while (!signal.IsEmpty)
            {
                int size = Math.Min(signal.Length, block);
                position += size;
                engine.Push(signal[..size].ToArray());
                signal = signal[size..];
            }
        }
        void Silence(int ms) => Feed(new short[ms * 16], 641);
        void Prefix(int gap)
        {
            Feed(example.AsSpan(0, split), 447);
            Silence(gap);
            Expect(finals.Count == 1 && Content(finals[0].Text) == "请问数据库索引为什么", "prefix must already be final");
            Expect(finals.Count == 1 && finals[0].Gap == null && drafts.All(d => d.Gap == null), "first gap");
            drafts.Clear();
        }
        foreach (int gap in new[] { 7000, 9300, 12000 })
        {
            Start($"delayed continuation {gap} ms");
            Prefix(gap);
            Feed(example.AsSpan(split), 527);
            Silence(6600);
            Expect(finals.Count == 2 && Content(finals[1].Text) == "能提高查询速度", "suffix transcription");
            Expect(finals.Count == 2 && Near(finals[1].Gap, gap), "final gap");
            Expect(drafts.Count > 0 && drafts.All(d => Near(d.Gap, gap) && d.Gap == finals[^1].Gap), "preview gap stability");
            engine.Flush(); engine.Flush();
            Expect(finals.Count == 2 && engine.PreviousGapMs == null && engine.DraftGapMs == null, "repeated flush");
        }

        Start("two delayed resumptions; short internal pause in final question");
        Prefix(8100);
        Feed(example.AsSpan(split, stop - split), 509);
        Silence(11400);
        Expect(finals.Count == 2 && Near(finals[1].Gap, 8100), "first delayed boundary");
        drafts.Clear();
        int cut = 2100 * 16;
        Feed(example.AsSpan(first, cut - first), 255);
        Silence(1700);
        Feed(example.AsSpan(cut), 955);
        Silence(6600);
        Expect(finals.Count == 3 && Near(finals[2].Gap, 11400), "second delayed boundary");
        Expect(drafts.Count >= 2 && drafts.All(d => Near(d.Gap, 11400) && d.Gap == finals[^1].Gap), "internal pause cannot shift the gap");
        Expect(finals.Count == 3 && Content(finals[2].Text) == "请问数据库索引为什么能提高查询速度", "late question integrity");

        Start("pending separation during the new utterance");
        Feed(example.AsSpan(0, stop));
        Silence(1100);
        Feed(example.AsSpan(first));
        Silence(6600);
        Expect(finals.Count == 2 && finals[0].Gap == null && Near(finals[1].Gap, 1100), "independent pair gap");

        Start("manual reset after the prefix was already submitted");
        Prefix(7500);
        engine.Flush();
        Silence(1400);
        Feed(example.AsSpan(split));
        Silence(6600);
        Expect(finals.Count == 2 && finals[1].Gap == null && drafts.All(d => d.Gap == null), "manual flush must break continuity");

        Start("manual endpoint during the continuation");
        Prefix(12000);
        Feed(example.AsSpan(split, stop - split));
        engine.Flush(); engine.Flush();
        Expect(finals.Count == 2 && Near(finals[1].Gap, 12000), "manual endpoint keeps the current measurement");
        drafts.Clear();
        Silence(7200);
        Feed(example);
        Silence(6600);
        Expect(finals.Count == 3 && finals[2].Gap == null && drafts.All(d => d.Gap == null), "no link after manual endpoint");

        Start("silent stream");
        Silence(15000);
        engine.Flush();
        Expect(finals.Count == 0 && drafts.Count == 0, "silence emitted a boundary");
        Console.WriteLine($"Gap regression: {checks} checks, {failures} failures.");
        Environment.ExitCode = failures;
    }
}
