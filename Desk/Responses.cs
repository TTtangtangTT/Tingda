using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace EchoDesk;

internal static class PersonalReply
{
    // With no factual background, even a strong model can invent a name,
    // a former employer or a quantitative result. Keep these answers explicit.
    public static string? Frame(Options settings, string question, string context)
    {
        if (settings.Project!=null) return null;
        string q = Questions.Normalize(question);
        if (Questions.IsIntroduction(question))
            return "您好，我叫[姓名]，主要做[专业或工作方向]。\n\n最近我在做[项目名称]，负责[具体工作]。当时遇到[问题]，我试了[做法]，结果是[实际结果]。";
        if (Regex.IsMatch(q, "(?:你|您|个人|过去|之前|过往|最近|曾经|最熟悉|做过|参与过|负责过).{0,12}(?:工作经历|实习经历|项目经历|最有成就|最难的项目|最有挑战|最熟悉的项目|负责的项目|过的项目|做过哪些项目|做过什么项目|取得了什么成果|量化成果|个人贡献|具体贡献|负责了什么|负责哪|负责什么)|介绍.{0,8}(?:你的项目|一个项目)|分享一次|举一个你|项目.{0,7}(最难|最大.{0,3}(挑战|困难))"))
            return "我以[项目名称]为例。项目的目标是[业务目标]，我主要负责[职责范围]。\n\n当时最大的难点是[具体障碍]。我比较了[备选方案]，考虑到[关键约束]，最后采用[实际做法]。\n\n我们用[指标或验收方式]验证了效果，结果是[真实结果]。";
        if (Regex.IsMatch(q, "你是怎么处理团队分歧|你如何处理团队分歧|你怎么处理团队分歧|团队冲突"))
            return "我会先问清楚对方最担心什么。如果两种做法各有道理，我会和大家商量，先挑一个小问题，两种办法都试一遍。\n\n比如做[项目]时，我们对[具体问题]有分歧。后来比较了[实际依据]，最后选了[做法]。";
        if (Regex.IsMatch(q, "(你的|你们的|本文|本研究|这篇|该研究|本课题|你的这项|本次研究|这项研究|你的课题|你的工作).{0,10}(研究|论文|创新|贡献|课题|成果|方法|局限|实验|样本|数据|不足|结论|解决了什么)|(?:论文|研究|课题).{0,7}(创新点|贡献|局限|不足|样本量|数据来源|结论)|为什么选择这个研究方向|为什么选用这个方法"))
        {
            if (Regex.IsMatch(q, "为什么|为何|选择|选用"))
                return "这里的关键约束是[数据特点或研究条件]。我比较了[备选方法]和[所用方法]，后者在[评价标准]上更符合研究目标。\n\n为验证这个选择，我做了[对照实验]，结果是[真实结果]。这个方法的适用边界是[局限]。";
            if (Regex.IsMatch(q, "局限|不足"))
                return "目前的主要局限是[样本或方法的限制]。这会影响[具体结论]在[适用范围之外]的可靠性。后续可以通过[补充实验或独立数据]检验这一点。";
            return "我的研究主要解决[具体问题]。现有方法在[特定条件]下存在[局限]，所以我采用了[方法或改进]。\n\n我用[数据与对照组]进行验证，主要发现是[实际结果]。这项结论适用于[研究范围]。";
        }
        return null;
    }
}

public partial class MainWindow
{
    private void UpdateHistoryCount()
    {
        HistoryLabel.Text=history.Count==0?"":history.Count.ToString();
        History.ToolTip=history.Count==0?"历史问题":$"历史问题 · {history.Count}";
        FitAnswerHeader();
    }

    private void DropPending()
    {
        while (pending.TryDequeue(out var t))
        {
            t.Config = null;
            t.State = "已取消";
            if (current == t) UpdateAnswer();
        }
    }

    private Turn? Ask(string question, string source, string context, bool automatic = false, bool demo = false, Turn? retry=null)
    {
        question = question.Trim();
        if (question.Length == 0 || closing) return null;
        lastSpoken=null;
        if (!automatic)
        {
            CancelLive();
            DropPending();
            generation?.Cancel();
        }
        var cfg = AnswerOptions(demo);
        PrioritizeQuestion();
        if (automatic && session!=null && !cfg.Remote && cfg.Project?.Strict!=true && !LocalBrain.Installed)
        {
            Notify(demo
                ? "已转写内置示例。示例只在本机运行，安装本地回答模型后即可试用回答。"
                : "正在转写。要自动回答，请先获取本地模型，或在「模型设置」中接入 API。");
            return null;
        }
        InvalidateLookup();
        var turn = new Turn(question, source, context, cfg, demo) {Live=automatic && session!=null,SearchEpoch=searchEpoch};
        history.Add(turn);
        TouchChat();
        Export.IsEnabled = History.IsEnabled = true;
        Clear.IsEnabled = session == null;
        UpdateHistoryCount();
        if (active != null && automatic)
        {
            if (pending.Count >= 5)
            {
                var expired = pending.Dequeue();
                expired.Config = null;
                expired.State = "等待过久，可重新生成";
            }
            pending.Enqueue(turn);
            if (current == active) UpdateAnswer();
            return turn;
        }
        BeginAnswer(turn,automatic,retry);
        return turn;
    }

    private void BeginAnswer(Turn turn, bool automatic, Turn? retry=null)
    {
        // Keep a complete question/answer pair together until a distinct new
        // question has something to read. Never label the old answer as the new one.
        if (automatic && current!=turn && current!=null && Output.Text.Length>0) arriving=turn;
        else ShowTurn(turn);
        _=Generate(turn,retry);
    }

    private Prompt BuildTurnPrompt(Turn turn,Options config,QuestionFocus focus,ConversationMemory? memory,Prompt prompt,LiveRead? read=null)
    {
        if(!turn.Demo && config.Project?.Strict!=true && turn.Scope==options.Scope)
        {
            var pages=currentChat.Reading.ForQuestion(focus.Question,focus.Context,memory?.Lookup,prompt);
            if(config.QuestionWeb && options.QuestionWeb && turn.Source!="示例问题")
            {
                // A previous turn can finish its lookup between a stable draft
                // and commitment. Keep that draft's web snapshot, including an
                // empty one. The late page is eligible for the supplement.
                var priorPages=read is { Prediction:not null,PublicPages:{} snapshot }?snapshot:
                    currentChat.PublicPages.ForQuestion(focus.Question,memory?.Lookup,prompt,config.SmartTerms && options.SmartTerms);
                if(read!=null)read.PublicPages=priorPages;
                if(priorPages.Length>0)
                    pages=pages.Concat(priorPages).OrderBy(p=>p.Local).DistinctBy(p=>p.Term).Take(2).ToArray();
                if(pages.Length==0 && config.ModelAnalysis && !config.Remote && turn.Live)
                    prompt=QuestionWebCache.WithPrimer(prompt,focus.Question);
            }
            if(pages.Length>0)
                prompt=ChatResearch.Ground(prompt,pages,focus.Question,config,focus.Long?focus.Context:"");
        }
        if(focus.Long && !prompt.NoEvidence && prompt.Direct.Length==0)
            prompt=prompt with {System=prompt.System+"只回答提炼出的实际问题，各子问都要覆盖。优先利用已给出的具体字段、标识和工具，不要换成假设的值。遵守发言里的限制、否定和最终更正。不要复述铺垫，不把假设说成项目成果。"};
        if(focus.Long && config.Scene==Scene.Technical && !prompt.NoEvidence && prompt.Direct.Length==0 &&
            Regex.IsMatch(focus.Question+" "+focus.Context,@"并发|竞态|重复|重试|幂等|一致性|concurren|duplicate|idempoten",RegexOptions.IgnoreCase))
            prompt=prompt with {System=prompt.System+"涉及写入去重时，先说如何用唯一约束或带条件的原子写入阻止并发重复，再说冲突处理和事务边界。仅靠事务内先查询再写入并不安全。"};
        if (turn.Revised && !prompt.NoEvidence && prompt.Direct.Length==0)
            prompt=prompt with { System=prompt.System+"本次问题包含同一人的续说，请结合后面的补充条件整体回答一次。如有改口，以最后明确更正的内容为准。" };
        return prompt;
    }

    private async Task Generate(Turn turn, Turn? retry=null)
    {
        var config = turn.Config!;
        turn.Config = null;
        active = turn;
        using var cancel = generation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var sw = Stopwatch.StartNew();
        turn.State = "正在生成";
        UpdateAnswer();
        void Delta(string part)
        {
            if (cancel.IsCancellationRequested) return;
            lock (turn.Buffer)
            {
                if (turn.Buffer.Length == 0) turn.First = sw.Elapsed;
                turn.Buffer.Append(part);
            }
        }
        try
        {
            // Short personal templates need no model, document lookup,
            // old dialogue or background request.
            if(turn.Question.Length<60 && turn.Context.Length<=240 &&
                PersonalReply.Frame(config,turn.Question,turn.Context) is {} directFrame)
            {
                Delta(directFrame);
                turn.State="填空稿 · 请补充真实资料";
                return;
            }
            var candidates=ConversationMemory.Snapshot(history,turn,retry,
                SharesRestored && turn.Scope==options.Scope ? currentChat.Reopened:null);
            using var read=TakeLive(turn,config,candidates);
            using var interrupt=cancel.Token.Register(()=>read?.Cancel());
            var plan=read?.Plan??await Task.Run(()=>PlanTurn(turn,config,candidates,cancel.Token),cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            var initialFrame=PersonalReply.Frame(config,plan.Focus.Question,plan.Focus.Context);
            if(initialFrame==null)StartQuestionWeb(turn,config,plan.Base,cancel.Token);
            var review=await AnalyzeTurn(turn,config,plan,cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            var focus=ApplyReview(plan.Focus,review,config.Remote);
            turn.LongInput=focus.Long;
            if(focus.Long)
            {
                turn.FocusQuestion=focus.Question;
                turn.FocusBackground=focus.Context;
                turn.Analyzed=review.Question.Length>0;
                if(current==turn)UpdateAnswer();
            }
            var frame=focus==plan.Focus?initialFrame:PersonalReply.Frame(config,focus.Question,focus.Context);
            if(frame!=null)
            {
                Delta(frame);
                turn.State = "填空稿 · 请补充真实资料";
            }
            else
            {
                var memory=plan.Memory;
                var prompt=focus==plan.Focus?plan.Base:await Task.Run(()=>
                    Questions.Build(config,focus.Question,focus.Context,memory?.Lookup),cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                prompt=BuildTurnPrompt(turn,config,focus,memory,prompt,read);
                if (prompt.NoEvidence)
                {
                    Delta("当前项目资料中没有找到与问题匹配的原文。可以补充文件，或在问题中写明项目、文件名或具体指标。");
                    turn.State = "未找到依据";
                    return;
                }
                turn.Reference = prompt.Reference;
                turn.PromptReady=true;
                if(turn.BeforePrompt is {} early)
                {
                    turn.BeforePrompt=null;
                    Supplement(turn,early);
                }
                if(prompt.Direct.Length>0)
                {
                    turn.Direct=true;
                    Delta(prompt.Direct);
                    turn.State="已完成";
                    return;
                }
                if (CheckFigures.Applies(config, focus.Question) || prompt.Facts.Length>0 && config.Project?.Files.Length>0)
                    turn.Figures = new CheckFigures(prompt.Facts);
                else if(config.Structured && prompt.Facts.Length==0)
                    turn.Measurements = new CheckFigures(turn.Question+"\n"+turn.Context);
                if (current == turn) UpdateAnswer();
                var (normal,smaller)=await Task.Run(()=>PrepareAnswer(prompt,config,plan,review,cancel.Token),cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                var sent=normal;
                if (config.Remote)
                {
                    if(await OnlineAnswer.AnswerWithFallbackAsync(config,normal.Request,smaller.Request,Delta,cancel.Token))
                    {
                        sent=smaller;
                        turn.InitialContext=normal.Excerpts;
                    }
                }
                else
                {
                    async Task Answer(Prompt request)
                    {
                        // Rebuild with the latest approved evidence and history first.
                        // A changed page or prompt invalidates even an exact transcript.
                        if(read?.Prediction is {} prediction && read.Request==request &&
                            !(prediction.IsCompletedSuccessfully && !prediction.Result))
                        {
#if VERIFICATION
                            turn.UsedDraft=true;
#endif
                            read.Attach(Delta);
                            turn.RefreshAnswer();
                            if(arriving==turn && turn.Readable)ShowTurn(turn);
                            else if(current==turn)UpdateAnswer();
                            if(await prediction)return;
                            cancel.Token.ThrowIfCancellationRequested();
                            if(turn.Buffer.Length>0)
                                throw new InvalidOperationException("本地模型中断了回答，请重新生成。");
                        }
                        read?.Cancel();
                        await brain.AnswerAsync(request.System,request.User,Delta,cancel.Token,config.Detailed?250:130);
                    }
                    try { await Answer(normal.Request); }
                    catch(LocalBrain.PromptTooLong) when(normal.Used>0 && turn.Buffer.Length==0)
                    {
                        // Only shorten optional history. Keep the full question
                        // and project evidence even if no history can fit.
                        cancel.Token.ThrowIfCancellationRequested();
                        sent=smaller;
                        try { await Answer(smaller.Request); }
                        catch(LocalBrain.PromptTooLong) when(smaller.Used>0 && turn.Buffer.Length==0)
                        {
                            cancel.Token.ThrowIfCancellationRequested();
                            sent=new(prompt);
                            await Answer(prompt);
                        }
                    }
                    isWarm = true;
                }
                cancel.Token.ThrowIfCancellationRequested();
                turn.UsedRounds=sent.Used;
                turn.CompressedRounds=sent.Condensed;
                turn.UsedContext=sent.Excerpts;
                if(review.Summary.Length>0 && sent.Excerpts.Contains(review.Summary,StringComparison.Ordinal))
                    turn.ModelSummary=review.Summary;
                turn.State = "已完成";
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { turn.State = "已停止"; }
        catch (Exception ex)
        {
            turn.State = "生成失败";
            turn.Error = ex is InvalidOperationException or FileNotFoundException or PlatformNotSupportedException or InvalidDataException
                ? ex.Message : "回答服务暂时不可用，请检查设置或重新生成。";
        }
        finally
        {
            turn.RefreshAnswer(true);
            CompleteQuestionWeb(turn);
            if (generation == cancel)
            {
                generation = null;
                active = null;
                if (!closing && arriving==turn) ShowTurn(turn);
                else if (!closing && current == turn) UpdateAnswer();
                if (!closing && pending.TryDequeue(out var next))
                {
                    BeginAnswer(next,true);
                }
                else if(!closing)
                {
                    ResumeLocalAnalysis();
                    ResumeLive();
                }
                if(!closing) TouchChat();
            }
        }
    }
    private void ShowTurn(Turn t)
    {
        arriving=null;
        if(current!=t && !swapping) TouchChat();
        current = t;
        StarterScroll.Visibility = Visibility.Collapsed;
        QuestionFrame.Visibility = AnswerTools.Visibility = Output.Visibility = Visibility.Visible;
        QuestionText.Text = t.DisplayQuestion;
        QuestionText.ToolTip = stealth ? null : Questions.Limit(t.Question,160);
        QuestionText.ScrollToHome();
        CopyLabel.Text = "\uE8C8";
        if (t.BeforeRevision==null) Output.ScrollToHome();
        UpdateAnswer();
    }
    private void UpdateAnswer()
    {
        if (current is not { } t) return;
        if(QuestionText.Text!=t.DisplayQuestion)
        {
            QuestionText.Text=t.DisplayQuestion;
            QuestionText.ScrollToHome();
        }
        bool generating = active == t;
        bool waiting = t.Config != null;
        bool retaining=t.BeforeRevision!=null;
        bool next=arriving!=null;
        var body = t.BeforeRevision ?? t.Answer;
        if (t.Error.Length > 0) body += (body.Length == 0 ? "" : "\n\n") + t.Error;
        if(stealth && t.Error.Length==0 && body.Length!=0) body=ReadingLines(body);
        if (Output.Text != body)
        {
            var offset = Output.VerticalOffset;
            var start = Output.SelectionStart;
            var length = Output.SelectionLength;
            Output.Text = body;
            Output.Select(Math.Min(start, body.Length), Math.Min(length, Math.Max(0, body.Length - start)));
            if (offset > 0) Output.ScrollToVerticalOffset(offset);
        }
        SetInk(Output, t.Error.Length > 0 ? "Danger" : "Ink");
        Working.Visibility = ShowWhen(body.Length == 0);
        Working.Text = waiting ? "等待前一个回答完成…" : generating ? (t.Phase.Length>0?t.Phase:t.Revised ? "已接上后半句，正在更新回答…" : t.Remote ? "正在等待模型服务响应…" : isWarm ? "正在组织回答…" : "首次加载本地模型，请稍候…") : t.State;
        CheckReference.Visibility = ShowWhen(!retaining && t.Reference.Length > 0);
        LabelInk(Status, t.Error.Length > 0 || t.MissingFigure ? "Danger" : "Muted");
        Status.Text = (t.MissingFigure && !generating ? "有数字待核对" : t.State) + (generating && pending.Count > 0 ? $"  ·  另有 {pending.Count} 个问题" : "");
        if (next) Status.Text="下一题准备中";
        else if (retaining) Status.Text=generating ? "更新中 · 暂显原答" : t.State+" · 仍为原答";
        else if (t.Revised && t.State=="已完成" && !t.MissingFigure) Status.Text="已更新回答";
        bool inspect=!next && !retaining && !stealth && !generating && !waiting &&
            (t.LongInput || t.AnalysisSource.Length>0 || t.UsedContext.Length>0 || t.InitialContext.Length>0);
        Status.Visibility=ShowWhen(!inspect && (t.State!="已完成" || t.MissingFigure || next || retaining || t.Revised));
        ViewContext.Visibility=ShowWhen(inspect);
        if(inspect)
        {
            if(!t.LongInput && t.AnalysisSource.Length>0 && t.ModelSummary.Length==0)
                Status.Text+=t.State=="已完成"?"  ·  原文筛选":"  ·  核对分析材料";
            if(t.LongInput)Status.Text+=t.Analyzed?"  ·  已提炼问题":"  ·  核对原话";
            if(t.ModelSummary.Length>0)Status.Text+="  ·  模型总结";
            if(t.UsedRounds>0)
                Status.Text+=$"  ·  参考 {t.UsedRounds} 轮"+(t.CompressedRounds==0?"":
                    t.CompressedRounds==t.UsedRounds?"要点":$"（含 {t.CompressedRounds} 轮要点）");
            else if(t.InitialContext.Length>0)Status.Text+="  ·  历史已省略，查看重试";
        }
        if ((next || retaining) && t.Error.Length==0) LabelInk(Status,"Sea");
        Status.ToolTip = next ? "已收到新问题，回答就绪后自动显示。" : retaining ? "当前显示的是补充前的回答。" :
            t.State == "已完成" ? $"首字用时 {t.First.TotalSeconds:0.00} 秒" : Status.Text;
        if(t.LiveHit && !stealth && !next && !retaining)Status.ToolTip+="\n收听期间已在本机预读，首字用时从转写定稿开始计算。";
        if(inspect)Status.ToolTip+=t.InitialContext.Length>0?"\n历史过长，已重试。点击查看两次发送的片段。":"\n点击核对原话、分析结果和参考的问答。";
        Copy.IsEnabled = !retaining && t.Answer.Length > 0;
        Retry.Visibility = ShowWhen(!generating && !waiting && !next);
        Retry.ToolTip=!stealth && options.UsesApi && !IncludeRetryContext(t)
            ?"将向当前 API 发送上方显示的问题。不会附上未授权的原始长发言和历史。":null;
        Interrupt.Visibility = ShowWhen(generating || waiting || next);
        ShowWebNote(t);
        EngineTag();
    }

    private static string ContextDetail(Turn turn)
    {
        string detail=turn.UsedContext.TrimEnd();
        if(turn.InitialContext.Length>0)
            detail="重试后用于回答的历史\n"+(detail.Length>0?detail:"未附带历史。")+
                "\n\n首次发送的历史（接口提示过长）\n"+turn.InitialContext.TrimEnd();
        var sections=new List<string>();
        if(turn.Live && turn.LongInput)sections.Add(turn.LiveHit?"已在收听时预读，模型结合以下语境直接回答。":"模型结合以下语境直接回答。");
        if(turn.LongInput)
        {
            sections.Add((turn.Analyzed?"模型提炼的问题":"从原话中筛选的问题")+"\n"+turn.DisplayQuestion);
            if(turn.FocusBackground.Length>0)sections.Add("回答时参考的背景和原话片段\n"+turn.FocusBackground);
        }
        if(detail.Length>0)sections.Add(turn.InitialContext.Length>0?detail:"本轮参考的对话\n"+detail);
        if(turn.AnalysisSource.Length>0)
        {
            string label=turn.ReusedReview?"复用上次分析，本次未重复发送":
                turn.Remote?"本轮 API 分析请求的材料":"本轮本地模型的分析材料";
            if(!turn.Analyzed && turn.ModelSummary.Length==0)
                label+="（未采用模型提炼的问题或摘要）";
            sections.Add(label+"\n"+turn.AnalysisSource.TrimEnd());
        }
        if(turn.LongInput)sections.Add("原始发言（供核对）\n"+
            (turn.Context.Length==0?"":turn.Context+"\n")+turn.Question);
        return string.Join("\n\n",sections);
    }

    private void ViewUsedContext(object sender,RoutedEventArgs e)
    {
        if(stealth || ViewContext.Visibility!=Visibility.Visible || current is not {} turn)return;
        string detail=ContextDetail(turn);
        if(detail.Length>0)ReadDialog.Open(this,"本轮问题和上下文",
            (turn.Remote?"本轮使用 API。":"本轮由本机生成回答。")+
            "提炼和总结可能有误，请对照原话，项目细节请核对资料。",[detail]);
    }

    private void ViewReference(object sender, RoutedEventArgs e)
    {
        if (current is not { Reference.Length: > 0 } turn) return;
        if(stealth) { PrivateReference(turn); return; }
        ReadDialog.Open(this,"核对资料",turn.Reference.Contains(ChatResearch.Marker) || turn.Reference.Contains(ChatResearch.LocalMarker)?
            "技术参考仅用于解释原理。内置参考未在线核实，项目实现、分工和指标以原文为准。":
            "本题生成时选中的原文，供核对数字和个人经历。以下文件名和位置仅在本机显示。",[turn.Reference]);
    }
    private void ShowHistory(object sender, RoutedEventArgs e)
    {
        if(stealth) { PrivateHistory(); return; }
        var menu = new ContextMenu { Style=(Style)FindResource("ActionMenu"), MaxHeight = Math.Min(Height * .7, 510), MaxWidth = Math.Min(ActualWidth - 32, 540), PlacementTarget = History, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var t in history.AsEnumerable().Reverse())
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = $"{t.Time:HH:mm:ss}    {Questions.Limit(t.DisplayQuestion.ReplaceLineEndings(" "), 42)}", TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Math.Min(430, ActualWidth - 130) },
                ToolTip = t.State + "\n" + Questions.Limit(t.Question, 160), IsChecked = t == current
            };
            item.Click += (_, _) => ShowTurn(t);
            menu.Items.Add(item);
        }
        History.ContextMenu = menu;
        menu.IsOpen = true;
    }
    private void StopAnswer(object sender, RoutedEventArgs e)
    {
        CancelLive();
        InvalidateLookup();
        if (lastSpoken?.Reply==(arriving ?? current)) lastSpoken=null;
        if (active == current || arriving!=null) generation?.Cancel();
        else if (current != null)
        {
            var remove = current;
            int n = pending.Count;
            while (n-- > 0)
            {
                var t = pending.Dequeue();
                if (t != remove) pending.Enqueue(t);
                else { t.State = "已取消"; t.Config = null; }
            }
            UpdateAnswer();
        }
    }
    private bool IncludeRetryContext(Turn t)=>options.UsesApi && currentChat.Reopened.Contains(t)?
        SharesRestored:t.Scope==options.Scope && (!options.UsesApi || t.Remote);

    private void RetryClick(object sender, RoutedEventArgs e)
    {
        if(current is not {} t)return;
        bool include=IncludeRetryContext(t);
        string text=!include && options.UsesApi?t.DisplayQuestion:t.Question;
        Ask(text,t.Source=="示例问题"?t.Source:"重新生成",include?t.Context:"",false,t.Demo,t);
    }
    private void PutQuestion(string text) { Input.Text = text; Input.Focus(); Input.SelectAll(); }
    private void EditQuestion(object sender, RoutedEventArgs e) { if (current != null) PutQuestion(current.Question); }
    private void AskClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Input.Text)) { Input.Focus(); return; }
        Ask(Input.Text, "手动提问", "");
        Input.Clear();
    }
    private void InputKeys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        AskClick(sender, e);
    }
    private void TextChanged(object sender, TextChangedEventArgs e)
    {
        if (InputHint == null) return;
        InputHint.Visibility = ShowWhen(Input.Text.Length == 0);
        if(!swapping) TouchChat();
    }
    private bool ClipboardText(string text)
    {
        try { Clipboard.SetText(text); return true; }
        catch (Exception) { Notify("剪贴板正被其他软件占用，请稍后重试。"); return false; }
    }
    private async void CopyClick(object sender, RoutedEventArgs e)
    {
        if (current == null || !ClipboardText(current.Answer)) return;
        CopyLabel.Text = "\uE73E";
        var v = ++scrollVersion;
        await Task.Delay(1700);
        if (!closing && v == scrollVersion) CopyLabel.Text = "\uE8C8";
    }
    internal string MakeExport()
    {
        var b = new StringBuilder().AppendLine("听答 · 本次会话").AppendLine($"导出于 {DateTime.Now:yyyy-MM-dd HH:mm:ss}").AppendLine().AppendLine("【转写】");
        foreach (var u in speech) b.AppendLine($"{u.When:HH:mm:ss}　{(u.Demo ? "[试用] " : "")}{u.Text}");
        b.AppendLine().AppendLine("【回答建议】");
        foreach (var t in history)
            b.AppendLine($"{t.Time:HH:mm:ss}　{t.Source}　{t.State}").AppendLine("问　" + t.Question).AppendLine("答　" + t.Answer).AppendLine();
        return b.ToString();
    }
    private void ExportLog(object sender, RoutedEventArgs e)
    {
        var save = new SaveFileDialog { Filter = "文本文件 (*.txt)|*.txt", FileName = $"听答-{DateTime.Now:yyyyMMdd-HHmmss}.txt" };
        if (save.ShowDialog(this) != true) return;
        try { File.WriteAllText(save.FileName, MakeExport(), new UTF8Encoding(true)); }
        catch (Exception) { Notify("无法保存记录，请选择有写入权限的位置。"); }
    }
    private void ClearClick(object sender, RoutedEventArgs e)
    {
        if (session != null) return;
        if (MessageBox.Show(this, "清除当前聊天的转写、问答和输入草稿？已添加的项目资料会保留。\n\n开启自动保存后，本机保存的这条聊天也会同步清空上述内容。", "清空会话", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        ResetSession();
    }
    internal void ResetSession(bool switching=false)
    {
        CancelLive();
        InvalidateLookup(!switching);
        WebCard.Visibility=Visibility.Collapsed;
        lastSpoken=null;
        arriving=null;
        previewingContinuation=waitingForSpeech=false;
        DraftBox.Visibility=Visibility.Collapsed;
        DraftText.ClearValue(TextBlock.TextProperty);
        DropPending();
        generation?.Cancel();
        generation = null;
        current = active = null;
        if(!switching)
        {
            speech.Clear(); history.Clear();
            currentChat.LastReview=null;
            currentChat.HistoryApiScope=null;
            currentChat.Reopened.Clear();
            if(!currentChat.Named) currentChat.Name="";
            currentChat.Selected=null;
            currentChat.Draft="";
            currentChat.Preparation=preparation==null?"":currentChat.Preparation;
            TouchChat();
        }
        Feed.Children.Clear();
        QuestionText.ToolTip=null;
        if(History.ContextMenu is {} menu) menu.IsOpen=false;
        scrollVersion++;
        History.ContextMenu = null;
        CheckReference.Visibility = Visibility.Collapsed;
        foreach(var box in new[]{QuestionText,Output,Input})
        {
            bool enabled=box.IsUndoEnabled;
            box.IsUndoEnabled=false;
            box.Clear();
            box.IsUndoEnabled=enabled;
        }
        Export.IsEnabled = Clear.IsEnabled = History.IsEnabled = false;
        UpdateHistoryCount();
        Intro.Visibility = StarterScroll.Visibility = Visibility.Visible;
        QuestionFrame.Visibility = AnswerTools.Visibility = Working.Visibility = Output.Visibility = Visibility.Collapsed;
        UpdateOptions(); AudioControls(); Notify();
        if(!switching && !swapping && !closing) FlushClearedChat();
    }
}
