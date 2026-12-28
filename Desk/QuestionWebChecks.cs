#if VERIFICATION
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    private async Task VerifyQuestionWeb(string folder,Action<string> log,Options api,
        Action<Options?,AutoMode> fresh,Func<string,int?,Task> prepare,
        Func<string,Func<Task>?,Task<string>> respond,Func<Func<bool>,string,Task> until)
    {
        const string ask="ByteTrack 为什么能减少目标跟丢？";
        const string answer="第一次关联后，再用低分检测框匹配剩下的轨迹。";
        var slow=new SearchStub {Delayed="ByteTrack"};
        publicSearch=slow;
        fresh(api,AutoMode.Questions);
        await prepare(ask,null);
        AcceptText(ask);
        await respond(answer,null);
        await until(()=>active==null,"default local-only lookup");
        Verify(slow.Calls.IsEmpty && current?.Answer==answer,"no network search by default");

        var settings=ModelSettings(false);
        var toggle=settings.QuestionWeb;
        Verify(toggle is { IsEnabled:true,IsChecked:false },"opt-in QuestionWeb setting in the chat model dialog");
        toggle.IsChecked=true;
        Verify(settings.PrepareResult(),"save per-chat search");
        var enabled=settings.Result;
        settings.Close();
        fresh(enabled,AutoMode.Questions);
        await prepare(ask,null);
        Verify(slow.Calls.IsEmpty,"never look up interim or stable recognition");
        AcceptText(ask);
        var body=await respond(answer,async ()=>
        {
            await until(()=>slow.Started.Task.IsCompleted && Output.Text==answer,"SSE and public query run together");
            Verify(!slow.Release.Task.IsCompleted,"first words visible with blocked search");
        });
        await until(()=>active==null,"do not hold the complete answer for a page");
        Verify(current?.Answer==answer && !body.Contains("99.3%") && slow.Calls.SequenceEqual(["ByteTrack"]),
            "send one public term, never wait for or restart a reply");
        slow.Release.TrySetResult();
        await until(()=>WebCard.Visibility==Visibility.Visible && WebNote.Text.Contains("ByteTrack"),"late supplement");
        Verify(Output.Text==answer && history.Count==1 && current?.Answer==answer,"late result preserves the original answer");
        log("PASS live question lookup: opt-in, public term, blocked network, original answer retained");
        Verify(!Snapshot().Turns.Single().Reference.Contains("example.invalid") && !MakeExport().Contains("99.3%"),
            "supplements not silently attributed to the model or included in prompt history");
        async Task<string> Manual(string text,string reply=answer,string source="手动提问")
        {
            var t=Ask(text,source,"")!;
            var sent=await respond(reply,null);
            await until(()=>active==null && check==null,"answer and optional reading");
            Verify(t.State=="已完成" && current==t && t.Answer==reply,"unchanged manual answer");
            return sent;
        }
        var next=await Manual("ByteTrack 如何匹配低分框？");
        Verify(slow.Calls.Count==1 && next.Contains("99.3%") && current!.Reference.Contains("example.invalid") &&
            WebCard.Visibility==Visibility.Collapsed,"cached evidence reaches follow-up; no duplicate note");
        var reopened=Restore(Snapshot());
        Verify(!reopened.Settings.QuestionWeb && !reopened.PublicPages.TryGet("ByteTrack",out _),"archive has no network grant or search cache");

        var fallback=new SearchStub();
        publicSearch=fallback;
        fresh(enabled,AutoMode.Manual);
        ShowDraft(ask);
        PrepareStable(ask,null,false,false);
        AcceptText(ask);
        await until(()=>active==null && check==null,"transcribe without sending");
        Verify(history.Count==0 && fallback.Calls.IsEmpty && speech.Count==1,"no automatic answering in transcription mode");
        await Manual("ByteTrack 呢？");
        Verify(fallback.Calls.IsEmpty,"no initial research for a topic without an information gap");
        const string unsure="我不确定这种方法的具体原理。";
        Ask("ByteTrack 呢？","手动提问","");
        await respond(unsure,()=>until(()=>fallback.Calls.Count==1,"lookup starts before SSE ends on admitted uncertainty"));
        await until(()=>active==null && check==null,"uncertain answer");
        Verify(fallback.Calls.SequenceEqual(["ByteTrack"]) && current!.WebReference.Contains("ByteTrack"),
            "uncertainty in the existing answer triggers a single term lookup");
        await Manual("我在项目里用 YOLOX 的准确率是多少？",unsure);
        await Manual("内部代号 DINOv2 如何实现？",unsure);
        await Manual("什么是 Redis？",answer,"示例问题");
        RetryClick(this,new RoutedEventArgs());
        await respond(answer,null);
        await until(()=>active==null && check==null,"retry an example");
        Verify(fallback.Calls.Count==1,"no publishing personal facts, restricted content or sample prompts");

        var filter=new SearchStub();
        publicSearch=filter;
        var project=ProjectLibrary.Create([],"资料代称为木盒。ByteTrack 的核心是通过第二次关联找回部分低分目标，从而减少轨迹中断。",default)!;
        fresh(enabled with {Project=project,AllowProjectApi=true},AutoMode.Questions);
        string known=await Manual(ask);
        Verify(known.Contains("第二次关联") && filter.Calls.IsEmpty,"clear project explanation does not need a second source");
        await Manual(ask,unsure);
        Verify(filter.Calls.SequenceEqual(["ByteTrack"]),"a missing explanation can still be researched for an uncertain answer");
        var strict=enabled with {Project=project with {Strict=true},AllowProjectApi=false};
        ApplySettings(strict,true);
        Verify(!options.QuestionWeb && !currentChat.PublicPages.TryGet("ByteTrack",out _),"strict answer mode revokes permission and cache");
        AcceptText("Redis 如何缓存数据？");
        await until(()=>active==null,"strict no-model answer");
        Verify(filter.Calls.Count==1 && current is {DirectOnly:true,Remote:false},"strict mode prevents later requests");

        var obsolete=new SearchStub{Delayed="YOLOX"};
        publicSearch=obsolete;
        fresh(enabled,AutoMode.Questions);
        const string initial="请问 YOLOX 的原理是什么？";
        await prepare(initial,null);
        AcceptText(initial);
        await respond(answer,null);
        await until(()=>active==null && obsolete.Started.Task.IsCompleted,"slow first subject");
        var earlier=current!;
        AcceptText("不是 YOLOX，是 ByteTrack。",gapMs:3800);
        await respond(answer,null);
        await until(()=>active==null && check==null,"revised question");
        obsolete.Release.TrySetResult();
        await Task.Delay(55);
        Verify(current!=earlier && current!.WebText.Contains("ByteTrack") && !current.WebText.Contains("YOLOX") &&
            history.Count==1 && earlier.WebReference.Length==0 && !currentChat.PublicPages.TryGet("YOLOX",out _),
            "late old subject discarded, correction owns the single result");
        foreach(string action in new[]{"off","switch","clear","stop"})
        {
            var delayed=new SearchStub{Delayed="ByteTrack"};
            publicSearch=delayed;
            fresh(enabled,AutoMode.Questions);
            var original=currentChat;
            var t=Ask(ask,"手动提问","")!;
            await respond(answer,null);
            await until(()=>active==null && delayed.Started.Task.IsCompleted,"slow "+action);
            if(action=="off") StopQuestionWeb(this,new RoutedEventArgs());
            else if(action=="switch")fresh(api,AutoMode.Questions);
            else if(action=="clear")ResetSession();
            else StopAnswer(this,new RoutedEventArgs());
            delayed.Release.TrySetResult();
            await Task.Delay(45);
            Verify(check==null && !t.Searching && t.WebReference=="" && !original.PublicPages.TryGet("ByteTrack",out _) &&
                WebCard.Visibility==Visibility.Collapsed,"ignore late page after "+action);
        }
        publicSearch=filter=new SearchStub();
        fresh(enabled,AutoMode.Questions);
        await Manual("MongoDB 的特点是什么？");
        await Manual("MongoDB 如何查询？");
        Verify(filter.Calls.SequenceEqual(["MongoDB"]) && current!.WebReference=="" &&
            !current.WebText.Contains("synthetic") && Output.Text==answer,"temporary lookup failure, no repeated network or raw error");
        await Manual("请比较 YOLOv8、YOLOX、ByteTrack 和 Transformer 的特点。");
        Verify(filter.Calls.Count==3 && filter.Calls.All(QuestionSearchTerms.IsAllowed),"at most two fixed terms in a question");
        fresh(enabled,AutoMode.Questions);
        publicSearch=filter=new SearchStub();
        string setup=string.Concat(Enumerable.Repeat("工件在传送带上移动，画面里有时出现遮挡，摄像头的位置保持不变。",9));
        const string aboutMe="你是怎么处理 Redis 相关的团队冲突的？";
        var personal=Ask(setup+"我想问的是，"+aboutMe,"手动提问","")!;
        await respond("问题："+aboutMe+"\n背景：工件在传送带上移动。\n摘要：无",async ()=>await Task.Delay(80));
        await until(()=>active==null && check==null,"long personal template");
        Verify(personal.State.StartsWith("填空稿") && filter.Calls.IsEmpty,"personal templates never start public lookups");
        var longer=Ask(setup+"我想问的是，"+ask,"手动提问","")!;
        await respond("问题："+ask+"\n背景：工件在传送带上移动。\n摘要：无",
            ()=>until(()=>longer.WebReference.Contains("example.invalid"),"lookup during manual analysis"));
        string answered=await respond(answer,null);
        await until(()=>active==null && check==null,"manual analysis and answer");
        Verify(filter.Calls.SequenceEqual(["ByteTrack"]) && answered.Contains("99.3%") &&
            longer.Reference.Contains("example.invalid") && longer.WebReference=="" &&
            WebCard.Visibility==Visibility.Collapsed,"timely evidence used once by the current reply, no late duplicate");
        log("PASS chat isolation, strict mode, revision, manual submission, evidence, uncertainty, no repeat and failure recovery");
    }
}
#endif
