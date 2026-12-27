#if VERIFICATION
using System.Diagnostics;
using System.Windows.Threading;

namespace EchoDesk;

public partial class MainWindow
{
    private bool paceExample;

    private async Task VerifyLiveAudio(Action<string> log)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct=limit.Token;
        await WarmAsync(AnswerOptions(true));
        Verify(isWarm,"local playback warmup");
        paceExample=true;
        try
        {
            foreach(int gap in new[]{2200,0,2200})
            {
                ResetSession();
                var listening=Listen(true,false,null,gap);
                var run=session??throw new InvalidOperationException("Playback unavailable");
                long stable=0,final=0;
                int resumed=0;
                run.StablePhrase+=(_,_,_)=>Interlocked.Exchange(ref stable,Stopwatch.GetTimestamp());
                run.SpeechResumed+=()=>Interlocked.Increment(ref resumed);
                run.Final+=(_,_,_)=>Interlocked.Exchange(ref final,Stopwatch.GetTimestamp());
                while(Output.Text.Length==0)
                {
                    Verify(!listening.IsCompleted || active!=null,"a final question was recognized");
                    await Task.Delay(8,ct);
                }
                await Dispatcher.Yield(DispatcherPriority.Render);
                var visible=Stopwatch.GetTimestamp();
                var first=Output.Text;
                while(Output.Text.Length<18 && active!=null)await Task.Delay(10,ct);
                var readable=Stopwatch.GetTimestamp();
                await listening;
                while(active!=null)await Task.Delay(25,ct);
                var t=history.Single();
                double SinceVoice(long when)=>Stopwatch.GetElapsedTime(run.ExampleStartTimestamp,when).TotalMilliseconds-run.ExampleVoiceEndMs;
                log($"PCM gap={gap} ms, stable={SinceVoice(stable):0} ms, final={SinceVoice(final):0} ms, " +
                    $"visible={SinceVoice(visible):0} ms after voice / {SinceVoice(visible)-SinceVoice(final):0} ms after final, " +
                    $"18 chars={SinceVoice(readable):0} ms, samples to voice end={run.ExampleVoiceEndMs:0} ms, resumed={resumed}, " +
                    $"plan={t.LiveHit} draft={t.UsedDraft}, first={first}");
                log($"Audio: {t.Question} => {t.Answer}");
                Verify(t.Live && t.UsedDraft && t.LiveHit && t.State=="已完成" && t.Answer.StartsWith(first) &&
                    t.Answer.Length>15 && t.Question.Contains("为什么") && speech.Count==1 && stable>0 && final>stable &&
                    visible>=final && live==null && (gap==0 || resumed>0),
                    "natural recording, one confirmed answer and ordered speculative tokens");
            }
        }
        finally { paceExample=false; }
        log("PASS local end-to-end audio replay");
    }
}
#endif
