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
        var stable = new List<(int? Gap, string Text)>();
        int position = 0, checks = 0, failures = 0;
        static string Content(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
        static bool Near(int? measured, int expected, int tolerance = 180) =>
            measured.HasValue && Math.Abs(measured.Value - expected) <= tolerance;
        void Log(string kind, int? gap, string text) =>
            Console.WriteLine($"  {position / 16,6} ms {kind} gap={gap?.ToString() ?? "null"} {text}");
        engine.Partial += s => { drafts.Add((engine.DraftGapMs, s)); Log("P", engine.DraftGapMs, s); };
        engine.StablePhrase += (text, gap, cut) =>
        {
            stable.Add((gap,text));
            Expect(!cut && drafts.Count>0 && drafts[^1]==(gap,text), "stable text matches the most recent draft and old acoustic clock");
        };
        engine.Final += s => { finals.Add((engine.PreviousGapMs, s)); Log("F", engine.PreviousGapMs, s); };
        void Start(string description)
        {
            engine.Flush();
            position = 0;
            drafts.Clear();
            finals.Clear();
            stable.Clear();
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
            Expect(stable.Count==2 && stable.SequenceEqual(finals), "late resumption and its original question keep distinct stable endpoints");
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
        Expect(stable.Count==2 && stable.SequenceEqual(finals), "late separation derives a fresh gap for the second endpoint");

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
        Expect(stable.Count==1 && stable[0]==finals[0],"manual tail skips speculation");
        drafts.Clear();
        Silence(7200);
        Feed(example);
        Silence(6600);
        Expect(finals.Count == 3 && finals[2].Gap == null && drafts.All(d => d.Gap == null), "no link after manual endpoint");

        Start("silent stream");
        Silence(15000);
        engine.Flush();
        Expect(finals.Count == 0 && drafts.Count == 0, "silence emitted a boundary");

        // Deterministically saturate the real bounded channel before allowing
        // the recognizer to consume it. The PCM never comes from a microphone.
        int warnings=0, breaks=0;
        SpeechQueue Queue()
        {
            var input=new SpeechQueue(2);
            input.Backlog+=()=>warnings++;
            input.Interrupted+=()=>breaks++;
            return input;
        }
        void Drain(SpeechQueue input) { while(input.TryProcess(engine)) { } }
        short[] prefix=[..example.AsSpan(0,split),..new short[1400*16]];
        short[] suffix=[..example.AsSpan(split),..new short[6600*16]];
        short[] complete=[..example,..new short[2900*16]];

        Start("overflow in the middle of a pending question");
        var hole=Queue();
        hole.Push(complete,0);
        hole.Push(prefix,0);
        hole.Push(new short[320],0);
        hole.Push(new short[320],0);
        Expect(warnings==1 && breaks==0,"alert once, do not interrupt ahead of the missing block");
        Drain(hole);
        Expect(finals.Count==1 && stable.Count==2 && breaks==0,"a complete turn before the hole still survives");
        drafts.Clear();
        hole.Push(suffix,0);
        Drain(hole);
        Expect(breaks==1 && finals.Count==2 && Content(finals[^1].Text)=="能提高查询速度" &&
            finals[^1].Gap==null && drafts.Count>0 && drafts.All(p=>p.Gap==null),
            "a hole drops the waiting prefix and disconnects the next preview and final");
        hole.Push(prefix,0);
        hole.Push(new short[320],0);
        hole.Push(new short[320],0);
        hole.Complete();
        Drain(hole);
        hole.Finish(engine);
        Expect(breaks==2 && warnings==1 && finals.Count==2,"a trailing hole must not flush an incomplete question on stop");

        Start("switching out of transcription-only mode while the queue is full");
        var mode=Queue();
        mode.Push(prefix,0);
        Drain(mode);
        int queued=mode.RecognizingVersion;
        mode.Push(suffix,queued);
        mode.FlushPhrase();
        mode.DiscardPendingSpeech();
        Expect(!mode.Current && queued!=mode.SegmentVersion && stable.Count==1,"immediately invalidate queued UI callbacks");
        Drain(mode);
        Expect(mode.Current && finals.Count==0,"discard previous input even when the control marker cannot be queued");
        mode.Push(complete,queued); // delayed callback from before the policy change
        mode.Push(suffix,mode.SegmentVersion);
        Drain(mode);
        mode.Complete();
        mode.Finish(engine);
        Expect(finals.Count==1 && Content(finals[0].Text)=="能提高查询速度" && finals[0].Gap==null &&
            mode.Current && warnings==1 && breaks==2,"only new audio can reach the next automatic answer");

        Start("overflow while the decoder has an open syllable and a partially filled frame");
        var midWord=Queue();
        midWord.Push(example[..(split-143)],0);
        midWord.Push(example[(split-143)..(split-79)],0);
        midWord.Push(new short[320],0);
        Drain(midWord);
        Expect(drafts.Count>0 && stable.Count==0 && finals.Count==0,"speech was still in progress at the loss");
        midWord.Push(suffix,0);
        Drain(midWord);
        midWord.Complete();
        midWord.Finish(engine);
        Expect(finals.Count==1 && Content(finals[0].Text)=="能提高查询速度" && finals[0].Gap==null &&
            warnings==2 && breaks==3,"clear uncommitted VAD, pre-roll and partial PCM across an in-word loss");
        Console.WriteLine($"Gap regression: {checks} checks, {failures} failures.");
        Environment.ExitCode = failures;
    }
}
