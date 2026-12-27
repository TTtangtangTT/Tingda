#if VERIFICATION
using System.Diagnostics;

namespace EchoDesk;

public partial class MainWindow
{
    // Replay only the recognition callbacks. The drafts, cancellation and
    // accepted stream all go through the installed CPU decoder.
    private async Task VerifyLiveDraft(Action<string> log)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(115));
        var ct=limit.Token;
        var watch=Stopwatch.StartNew();
        async Task Until(Func<bool> ready)
        {
            while(!ready())await Task.Delay(10,ct);
        }
        async Task<LiveRead> Draft(string text)
        {
            ShowDraft(text);
            SetWaiting(true);
            PrepareStable(text,null,false,false);
            var read=live??throw new InvalidOperationException("Missing speech preview");
            await Until(()=>read.HeldText.Trim().Length>=6 || read.Prediction?.IsCompleted==true || live!=read);
            Verify(live==read && read.Prediction!=null && read.HeldText.Trim().Length>=6,
                "real local decoder produced a private draft");
            return read;
        }
        void Unpublished(string question,string words)
        {
            var snapshot=Snapshot();
            var exported=MakeExport();
            Verify(history.Count==0 && speech.Count==0 && active==null && current==null && Output.Text=="" && QuestionText.Text=="" &&
                snapshot.Turns.Length==0 && snapshot.Speech.Length==0 && snapshot.Draft=="" &&
                !exported.Contains(question) && !exported.Contains(words),"draft is absent from display, autosave and export");
        }

        Verify(LocalBrain.Installed && !options.Remote && options.Project==null && options.ModelAnalysis &&
            !stealth && session==null && active==null,"isolated local draft fixture");
        ScenePicker.SelectedIndex=(int)Scene.Technical;
        AutoPicker.SelectedIndex=(int)AutoMode.Questions;
        ResetSession();
        await Until(()=>!warming);
        await WarmAsync(AnswerOptions(false)).WaitAsync(ct);
        Verify(isWarm,"local decoder warmed");
        audioVersion++;
        session=new ListeningSession(false,null);
        running=true;
        try
        {
            const string first="订单查询很慢，如何用 Redis 缓存提高查询速度？";
            const string corrected="订单查询很慢，如何用 MySQL 联合索引提高查询速度？";
            ShowDraft("订单查询很慢，如何用");
            var old=await Draft(first);
            string abandoned=old.HeldText.Trim();
            var retired=old.Token;
            Unpublished(first,abandoned);
            CancelLive(); // The VAD just detected more speech.
            SetWaiting(false);
            Verify(retired.IsCancellationRequested && live==null,"resumption cancels the unclaimed stream");
            Unpublished(first,abandoned);

            var replacement=await Draft(corrected);
            string prefix=replacement.HeldText.Trim();
            Unpublished(corrected,prefix);
            SetWaiting(false);
            AcceptText(corrected);
            var turn=history.Single();
            await Until(()=>Output.Text.Length>0 || active==null);
            Verify(turn.UsedDraft && turn.LiveHit && active==turn && current==turn &&
                Output.Text.TrimStart().StartsWith(prefix,StringComparison.Ordinal),"claim only the corrected local stream");
            var token=generation!.Token;
            string visible=Output.Text;
            const string pendingText="补充一个条件，门店代号为青穗。";
            ShowDraft(pendingText,2400);
            CancelLive();
            // Exercise a late callback deterministically, even if the native
            // decoder noticed cancellation before another token was emitted.
            const string late="已撤回片段甲七";
            old.Push(late);
            Verify(active==turn && !token.IsCancellationRequested && Output.Text==visible &&
                QuestionText.Text==corrected && history.Count==1 && speech.Count==1,
                "interim speech cannot interrupt the visible local answer");
            await old.Prediction!.WaitAsync(ct);
            await Until(()=>active==null);
            var saved=Snapshot();
            string export=MakeExport();
            Verify(turn.State=="已完成" && turn.Live && !turn.Remote && turn.Answer.StartsWith(prefix,StringComparison.Ordinal) &&
                turn.Answer.Length>10 && Output.Text==turn.Answer && speech.Single().Text==corrected &&
                saved.Turns.Single().Question==corrected && saved.Turns.Single().Answer==turn.Answer &&
                saved.Speech.Single().Text==corrected && saved.Draft=="" && pending.Count==0 &&
                !export.Contains(first) && !export.Contains("青穗") && !export.Contains(late),
                "only the corrected answer survives completion, late tokens, autosave and export");
            log($"Local draft cancelled after {abandoned.Length} chars, claimed {prefix.Length} corrected chars, final {turn.Answer.Length}");

            ResetSession();
            string lead=string.Concat(Enumerable.Repeat("各门店都已完成换班，这是例行工作安排，值班人员在交班时整理清单。",14))+
                "支付网关可能重复推送同一笔回调，回调里有唯一的交易流水号。"+
                "我最想问的是，如何避免重复回调导致订单重复扣款？要求只能使用现有的 ";
            string draft=lead+"Oracle。",final=lead+"MySQL。";
            ShowDraft(draft);
            await Until(()=>live?.Request!=null);
            Verify(live!.Request!.User.Contains("Oracle"),"prepared prompt includes the provisional final word");
            var stale=live!.Token;
            AcceptText(final);
            var changed=history.Single();
            await Until(()=>active==null);
            Verify(stale.IsCancellationRequested && live==null && !changed.LiveHit && !changed.UsedDraft &&
                changed.Live && changed.LongInput && changed.Question==final && changed.FocusQuestion.Contains("扣款") &&
                changed.FocusBackground.Contains("MySQL") && !changed.FocusBackground.Contains("Oracle") &&
                changed.AnalysisSource=="" && changed.ModelTrace=="" && !changed.Analyzed && !changed.ReusedReview &&
                changed.State=="已完成" && !changed.Direct && changed.Answer.Length>5 && pending.Count==0 &&
                speech.Single().Text==final && !MakeExport().Contains(draft),
                "changed final word invalidates the preview and answers the long question without a second model review");
            log($"PASS local draft cancellation, isolated output, live correction and one-pass fallback in {watch.Elapsed.TotalSeconds:0.0}s");
        }
        finally
        {
            session?.Stop(true);
            session=null;
            running=stopping=false;
            ResetSession();
        }
    }
}
#endif
