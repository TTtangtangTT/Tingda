#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace EchoDesk;

public partial class MainWindow
{
    // Feed the embedded recording through production ASR, committing the one
    // recognized phrase as a test question. The only search service installed
    // here is an intentionally unresponsive local double.
    private async Task VerifySearchAudio(Action<string> log)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var ct=deadline.Token;
        ScenePicker.SelectedIndex=(int)Scene.Technical;
        await WarmAsync(AnswerOptions(false));
        Verify(isWarm,"warm decoder for paired audio replay");
        foreach(var (gap,enabled) in new[]{(2200,false),(2200,true),(0,true),(0,false),(2200,true),(2200,false)})
        {
            ResetSession();
            var blocked=new SearchStub {Delayed="数据库索引"};
            publicSearch=blocked;
            ApplySettings(options with { QuestionWeb=enabled,SmartTerms=enabled },skipAuto:true);
            var run=session=new ListeningSession(true,null){ExamplePauseMs=gap,RealTimeTail=true};
            running=true;
            ++audioVersion;
            long final=0;
            try
            {
                run.Interim+=(s,g)=>Post(()=>ShowDraft(s,g));
                run.StablePhrase+=(s,g,c)=>Post(()=>PrepareStable(s,g,false,c));
                run.SpeechResumed+=()=>Post(CancelLive);
                run.WaitingChanged+=v=>Post(()=>SetWaiting(v));
                run.Final+=(s,g,c)=>
                {
                    Interlocked.Exchange(ref final,Stopwatch.GetTimestamp());
                    Post(()=>AcceptText(s,false,g,c));
                };
                var task=run.RunAsync();
                while(Output.Text.Length==0)
                {
                    Verify(!task.IsCompleted || active!=null,"one recognized question");
                    await Task.Delay(8,ct);
                }
                await Dispatcher.Yield(DispatcherPriority.Render);
                long first=Stopwatch.GetTimestamp();
                while(Output.Text.Length<18 && active!=null)await Task.Delay(10,ct);
                long enough=Stopwatch.GetTimestamp();
                await task;
                while(active!=null)await Task.Delay(12,ct);
                var turn=history.Single();
                double SinceEnd(long time)=>Stopwatch.GetElapsedTime(run.ExampleStartTimestamp,time).TotalMilliseconds-run.ExampleVoiceEndMs;
                log($"Search={enabled}, gap={gap}, first={SinceEnd(first):0} ms after voice / {Stopwatch.GetElapsedTime(final,first).TotalMilliseconds:0} ms after final, 18 chars={SinceEnd(enough):0} ms, calls={blocked.Calls.Count}, draft={turn.UsedDraft}, question={turn.Question}");
                Verify(turn.UsedDraft && turn.LiveHit && turn.State=="已完成" && turn.Answer.Length>18 &&
                    (enabled?blocked.Calls.SequenceEqual(["数据库索引"]) && turn.Searching:blocked.Calls.IsEmpty) &&
                    !blocked.Release.Task.IsCompleted && final>0 && final<=first,"same draft and complete answer before any page");
            }
            finally
            {
                InvalidateLookup();
                blocked.Release.TrySetResult();
                run.Stop(true);
                session=null;
                running=false;
            }
        }
        log("PASS paired recording: search off / blocked, local draft and no waiting for network");
    }

    // Explicit network test only. No meeting capture, user files, stored chat
    // or external API configuration. The lookup receives a fixed public name.
    private async Task VerifyQuestionOnline(string folder,Action<string> log)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct=deadline.Token;
        ScenePicker.SelectedIndex=(int)Scene.Technical;
        var settings=ModelSettings(false);
        settings.QuestionWeb.IsChecked=true;
        Verify(settings.PrepareResult() && settings.Result.QuestionWeb,"opt into local model research");
        ApplySettings(settings.Result,skipAuto:true);
        Picture((FrameworkElement)settings.Content,594,675,Path.Combine(folder,"settings-web.png"));
        settings.Close();
        await WarmAsync(AnswerOptions(false));
        Verify(isWarm && options.QuestionWeb && !options.Remote,"offline model, public terms only");
        const string ask="ByteTrack 为什么能减少目标跟丢？";
        session=new ListeningSession(false,null);
        running=true;
        try
        {
            ShowDraft("ByteTrack 为什么能减少",null);
            await Task.Delay(980,ct);
            ShowDraft(ask,null);
            PrepareStable(ask,null,false,false);
            await Task.Delay(870,ct);
            Verify(history.Count==0 && check==null,"no interim web sends");
            var time=Stopwatch.StartNew();
            AcceptText(ask);
            while(Output.Text.Length==0 && active!=null)await Task.Delay(10,ct);
            long first=time.ElapsedMilliseconds;
            while(check!=null && WebNote.Text.Length==0)await Task.Delay(10,ct);
            while(check!=null)await Task.Delay(10,ct);
            long lookup=time.ElapsedMilliseconds;
            while(active!=null)await Task.Delay(20,ct);
            var t=history.Single();
            log($"Public term: ByteTrack, visible after final {first} ms, lookup {lookup} ms, completed {time.ElapsedMilliseconds} ms, draft={t.UsedDraft}");
            log(t.Answer+"\n"+t.WebLabel+"\n"+t.WebText+"\n"+t.WebReference);
            Verify(t.State=="已完成" && t.UsedDraft && WebCard.Visibility==Visibility.Visible &&
                t.WebLabel=="网页补充" && t.WebReference.Contains("https://arxiv.org/abs/2110.06864") &&
                t.WebText.Contains("ByteTrack") && t.Reference.Contains(ChatResearch.LocalMarker) &&
                !t.Reference.Contains(ChatResearch.Marker),"local draft and later paper have separate provenance");
            session=null;
            running=false;
            SetSourceMode(true);
            AppPicker.Populate(AppEntry.Describe(AppCatalog.Group(
                [new PlaybackApp(991,"wemeetapp",132000000000000000L,true,true,true)])),null,true);
            AudioControls();
            Picture(Root,1054,705,Path.Combine(folder,"question-web.png"));
            Picture(Root,764,481,Path.Combine(folder,"question-small.png"));
            log($"Small: body {AnswerBody.ActualHeight}, output {Output.ActualHeight}, note {WebNote.ActualWidth} x {WebNote.ActualHeight}");
            Verify(Output.ActualHeight>=60 && WebNote.ActualWidth>=150 && WebActive.Visibility==Visibility.Visible,"narrow layout fits the answer and note");
            VerifyPrivateLayout(true);
            Picture(Root,450,480,Path.Combine(folder,"question-private.png"));
            ViewWebNote(WebCard,new RoutedEventArgs());
            Verify(PrivateSheet.Visibility==Visibility.Visible && SheetText.Text.Contains("2110.06864"),
                "read web citation in the protected sheet");
            HidePrivateSheet();
            VerifyPrivateLayout(false);
            var next=Ask("ByteTrack 如何用低分检测框恢复匹配？","手动提问","")!;
            while(active!=null || check!=null)await Task.Delay(20,ct);
            log("Follow-up: "+next.State+" "+next.Answer);
            Verify(next.State=="已完成" && next.Reference.Contains("2110.06864") && next.WebReference.Length==0,
                "follow-up uses the cached paper directly without repeating the card");
            Picture(Root,1054,705,Path.Combine(folder,"question-follow.png"));
            // Finish Q1's lookup while Q2's actual decoder output is waiting
            // for ASR commitment. Neither de-duplicate by cancelling the draft
            // nor treat the newly arrived page as its source.
            ResetSession();
            var delayed=new SearchStub {Delayed="ByteTrack"};
            publicSearch=delayed;
            session=new ListeningSession(false,null);
            running=true;
            var firstTurn=Ask(ask,"手动提问","")!;
            while(active!=null || !delayed.Started.Task.IsCompleted)await Task.Delay(10,ct);
            const string follow="请问 ByteTrack 的低分框有什么作用？";
            ShowDraft(follow);
            PrepareStable(follow,null,false,false);
            while(live is { } preview && preview.HeldText.Length<5)await Task.Delay(10,ct);
            Verify(live?.HeldText.Length>=5 && firstTurn.Searching,"Q2 draft before Q1 page");
            delayed.Release.TrySetResult();
            while(check!=null)await Task.Delay(10,ct);
            Verify(firstTurn.WebReference.Contains("example.invalid"),"Q1 page before Q2 commitment");
            AcceptText(follow);
            while(active!=null || check!=null)await Task.Delay(10,ct);
            Verify(current is {UsedDraft:true,State:"已完成"} && current.Question==follow &&
                current.WebReference.Contains("example.invalid") && !current.Reference.Contains("example.invalid") &&
                delayed.Calls.SequenceEqual(["ByteTrack"]),"Q2 draft survives the late Q1 page");
            log("PASS previous page arrived during the next local draft, one lookup and no restart");
        }
        finally { session?.Stop(true);session=null;running=false; }
        log("PASS live public lookup and local answer with cached follow-up");
    }
}
#endif
