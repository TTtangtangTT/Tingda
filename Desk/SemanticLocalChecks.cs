#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    // Runs on the installed CPU model, with synthetic data and an isolated
    // profile. No external provider or microphone is involved.
    private async Task VerifySemanticLocal(string folder,Action<string> log)
    {
        Verify(LocalBrain.Installed,"local model is installed");
        ScenePicker.SelectedIndex=(int)Scene.Technical;
        Verify(!options.UsesApi && !options.Remote && !stealth && !consented && session==null,"local-only fixture");
        string before=string.Concat(Enumerable.Range(1,13).Select(i=>
            $"第{i}组同事核对了商场收银台的日常安排，开店收银，闭店后清点库存，报表交给值班经理。"));
        string after=string.Concat(Enumerable.Range(1,14).Select(i=>
            $"第{i}个区域的店长会记录排班信息，更新门店名录与员工手册。这些都是背景，不需要展开。"));
        string question=before+"支付网关可能重复推送同一笔支付回调，回调里有唯一的交易流水号。"+
            "我最想问的是，如何保证重复通知不会导致订单重复扣款？要求不能增加 Redis 等中间件，只能使用现有的 MySQL。"+after;
        var clock=Stopwatch.StartNew();
        var turn=Ask(question,"手动提问","")!;
        using var max=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        while(active!=null || pending.Count>0)await Task.Delay(35,max.Token);
        log($"Long question {question.Length} chars, first {turn.First.TotalSeconds:0.00}s, total {clock.Elapsed.TotalSeconds:0.00}s: {turn.State} {turn.Answer}");
        log($"Actual analysis input {turn.AnalysisSource.Length}, raw output for synthetic fixture: {turn.ModelTrace}");
        log($"Focused question: {turn.FocusQuestion}, accepted={turn.Analyzed} / support: {turn.FocusBackground}");
        Verify(turn.Analyzed && turn.FocusQuestion.Contains("扣款") && turn.FocusBackground.Contains("MySQL") &&
            turn.FocusBackground.Contains("流水号") && turn.FocusBackground.Contains("Redis"),"use the actual selected model and preserve explicit constraints");
        Verify(turn.Question==question && turn.State=="已完成","keep the complete original utterance");
        Verify(turn.Answer.Contains("幂等") || turn.Answer.Contains("流水号") || turn.Answer.Contains("唯一索引") ||
            turn.Answer.Contains("唯一约束"),"answer the actual technical question buried in the middle");
        Verify(ViewContext.Visibility==Visibility.Visible && Status.Text.Contains("提炼问题") &&
            ContextDetail(turn).Contains(question) && ContextDetail(turn).Contains(turn.AnalysisSource),
            "show original speech and actual analysis material alongside the focused question");
        Picture(Root,1054,705,Path.Combine(folder,"long-question.png"));
        log("PASS local model found the technical question in a long statement");

        NewChatClick(this,new RoutedEventArgs());
        void PriorQuestion(string text,string answer)=>history.Add(new Turn(text,"手动提问","",options,false)
            {Answer=answer,State="已完成",Config=null});
        PriorQuestion("我们用 YOLOv8 检测传送带上的瓶盖缺陷，单帧耗时上限为 70 毫秒。应该怎么测？","在目标设备上重复测试。");
        PriorQuestion("更正一下，YOLOv8 的单帧耗时上限改为 40 毫秒，检测任务不变。其他要求先不谈。","按新的时限验证。");
        for(int i=0;i<85;i++)
            PriorQuestion($"后台系统的报表查询练习第 {i} 题，怎么优化联合索引？","用执行计划分析。");
        string lead=string.Concat(Enumerable.Repeat("我们已经介绍过工厂的作息和质检轮班流程，周会还会介绍设备型号。",11))+
            "这是现场验收的准备讨论，不涉及新的实测值。";
        const string follow="回到之前的 YOLOv8。我想问的是，现场具体检测什么，最新的单帧耗时上限是多少？只说这两个信息。";
        var combined=Ask(follow,"会议提问",lead,automatic:true)!;
        while(active!=null || pending.Count>0)await Task.Delay(35,max.Token);
        log($"Combined speech and older history. Input: {combined.AnalysisSource}\nModel: {combined.ModelTrace}\nUsed: {combined.UsedContext}\nAnswer: {combined.Answer}");
        Verify(combined.Analyzed && combined.ModelSummary.Contains("瓶盖") && combined.ModelSummary.Contains("40") &&
            combined.UsedRounds>=2 && !combined.AnalysisSource.Contains("联合索引") &&
            !combined.AnalysisSource.Contains("支付网关"),"one analysis extracts the spoken question and consolidates the right earlier facts");
        Verify(combined.State=="已完成" && combined.Answer.Contains("瓶盖") && combined.Answer.Contains("40") &&
            !System.Text.RegularExpressions.Regex.IsMatch(combined.Answer,@"70|凹陷|划痕|污渍|金属"),"answer follows the final constraint and subject");
        Picture(Root,1054,705,Path.Combine(folder,"combined-vision.png"));
        log("PASS real local review of a long technical follow-up with revised numbers");
    }
}
#endif
