using EchoDesk;
using System.Diagnostics;

// Run offline with --pause-test. This fixture modifies only the silent gaps of the built-in example in memory.
internal static class PauseRegression
{
    private static string Content(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());

    internal static void Run(short[] example, bool stress)
    {
        const string expected = "请问数据库索引为什么能提高查询速度";
        var watch = Stopwatch.StartNew();
        using var engine = new Transcriber(0);
        var finals = new List<(int Time, string Text)>();
        var gaps = new List<int?>();
        var drafts = new List<string>();
        var waits = new List<bool>();
        var stable = new List<(int Time,string Text,int? Gap,bool Cut)>();
        var finalInfo = new List<(int? Age,bool Cut)>();
        int resumed = 0;
        int voiceEnd = Array.FindLastIndex(example, x => Math.Abs((int)x) >= 82) + 1;
        int position = 0, failures = 0, checks = 0;
        int now() => position / 16;
        void Log(string value) => Console.WriteLine($"  {now(),6} ms {value}");
        engine.Partial += text => { drafts.Add(text); Log("P " + text); };
        engine.StablePhrase += (text,gap,cut) =>
        {
            stable.Add((now(),text,gap,cut));
            Log($"stable cut={cut} {text}");
            Expect(waits.LastOrDefault() && drafts.LastOrDefault()==text && engine.DraftGapMs==gap,
                "stable phrase must follow the matching preview and wait transition");
        };
        engine.SpeechResumed += () => { resumed++; Log("speech resumed"); };
        engine.Final += text =>
        {
            finals.Add((now(), text));
            gaps.Add(engine.PreviousGapMs);
            finalInfo.Add((engine.FinalSilenceMs,engine.ContinuesCut));
            Log($"F gap={engine.PreviousGapMs?.ToString() ?? "null"} age={engine.FinalSilenceMs} {text}");
        };
        engine.WaitingChanged += b =>
        {
            waits.Add(b);
            string delay = b && drafts.Count > 0 ? $", adaptive delay={PhraseTiming.WaitMs(drafts[^1])} ms" : "";
            Log("waiting=" + b + delay);
        };
        void Start(string name, int ms = 0)
        {
            engine.Flush();
            position = 0; finals.Clear(); drafts.Clear(); waits.Clear(); gaps.Clear();
            stable.Clear(); finalInfo.Clear(); resumed=0;
            engine.SetPause(ms);
            Console.WriteLine($"{name} ({(ms == 0 ? "adaptive" : $"threshold {ms} ms")})");
        }
        void Feed(ReadOnlySpan<short> pcm, int size = 320)
        {
            while (!pcm.IsEmpty)
            {
                int n = Math.Min(size, pcm.Length);
                position += n;
                engine.Push(pcm[..n].ToArray());
                pcm = pcm[n..];
            }
        }
        void Silence(int ms) => Feed(new short[16 * ms]);
        void Expect(bool ok, string name)
        {
            checks++;
            if (!ok) { failures++; Console.WriteLine("  FAIL: " + name); }
        }
        bool Complete() => finals.Count == 1 && Content(finals[0].Text) == expected;
        void Gap(int splitMs, int gapMs, int delay)
        {
            Start($"split {splitMs}, inserted silence {gapMs}", delay);
            int index = splitMs * 16;
            Feed(example.AsSpan(0, index), 517);
            Silence(gapMs);
            Expect(finals.Count == 0 && drafts.Count > 0 && waits.SequenceEqual([true]), "premature submission or missing retained prefix");
            Expect(stable.Count==1 && resumed==0, "stable prefix exactly once, independent of draft count or pause duration");
            int atPause = drafts.Count - 1;
            Feed(example.AsSpan(index), 307);
            Expect(finals.Count == 0, "submitted while user resumed or before deadline");
            int finalDelay = delay == 0 ? PhraseTiming.WaitMs(expected + "？") : delay;
            Silence(finalDelay + 150);
            Expect(Complete(), "expected one complete demo question without duplicates");
            Expect(waits.SequenceEqual([true, false, true, false]), "pending/resume lifecycle");
            Expect(resumed==1 && stable.Count==2 && finals.Count==1 && stable[1].Text==finals[0].Text &&
                stable[1].Gap==gaps[0] && !stable[1].Cut && stable[1].Time<finals[0].Time,
                "a real continuation replaces the prefix with one stable full question before final");
            Expect(finalInfo.Count==1 && finalInfo[0].Age is int age &&
                Math.Abs(age-(finals[0].Time-gapMs-voiceEnd/16))<150,"last-voice age follows samples, not processing time");
            Expect(finals.Count == 1 && finals[0].Time - 4250 - gapMs >= finalDelay - 100 &&
                finals[0].Time - 4250 - gapMs <= finalDelay + 450, "pause counted more than once");
            Expect(atPause >= 0 && drafts.Skip(atPause).All(s => Content(s).Contains("请问")), "draft lost the first part");
            Expect(!drafts.Any(s => Content(s).Contains("为什什么")), "preview repeated the interrupted syllable");
            int count = finals.Count;
            engine.Flush(); engine.Flush();
            Expect(finals.Count == count, "Flush repeated a completed phrase");
        }

        Expect(Transcriber.JoinText("How do you improve?", "the performance?") == "How do you improve the performance?", "English space");
        Expect(Transcriber.JoinText("请问数据库索引为什么？", "能提高查询速度？") == "请问数据库索引为什么能提高查询速度？", "Chinese punctuation");
        string dense = new string('数', 679) + "𠀋" + new string('字', 500) + "。" + new string('问', 350);
        var parts = Transcriber.SplitLongText(dense).ToArray();
        Expect(parts.Length == 3 && string.Concat(parts) == dense && parts[1].EndsWith('。') &&
            parts.All(p => p.Length is > 0 and <= 680 && !char.IsHighSurrogate(p[^1])), "bounded lossless long input");
        if (!stress)
        {
            Gap(2000, 2000, 0);
            Gap(1500, 3950, 0);
            Gap(2720, 2200, 0);
            Gap(2200, 3500, 0);
            Gap(3150, 1950, 0);
            Gap(2400, 2440, 0);
            Gap(710, 3400, 0);

            Gap(1500, 1300, 2500);
            Gap(2000, 2000, 2500);
            Gap(2720, 2200, 2500);
            Gap(3150, 1950, 2500);
            Gap(2400, 2440, 2500);
            Gap(2100, 1100, 1200);
            Gap(2200, 3500, 4000);
            Gap(2400, 5500, 6000);

            Start("two long-separated questions");
            Feed(example); Silence(3000); Feed(example); Silence(3000);
            Expect(finals.Count == 2 && finals.All(p => Content(p.Text) == expected), "independent questions");
            Expect(stable.Count==2 && resumed==0 && stable[0].Gap==null && stable[1].Gap==gaps[1] &&
                stable[1].Gap>2000,"independent repeats each signal readiness with their own real gap");

            Start("explicit repeat with short gap");
            Feed(example); Silence(630); Feed(example); Silence(3000);
            Expect(finals.Count == 2 && finals.All(p => Content(p.Text) == expected), "explicit second question");

            Start("two pauses inside one question");
            Feed(example.AsSpan(0, 1540 * 16)); Silence(1600);
            Feed(example.AsSpan(1540 * 16, 1330 * 16)); Silence(1750);
            Feed(example.AsSpan(2870 * 16)); Silence(2600);
            Expect(Complete(), "multiple pauses should retain all parts");
            Expect(stable.Count==3 && resumed==2,"intermediate clauses each signal once");

            Start("low-level speech with a pause");
            var quiet = example.Select(x => (short)(x * .025)).ToArray();
            Feed(quiet.AsSpan(0, 2100 * 16)); Silence(2450);
            Expect(finals.Count == 0 && waits.SequenceEqual([true]), "quiet prefix was not retained");
            Feed(quiet.AsSpan(2100 * 16)); Silence(3600);
            Expect(Complete(), "quiet resumed speech");

            Start("manual break while waiting");
            Feed(example.AsSpan(0, 2720 * 16)); Silence(1400);
            Expect(finals.Count == 0 && waits.SequenceEqual([true]), "no automatic answer during pause");
            engine.Flush(); engine.Flush();
            Expect(finals.Count == 1 && finals[0].Text.Contains("数据库") && waits.SequenceEqual([true,false]), "Ctrl+J in silence");
            Expect(stable.Count==1 && resumed==0,"flushing a waiting question does not mean the speaker resumed");
            Start("manual break before any VAD endpoint");
            Feed(example.AsSpan(0,voiceEnd),311);
            engine.Flush(); engine.Flush();
            Expect(finals.Count==1 && stable.Count==0 && resumed==0,"manual flush must not launch a speculative request");
            Start("stop during continuation");
            Feed(example.AsSpan(0, 2000 * 16)); Silence(1800);
            Feed(example.AsSpan(2000 * 16, 2290 * 16), 781);
            engine.Flush(); engine.Flush();
            Expect(Complete() && waits.SequenceEqual([true,false]), "forced final while resumed");
            Start("raise delay during pause", 1200);
            Feed(example); Task.Run(() => engine.SetPause(6000)).GetAwaiter().GetResult();
            Silence(2600);
            Expect(finals.Count == 0 && waits.SequenceEqual([true]), "longer delay not applied");
            Task.Run(() => engine.SetPause(1200)).GetAwaiter().GetResult();
            Silence(100);
            Expect(Complete() && waits.SequenceEqual([true,false]), "shorter delay not applied");

            Start("silence / repeated manual endpoints");
            Silence(8800); engine.Flush(); engine.Flush();
            Expect(finals.Count == 0 && drafts.Count == 0 && waits.Count == 0, "silent hallucination");
        }
        else
        {
            Start("long multi-part speech", 2500);
            for (int i = 0; i < 17; ++i)
            {
                Feed(example.AsSpan(1060 * 16, 2400 * 16)); Silence(1500);
            }
            engine.Flush(); engine.Flush();
            Expect(finals.Count >= 2 && finals[0].Time <= 54500 && finals.All(s => s.Text.Length is > 0 and <= 680), "multi-part hard limit");
            Expect(gaps.Count >= 2 && gaps[0] == null && gaps[1] is >= 1200 and <= 1800, "54s safety boundary retains the real pause");
            Start("long continuous speech");
            for (int i = 0; i < 15; ++i) Feed(example.AsSpan(1060 * 16, 2400 * 16));
            Expect(stable.Count==0 && resumed==0,"continuous previews and the forced cut are not waiting endpoints");
            Silence(6700);
            engine.Flush(); engine.Flush();
            Expect(finals.Count >= 2 && finals[0].Time <= 27500, "continuous hard limit");
            Expect(gaps.Count >= 2 && gaps[0] == null && gaps[1] is >= 0 and <= 200, "27s safety cut does not invent silence");
            Expect(stable.Count==1 && stable[0].Cut && finalInfo[^1].Cut && stable[0].Gap==gaps[^1] &&
                stable[0].Text==finals[^1].Text,"stable hint preserves the safety-cut marker of its final");
            Start("recovery after long speech");
            Feed(example); Silence(3000);
            Expect(Complete(), "recovery after forced cut");
        }
        Start("dispose pending phrase");
        Feed(example); Silence(300);
        Expect(finals.Count == 0 && waits.SequenceEqual([true]), "expected pending phrase before disposal");
        int last = drafts.Count;
        engine.Dispose(); engine.Dispose();
        Expect(finals.Count == 0 && drafts.Count == last && waits.SequenceEqual([true,false]), "Dispose published remaining content");
        Expect(stable.Count==1 && resumed==0,"dispose is not a resumption");
        if (!stress)
        {
            using var native = new Transcriber();
            var nativeFinals = new List<string>();
            int transitions = 0;
            native.Final += nativeFinals.Add;
            native.WaitingChanged += _ => transitions++;
            native.Push(example); native.Flush(); native.Flush();
            Expect(nativeFinals.Count == 1 && Content(nativeFinals[0]) == expected, "original native demo");
            nativeFinals.Clear();
            native.Push(example[..(2000 * 16)]);
            native.Push(new short[2000 * 16]);
            native.Push(example[(2000 * 16)..]);
            native.Flush();
            Expect(nativeFinals.Count == 2 && transitions == 0, "native constructor no longer emits two independent VAD segments");
            Console.WriteLine($"Native segment mode with a 2s pause: {string.Join(" / ", nativeFinals)}");
        }
        Console.WriteLine($"Pause regression: {checks} checks, {failures} failures, {watch.Elapsed.TotalSeconds:F2}s elapsed.");
        Environment.ExitCode = failures;
    }
}
