using System.Windows;
using System.Windows.Automation;

namespace EchoDesk;

public partial class MainWindow
{
    // Only a committed question can own a lookup. It has no ownership of the
    // decoder, answer buffer, send queue, or model request timeout.
    private sealed class WebCheck(Turn turn,Chat chat,CancellationToken token):IDisposable
    {
        internal readonly Turn Turn=turn;
        internal readonly Chat Chat=chat;
        internal readonly CancellationTokenSource Stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        internal readonly TaskCompletionSource<bool> Uncertain=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Dispose()=>Stop.Dispose();
    }

    private WebCheck? check;
    private long searchEpoch;
    private readonly SemaphoreSlim lookupSlots=new(2,2);

    private void InvalidateLookup(bool clear=false)
    {
        searchEpoch++;
        if(clear)currentChat.PublicPages.Clear();
        var job=check;
        check=null;
        if(job==null)return;
        job.Stop.Cancel();
        job.Turn.Searching=false;
        if(!closing && current==job.Turn)ShowWebNote(job.Turn);
    }

    private bool Owns(WebCheck job)=>job==check && !job.Stop.IsCancellationRequested &&
        !closing && !protectionLost && job.Chat==currentChat && job.Turn.SearchEpoch==searchEpoch &&
        options.QuestionWeb && options.Project?.Strict!=true && options.Scope==job.Turn.Scope &&
        history.LastOrDefault()==job.Turn;

    private void StartQuestionWeb(Turn turn,Options cfg,Prompt prompt,CancellationToken ct)
    {
        if(!cfg.QuestionWeb || !options.QuestionWeb || turn.Demo || turn.DirectOnly || prompt.NoEvidence ||
            prompt.Direct.Length>0 || turn.SearchEpoch!=searchEpoch || turn.Source=="示例问题" ||
            !cfg.Remote && !LocalBrain.Installed ||
            turn.Scope!=options.Scope || closing || stopping || protectionLost || ct.IsCancellationRequested ||
            turn.Live && (Policy==AutoMode.Manual || session==null) || history.LastOrDefault()!=turn)return;
        var job=check=new WebCheck(turn,currentChat,ct);
        _=ResearchQuestion(job,turn.Question,prompt.Facts,publicSearch);
    }

    private async Task ResearchQuestion(WebCheck job,string question,string facts,IPublicSearch search)
    {
        using(job)
        {
            var ct=job.Stop.Token;
            try
            {
                // A malformed long input or a slow matcher cannot block UI,
                // change the question, or delay the first streamed answer.
                var plan=await Task.Run(()=>
                {
                    var terms=QuestionSearchTerms.Select(question,ct);
                    var missing=terms.Length>0 && QuestionSearchTerms.HasTechnicalIntent(question)
                        ? terms.Where(t=>!QuestionWebCache.Explained(t,facts)).ToArray():[];
                    return (terms,missing);
                },ct);
                if(!Owns(job) || plan.terms.Length==0)return;
                var requested=plan.missing;
                if(requested.Length==0)
                {
                    // No model probe. Only use an uncertainty signal from the
                    // existing answer, and only terms selected from the question.
                    if(!await job.Uncertain.Task.WaitAsync(ct) || !Owns(job))return;
                    requested=plan.terms;
                }
                var cache=job.Chat.PublicPages;
                var reading=job.Chat.Reading;
                requested=requested.Where(t=>QuestionSearchTerms.IsAllowed(t) &&
                    !reading.Items.Any(x=>x.Term==t && (x.Pending || x.Page is {Local:false}))).Take(2).ToArray();
                if(requested.Length==0)return;
                job.Turn.Searching=true;
                if(current==job.Turn)ShowWebNote(job.Turn);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(14));
                var network=timeout.Token;
                var pages=new WebPage?[requested.Length];
                async Task Fetch(string term,int index)
                {
                    if(!Owns(job))return;
                    if(!cache.TryGet(term,out var page))
                    {
                        try
                        {
                            var hit=await Task.Run(()=>ReadTerm(search,term,network),network).WaitAsync(network);
                            if(!Owns(job))return;
                            if(hit!=null && QuestionWebCache.Usable(hit,term))page=hit;
                        }
                        catch(OperationCanceledException) when(ct.IsCancellationRequested){return;}
                        catch(Exception){ /* No service errors or response data in the answer. */ }
                        if(!Owns(job))return;
                        page??=ConceptSource.For(term)?.Finish(term,null,"本次未取得可用的网页。");
                        cache.Put(term,page);
                    }
                    if(!Owns(job))return;
                    pages[index]=page;
                    // Publish independent hits immediately, even when the other
                    // site is slow. Keep a deterministic order for comparisons.
                    Supplement(job.Turn,pages.OfType<WebPage>().ToArray());
                }
                await Task.WhenAll(requested.Select(Fetch));
                if(Owns(job) && pages.All(p=>p==null))
                    job.Turn.WebText=network.IsCancellationRequested?"网页响应超时":"暂未找到可靠来源";
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
            catch(Exception){ /* Optional research cannot fail an answer. */ }
            finally
            {
                if(check==job)
                {
                    check=null;
                    var turn=job.Turn;
                    turn.Searching=false;
                    if(current==turn && !closing)ShowWebNote(turn);
                }
            }
        }
    }

    private async Task<WebPage?> ReadTerm(IPublicSearch search,string term,CancellationToken ct)
    {
        // Hold the slot to actual completion even if an upstream handler
        // ignores cancellation. A new turn never waits on this semaphore.
        await lookupSlots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            if(!QuestionSearchTerms.IsAllowed(term))return null;
            return await search.FindAsync(term,ct).ConfigureAwait(false);
        }
        finally { lookupSlots.Release(); }
    }

    private void CompleteQuestionWeb(Turn turn)
    {
        if(check is not {} job || job.Turn!=turn)return;
        if(turn.State!="已完成" || turn.Direct || turn.Error.Length!=0){InvalidateLookup();return;}
        job.Uncertain.TrySetResult(QuestionSearchTerms.IsUncertain(turn.Answer));
    }

    private void Supplement(Turn turn,WebPage[] pages)
    {
        if(!turn.PromptReady)turn.BeforePrompt=pages;
        // A late hit is a labelled reading aid, not a retroactive citation for
        // what the model already said. No second answer request or history edit.
        var late=pages.Where(p=>!turn.Reference.Contains((p.Local?ChatResearch.LocalMarker:ChatResearch.Marker)+p.Term+" · ",StringComparison.Ordinal)).ToArray();
        if(late.Length==0)
        {
            turn.WebLabel=turn.WebText=turn.WebReference="";
            if(current==turn)ShowWebNote(turn);
            return;
        }
        static string Detail(WebPage p)
        {
            string summary=p.Primer.Length>0?p.Primer:p.Excerpt;
            string subject=p.Related?p.Topic+"（基础概念）":p.Term;
            return subject+"  "+Questions.Limit(summary.ReplaceLineEndings(" ").Trim(),118);
        }
        turn.WebText=string.Join("\n",late.Select(Detail));
        turn.WebLabel=late.All(p=>p.Local)?"内置参考":late.All(p=>!p.Local)?"网页补充":"补充参考";
        turn.WebReference=string.Join("\n\n",late.Select(p=>ChatResearch.Citation(p)));
        if(current==turn)ShowWebNote(turn);
    }

    private void FitReadingSpace()
    {
        // Base the limits on the whole panel, never on the remaining answer
        // height. Growing the answer must not make the controls oscillate.
        double height=AnswerPanel.ActualHeight;
        bool low=height<405, medium=height<490;
        bool tight=stealth || low;
        QuestionFrame.Padding=tight?new(8,4,3,4):new(14,11,7,12);
        double leading=(double)FindResource("QuestionLeading");
        int lines=low?1:stealth || medium?2:3;
        QuestionText.MaxHeight=leading*lines+2;
        Input.MaxLines=low?1:stealth || medium?2:4;
        Output.Margin=tight?new(12,5,6,2):new(21,12,12,4);
        Composer.Padding=tight?new(8,4,5,4):new(11,9,10,9);
    }

    private void AnswerBodyResized(object sender,SizeChangedEventArgs e)
    {
        // Text and sources share a bounded area. Preserve reading space even
        // when the user enlarges the type, expands the editor or shrinks the window.
        var room=e.NewSize.Height;
        bool low=room<168;
        WebNote.MaxHeight=low?20:stealth || room<207?40:60;
        WebCard.Padding=low?new(7,2,7,2):new(10,8,10,8);
        WebCard.Margin=stealth?new(10,2,10,1):low?new(18,1,18,1):new(18,4,18,2);
    }

    private void ShowWebNote(Turn turn)
    {
        bool blocked=turn.BeforeRevision!=null || protectionLost;
        bool ready=turn.WebReference.Length!=0;
        WebCard.Visibility=ShowWhen(!blocked && (turn.WebText.Length>0 || turn.Searching));
        if(WebCard.Visibility!=Visibility.Visible){WebNote.Text=WebBadge.Text="";return;}
        string label=ready?turn.WebLabel:"问答联网";
        string note=turn.WebText.Length!=0?turn.WebText:"正在查阅公开资料…";
        WebBadge.Text=label;
        WebNote.Text=note;
        WebArrow.Visibility=ShowWhen(ready);
        WebCard.IsHitTestVisible=WebCard.Focusable=ready;
        WebCard.ToolTip=!stealth && ready?"查看补充参考和出处":null;
        AutomationProperties.SetName(WebCard,label+"，"+note);
    }

    private void ViewWebNote(object sender,RoutedEventArgs e)
    {
        if(protectionLost || current is not {WebReference.Length:>0,BeforeRevision:null} t)return;
        const string help="单独列出的技术参考，未用于改写原回答。项目事实和数据请核对原文。";
        if(stealth)ShowPrivateSheet("补充参考",help+"\n\n"+t.WebReference);
        else ReadDialog.Open(this,"补充参考",help,[t.WebReference]);
    }

    private void StopQuestionWeb(object sender,RoutedEventArgs e)
    {
        if(!options.QuestionWeb || closing || protectionLost)return;
        ApplySettings(options with {QuestionWeb=false},skipAuto:true);
    }
}
