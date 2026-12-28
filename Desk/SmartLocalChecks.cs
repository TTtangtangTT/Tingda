#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    // Evaluate the production prompt with real Qwen, without any web provider.
    private async Task VerifySmartSelections(Action<string> log)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(95));
        var ct=limit.Token;
        await WarmAsync(AnswerOptions(false));
        int matches=0;
        var samples=new (string Text,string Expected)[]{
            ("请问 GraphRAG 的检索机制是什么？","GraphRAG"),
            ("请问 FlashInfer 的推理加速原理是什么？","FlashInfer"),
            ("请问混合专家模型有哪些特点？","混合专家模型"),
            ("旋转位置编码的主要作用是什么？","旋转位置编码"),
            ("Mamba 作为状态空间模型有什么优势？","Mamba"),
            ("Elastic Weight Consolidation 的算法原理是什么？","Elastic Weight Consolidation"),
            ("请问 GraphRAG 的原理是什么？不是 GraphRAG，是 FlashInfer。","FlashInfer"),
            ("请比较 FlashInfer、TensorRT 和 CUDA 的推理加速机制。","FlashInfer")
        };
        foreach(var sample in samples)
        {
            var plan=SmartTermPlan.Create(sample.Text,"",null,ct);
            if(plan==null){log($"Rejected by local screen: {sample.Expected}");continue;}
            var prompt=plan.Request;
            var raw=new System.Text.StringBuilder();
            var sw=Stopwatch.StartNew();
            await brain.AnswerAsync(prompt.System,prompt.User,s=>raw.Append(s),ct,90);
            var chosen=plan.Choose(raw.ToString());
            Verify(chosen.All(t=>sample.Text.Contains(t,StringComparison.Ordinal)),"bound to input");
            bool ok=chosen.Contains(sample.Expected);
            if(ok)matches++;
            log($"Qwen {sw.ElapsedMilliseconds} ms, {sample.Expected} => {Questions.Limit(raw.ToString(),100)} matched={ok}");
        }
        Verify(matches==samples.Length && history.Count==0 && check==null,"local selection quality on synthetic questions");
        log($"PASS local selection: {matches}/{samples.Length} synthetic questions, no outbound requests");
    }

    // Explicit online test with one fixed public question and the local decoder.
    // No account, meeting, user project or archived material is used.
    private async Task VerifySmartOnline(string folder,Action<string> log)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct=deadline.Token;
        ScenePicker.SelectedIndex=(int)Scene.Technical;
        var settings=ModelSettings(false);
        settings.QuestionWeb.IsChecked=true;
        settings.SmartTerms.IsChecked=true;
        Verify(settings.PrepareResult() && settings.Result.SmartTerms,"opting into new terms");
        ApplySettings(settings.Result,skipAuto:true);
        Picture((FrameworkElement)settings.Content,594,692,Path.Combine(folder,"smart-settings.png"));
        Picture((FrameworkElement)settings.Content,540,540,Path.Combine(folder,"smart-settings-small.png"));
        settings.Close();
        await WarmAsync(AnswerOptions(false));
        Verify(isWarm && options.SmartTerms && !options.Remote,"smart local operation");
        const string ask="FlashInfer 的推理加速原理是什么？";
        Verify(!QuestionSearchTerms.IsAllowed("FlashInfer") && QuestionSearchTerms.Select(ask).Length==0,"outside fixed catalog");
        session=new ListeningSession(false,null);
        running=true;
        try
        {
            ShowDraft("FlashInfer 的推理",null);
            await Task.Delay(680,ct);
            ShowDraft(ask,null);
            PrepareStable(ask,null,false,false);
            while(live is {} preview && preview.HeldText.Length<5)await Task.Delay(10,ct);
            Verify(history.Count==0 && check==null,"no request before finalization");
            var time=Stopwatch.StartNew();
            AcceptText(ask);
            while(Output.Text.Length==0 && active!=null)await Task.Delay(10,ct);
            log($"Visible {time.ElapsedMilliseconds} ms after final");
            while(active!=null)
            {
                Verify(check?.LocalPicker==null,"local answer owns decoder");
                await Task.Delay(10,ct);
            }
            var turn=history.Single();
            var original=turn.Answer;
            log($"Answer completed at {time.ElapsedMilliseconds} ms, draft={turn.UsedDraft}: {original}");
            while(check?.LocalPicker!=null || check!=null && !turn.Searching)await Task.Delay(12,ct);
            log($"Selector finished at {time.ElapsedMilliseconds} ms");
            while(check!=null)await Task.Delay(15,ct);
            log($"Source received at {time.ElapsedMilliseconds} ms: {turn.WebLabel} / {turn.WebText}");
            log(turn.WebReference);
            Verify(turn.State=="已完成" && original.Length>0 && turn.Answer==original && turn.UsedDraft &&
                turn.WebLabel=="网页补充" && turn.WebText.Contains("FlashInfer") &&
                currentChat.PublicPages.TryGet("FlashInfer",out var paper) && paper is {Local:false} &&
                paper.Title.Contains("FlashInfer",StringComparison.OrdinalIgnoreCase),"novel term to relevant page, unchanged live answer");
            session.Stop(true);
            session=null;
            running=false;
            SetSourceMode(true);
            AppPicker.Populate(AppEntry.Describe(AppCatalog.Group(
                [new PlaybackApp(991,"wemeetapp",132000000000000000L,true,true,true)])),null,true);
            AudioControls();
            Picture(Root,1054,705,Path.Combine(folder,"smart-web.png"));
            Picture(Root,764,481,Path.Combine(folder,"smart-small.png"));
            Verify(Output.ActualHeight>=60 && WebNote.ActualWidth>=150 && WebActive.Visibility==Visibility.Visible,"narrow layout");
            VerifyPrivateLayout(true);
            Picture(Root,450,480,Path.Combine(folder,"smart-private.png"));
            ViewWebNote(WebCard,new RoutedEventArgs());
            Verify(PrivateSheet.Visibility==Visibility.Visible && SheetText.Text.Contains("FlashInfer"),"protected reference");
            HidePrivateSheet();
            VerifyPrivateLayout(false);
            var next=Ask("FlashInfer 主要优化哪一部分？","手动提问","")!;
            while(active!=null || check!=null)await Task.Delay(20,ct);
            log("Follow-up: "+next.State+" "+next.Answer);
            Verify(next.State=="已完成" && next.Reference.Contains("FlashInfer") && next.WebReference.Length==0,"cached source in follow-up");

            // Simulate fresh speech interrupting an optional CPU extraction.
            ResetSession();
            publicSearch=new SearchStub();
            session=new ListeningSession(false,null);
            running=true;
            var older=Ask(ask,"手动提问","")!;
            while(active!=null || check is { LocalPicker:null })await Task.Delay(10,ct);
            Verify(check?.LocalPicker!=null && older.State=="已完成","selector starts only after the answer");
            const string nextAsk="请问数据库索引为什么能提高查询速度？";
            ShowDraft(nextAsk);
            PrepareStable(nextAsk,null,false,false);
            while(live is {} p && p.HeldText.Length<4)await Task.Delay(10,ct);
            Verify(check?.LocalPicker==null && older.WebReference.Length==0,"new preview preempts optional local inference");
            AcceptText(nextAsk);
            while(active!=null || check!=null)await Task.Delay(12,ct);
            Verify(current is {UsedDraft:true,State:"已完成"} && current.Question==nextAsk,"subsequent preview and answer intact");
        }
        finally{session?.Stop(true);session=null;running=false;}
        log("PASS live local smart selector, real novel term lookup, cached follow-up and CPU preemption");
    }
}
#endif
