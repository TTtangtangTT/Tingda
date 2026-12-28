using System.Windows;
using System.Windows.Automation;

namespace EchoDesk;

public partial class MainWindow
{
    // The committed answer always has priority over optional research.
    private sealed class WebCheck(Turn turn,Chat chat,CancellationToken token):IDisposable
    {
        internal readonly Turn Turn=turn;
        internal readonly Chat Chat=chat;
        internal readonly CancellationTokenSource Stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        internal readonly TaskCompletionSource<bool> Uncertain=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationTokenSource? LocalPicker;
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
        _=ResearchQuestion(job,cfg,prompt.Facts,publicSearch);
    }

    private async Task ResearchQuestion(WebCheck job,Options cfg,string facts,IPublicSearch search)
    {
        using(job)
        {
            var ct=job.Stop.Token;
            var turn=job.Turn;
            string question=turn.Question;
            try
            {
                var plan=await Task.Run(()=>
                {
                    var terms=QuestionSearchTerms.Select(question,ct);
                    var missing=terms.Length>0 && QuestionSearchTerms.HasTechnicalIntent(question)
                        ? terms.Where(t=>!QuestionWebCache.Explained(t,facts)).ToArray():[];
                    return (terms,missing);
                },ct);
                if(!Owns(job))return;
                var cache=job.Chat.PublicPages;
                var reading=job.Chat.Reading;
                bool AlreadyRead(string t)=>reading.Items.Any(x=>string.Equals(x.Term,t,StringComparison.OrdinalIgnoreCase) &&
                    (x.Pending || x.Page is {Local:false}));
                bool smart=cfg.SmartTerms && options.SmartTerms;
                var cached=smart?cache.NewMatches(question):[];
                var pages=new WebPage?[2];
                bool tried=false,timedOut=false;
                void Busy()
                {
                    turn.Searching=true;
                    if(current==turn)ShowWebNote(turn);
                }
                async Task Fetch(string term,int index,SmartTermPlan? grant=null)
                {
                    if(!Owns(job) || AlreadyRead(term))return;
                    if(!cache.TryGet(term,out var page))
                    {
                        if(!QuestionSearchTerms.IsAllowed(term) && (!smart || grant?.Allows(term)!=true))return;
                        Busy();
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeout.CancelAfter(TimeSpan.FromSeconds(14));
                        var network=timeout.Token;
                        try
                        {
                            var hit=await Task.Run(()=>ReadTerm(search,term,network,grant),network).WaitAsync(network);
                            if(!Owns(job))return;
                            if(hit!=null && QuestionWebCache.Usable(hit,term))page=hit;
                        }
                        catch(OperationCanceledException) when(ct.IsCancellationRequested){return;}
                        catch(Exception){ /* Do not display raw transport failures. */ }
                        if(!Owns(job))return;
                        timedOut|=network.IsCancellationRequested;
                        page??=ConceptSource.For(term)?.Finish(term,null,"本次未取得可用的网页。");
                        cache.Put(term,page,grant);
                    }
                    if(!Owns(job))return;
                    tried=true;
                    pages[index]=page;
                    Supplement(turn,pages.OfType<WebPage>().ToArray());
                }
                // If the question mentions two familiar tools and a new one,
                // resolve the first immediately and reserve the other slot for
                // the new term. Fall back to the second tool if none is selected.
                int offset=Math.Min(plan.terms.Length,1);
                var seen=smart?cached.Concat(reading.Items.Where(x=>(x.Pending || x.Page is {Local:false}) &&
                    !QuestionSearchTerms.IsAllowed(x.Term) && SmartTermPlan.Mentions(question,x.Term))
                    .Select(x=>x.Term)).ToArray():[];
                async Task<(SmartTermPlan? Grant,string[] Terms)> Pick()
                {
                    if(!smart || cached.Length>=2-offset)return (null,[]);
                    var grant=await ChooseNewTerms(job,cfg,facts,seen);
                    if(grant==null || !Owns(job))return (null,[]);
                    var selected=grant.Terms.Where(t=>!cached.Contains(t,StringComparer.OrdinalIgnoreCase) &&
                        !AlreadyRead(t) && (job.Uncertain.Task is {IsCompletedSuccessfully:true,Result:true} ||
                            !QuestionWebCache.Explained(t,facts))).Take(2-offset-cached.Length).ToArray();
                    return (grant,selected);
                }
                var extra=Pick();
                async Task FixedTerms()
                {
                    if(plan.terms.Length==0)return;
                    var requested=plan.missing;
                    if(requested.Length==0)
                    {
                        if(!await job.Uncertain.Task.WaitAsync(ct) || !Owns(job))return;
                        requested=plan.terms;
                    }
                    var first=Fetch(requested[0],0);
                    if(requested.Length>1 && cached.Length==0 && (await extra).Terms.Length==0)
                        await Fetch(requested[1],1);
                    await first;
                }
                async Task ModelTerms()
                {
                    if(!smart || !Owns(job))return;
                    int start=offset;
                    // Previously authorized hits also cover a late page arriving
                    // while this question was being drafted. Never bill for them twice.
                    foreach(var term in cached.Take(2-start))
                        await Fetch(term,start++);
                    var (grant,selected)=await extra;
                    if(grant==null || !Owns(job))return;
                    await Task.WhenAll(selected.Select((t,i)=>Fetch(t,start+i,grant)));
                }
                // Known names never queue behind a model call. Both paths share
                // the same two result slots and cancellation scope.
                await Task.WhenAll(FixedTerms(),ModelTerms());
                if(Owns(job) && tried && pages.All(p=>p==null))
                    turn.WebText=timedOut?"网页响应超时":"暂未找到可靠来源";
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
            catch(Exception){ /* Optional research cannot fail an answer. */ }
            finally
            {
                if(check==job)
                {
                    check=null;
                    turn.Searching=false;
                    if(current==turn && !closing)ShowWebNote(turn);
                }
            }
        }
    }

    private async Task<SmartTermPlan?> ChooseNewTerms(WebCheck job,Options cfg,string facts,string[] cached)
    {
        var turn=job.Turn;
        var ct=job.Stop.Token;
        try
        {
            // Check for private labels locally, including a previous sentence
            // the recognizer may have put in context instead of the question.
            var prior=speech.Where(s=>s.Scope==turn.Scope && !s.Demo).Select(s=>s.Text)
                .Concat(history.Where(t=>t!=turn && !t.Demo && t.Scope==turn.Scope).Select(t=>t.Question)).ToArray();
            var request=await Task.Run(()=>SmartTermPlan.Create(turn.Question,turn.Context,cfg.Project,ct,prior),ct);
            if(request==null || !Owns(job) || request.CoveredBy(cached))return null;
            if(!QuestionSearchTerms.HasTechnicalIntent(turn.Question) || request.ExplainedBy(facts))
            {
                if(!await job.Uncertain.Task.WaitAsync(ct))return null;
            }
            // Wait for the first displayed API text or for the CPU decoder to
            // finish. Neither the answer nor any subsequent preview awaits this.
            await job.Ready.Task.WaitAsync(ct);
            if(!Owns(job) || !options.SmartTerms || cfg.Remote!=options.UsesApi ||
                (!cfg.Remote && (live!=null || active!=null || analyzingLocally || pending.Count>0)))return null;
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(cfg.Remote?10:8));
            if(!cfg.Remote)job.LocalPicker=limit;
            try
            {
                turn.Searching=true;
                if(current==turn)ShowWebNote(turn);
                var token=limit.Token;
                var text=new System.Text.StringBuilder();
                void Part(string fragment)
                {
                    if(text.Length<385)text.Append(fragment.AsSpan(0,Math.Min(385-text.Length,fragment.Length)));
                }
                var prompt=request.Request;
                if(cfg.Remote)await OnlineAnswer.SelectTermsAsync(cfg,prompt,Part,token);
                else await brain.AnswerAsync(prompt.System,prompt.User,Part,token,90);
                token.ThrowIfCancellationRequested();
                if(!Owns(job))return null;
                return request.Choose(text.ToString()).Length>0?request:null;
            }
            finally { job.LocalPicker=null; }
        }
        catch(OperationCanceledException){return null;}
        catch(Exception)
        {
            if(Owns(job) && turn.WebText.Length==0)turn.WebText="本次提词未完成";
            return null;
        }
    }

    private async Task<WebPage?> ReadTerm(IPublicSearch search,string term,CancellationToken ct,SmartTermPlan? grant)
    {
        // Hold the slot to actual completion even if an upstream handler
        // ignores cancellation. A new turn never waits on this semaphore.
        await lookupSlots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            if(!QuestionSearchTerms.IsAllowed(term) && grant?.Allows(term)!=true)return null;
            return await search.FindAsync(term,ct).ConfigureAwait(false);
        }
        finally { lookupSlots.Release(); }
    }

    private void CompleteQuestionWeb(Turn turn)
    {
        if(check is not {} job || job.Turn!=turn)return;
        if(turn.State!="已完成" || turn.Direct || turn.Error.Length!=0){InvalidateLookup();return;}
        job.Uncertain.TrySetResult(QuestionSearchTerms.IsUncertain(turn.Answer));
        job.Ready.TrySetResult();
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
