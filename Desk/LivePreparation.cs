using System.Text;

namespace EchoDesk;

public partial class MainWindow
{
    // One replaceable, in-memory preview. It is never a chat turn, a database
    // write or a network request. Only the final, matching question can claim it.
    private LiveRead? live;
    private CancellationTokenSource? prefixStop;
    private Task? prefixWork;
    private (string System,string User)? primedSpeech;
#if VERIFICATION
    private bool LivePrepared => live?.Plan!=null;
#endif

    private sealed class LiveRead(Chat owner,int version,AutoMode policy,Turn preview,Prior[] rows,
        CancellationToken lifetime) : IDisposable
    {
        private readonly CancellationTokenSource stop=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        private readonly StringBuilder held=new();
        private Action<string>? forward;
        internal CancellationToken Token=>stop.Token;
        internal TurnPlan? Plan;
        internal Prompt? Request;
        internal WebPage[]? PublicPages;
        internal Task<bool>? Prediction;
        internal bool Stable,Priming;
        internal (string Text,int? Gap,bool Demo,bool Cut,bool Endpoint) Source;
#if VERIFICATION
        internal string HeldText { get { lock(held)return held.ToString(); } }
#endif
        internal bool Fits(Chat chat,int capture,AutoMode mode,Turn turn,Options cfg,Prior[] history)=>
            chat==owner && capture==version && mode==policy && preview.Config==cfg &&
            ReferenceEquals(preview.Config?.Project,cfg.Project) && preview.Demo==turn.Demo &&
            preview.Revised==turn.Revised && preview.Question==turn.Question &&
            preview.Context==turn.Context && rows.AsSpan().SequenceEqual(history);

        // The native decoder calls this on a worker. Attach drains everything
        // under the same lock so the first live token cannot overtake the draft.
        internal void Push(string part)
        {
            lock(held)
            {
                if(forward==null)held.Append(part);
                else forward(part);
            }
        }

        internal void Attach(Action<string> delta)
        {
            lock(held)
            {
                if(held.Length>0)delta(held.ToString());
                held.Clear();
                forward=delta;
            }
        }

        internal void Cancel()=>stop.Cancel();
        public void Dispose()
        {
            stop.Cancel();
            stop.Dispose();
        }
    }

    private void CancelLive()
    {
        DropPreview();
        primedSpeech=null;
        prefixStop?.Cancel();
    }

    private void DropPreview()
    {
        var previous=live;
        live=null;
        previous?.Dispose();
    }

    private void PrepareStable(string text,int? gapMs,bool demo,bool continuesCut)=>
        PrepareLive(text,gapMs,demo,continuesCut,true);

    private void PrepareLive(string text,int? gapMs,bool demo,bool continuesCut,bool stable)
    {
        text=text.Trim();
        if(session==null || !running || stopping || closing || protectionLost || (!demo && Policy==AutoMode.Manual) ||
            text.Length<2 || QuestionContinuation.IsFiller(text))
        {
            CancelLive();
            return;
        }
        var cfg=AnswerOptions(demo);
        // Give new speech the local decoder immediately, before finalization.
        check?.LocalPicker?.Cancel();
        if(!cfg.ModelAnalysis || cfg.Project?.Strict==true || !cfg.Remote && !LocalBrain.Installed)
        {
            CancelLive();
            return;
        }
        var (line,earlier,_,answer)=SpokenCandidate(text,gapMs,demo,continuesCut);
        bool revised=earlier?.Reply!=null;
        var preview=new Turn(line.Text,demo?"音频试用":"会议提问",line.Context,cfg,demo){Live=true,Revised=revised};
        var rows=ConversationMemory.Snapshot(history,preview,null,
            SharesRestored && preview.Scope==options.Scope?currentChat.Reopened:null,history.Count-(revised?1:0));
        bool ready=stable && answer && (revised || PhraseTiming.WaitMs(line.Text)<=2200);
        if(live is {} same && same.Fits(currentChat,audioVersion,Policy,preview,cfg,rows))
        {
            if(stable)same.Source=(text,gapMs,demo,continuesCut,true);
            if(ready)
            {
                same.Stable=true;
            }
            RunPrepared(same,cfg);
            return;
        }
        // Keep an already running, output-free prefix batch across ordinary
        // ASR updates. Aborting a native batch clears the entire token cache.
        DropPreview();
        var next=live=new LiveRead(currentChat,audioVersion,Policy,preview,rows,lifetime.Token) {
            Stable=ready, Source=(text,gapMs,demo,continuesCut,stable)
        };
        _=ReadAhead(next,preview,cfg,rows);
    }

    private async Task ReadAhead(LiveRead read,Turn turn,Options cfg,Prior[] rows)
    {
        var ct=read.Token;
        try
        {
            var plan=await Task.Run(()=>PlanTurn(turn,cfg,rows,ct),ct);
            if(live!=read || ct.IsCancellationRequested)return;
            read.Plan=plan;
            // No speculative API requests. Previous answers, project analyses
            // and model loading retain ownership of the single CPU decoder.
            if(cfg.Remote ||
                PersonalReply.Frame(cfg,turn.Question,turn.Context)!=null ||
                PersonalReply.Frame(cfg,plan.Focus.Question,plan.Focus.Context)!=null)return;
            var prompt=BuildTurnPrompt(turn,cfg,plan.Focus,plan.Memory,plan.Base,read);
            if(prompt.NoEvidence || prompt.Direct.Length>0)return;
            var normal=await Task.Run(()=>PrepareAnswer(prompt,cfg,plan,SemanticReview.Empty,ct).Normal,ct);
            if(live!=read || ct.IsCancellationRequested)return;
            read.Request=normal.Request;
            RunPrepared(read,cfg);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
        catch(Exception)
        {
            // Pre-reading is optional. The normal answer path reports any
            // persistent model/configuration failure against the confirmed text.
            if(live==read)CancelLive();
        }
    }

    private void ResumeLive()
    {
        // A first utterance can precede model loading or the previous answer.
        // Re-evaluate the current history and authorization before starting.
        if(live is not {} snapshot || active!=null || closing)return;
        var s=snapshot.Source;
        PrepareLive(s.Text,s.Gap,s.Demo,s.Cut,s.Endpoint);
    }

    private void RunPrepared(LiveRead read,Options cfg)
    {
        if(live!=read || cfg.Remote || !isWarm || active!=null || analyzingLocally || read.Request==null)return;
        StopWebWarmup();
        if(read.Stable)StartDraft(read,cfg);
        else if(!read.Priming)
        {
            read.Priming=true;
            _=PrimeSpeech(read,read.Request,read.Token);
        }
    }

    private async Task PrimeSpeech(LiveRead read,Prompt prompt,CancellationToken ct)
    {
        try { await PrimeCore(read,prompt,ct); }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
        catch(Exception) { if(live==read)primedSpeech=null; }
    }

    private async Task PrimeCore(LiveRead read,Prompt prompt,CancellationToken ct)
    {
        // Coalesce previews. Never queue a backlog behind a long project prompt.
        // The decoder retains only the exact matching token prefix. This step
        // never emits text; a draft is generated only on a stable endpoint.
        if(prefixWork is {} previous)
        {
            try { await previous.WaitAsync(ct); }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested) { }
        }
        if(live!=read || read.Stable || active!=null || ct.IsCancellationRequested)return;
        using var stop=prefixStop=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        try
        {
            // Shorter prefix requests truncate the decoder cache. Start past
            // the shared part instead of re-reading the same document per word.
            int offset=0;
            if(primedSpeech is {} warm && warm.System==prompt.System)
            {
                while(offset<Math.Min(warm.User.Length,prompt.User.Length) &&
                      warm.User[offset]==prompt.User[offset])offset++;
                if(offset==prompt.User.Length)return;
            }
            while(live==read && !read.Stable && !ct.IsCancellationRequested)
            {
                // Limit speculative work after a revision to one short chunk.
                offset=Math.Min(prompt.User.Length,offset+96);
                if(offset<prompt.User.Length && char.IsLowSurrogate(prompt.User[offset]))offset++;
                prefixWork=PrimeSlice(prompt.System,prompt.User[..offset],stop);
                await prefixWork;
                if(offset==prompt.User.Length)break;
            }
        }
        finally
        {
            if(prefixStop==stop) { prefixWork=null; prefixStop=null; }
        }
    }

    private async Task PrimeSlice(string system,string user,CancellationTokenSource owner)
    {
        await brain.WarmupAsync(owner.Token,system,user);
        if(prefixStop==owner && !owner.IsCancellationRequested)primedSpeech=(system,user);
    }

    private void StartDraft(LiveRead read,Options cfg)
    {
        if(live!=read || !read.Stable || cfg.Remote || read.Request is not {} request ||
            read.Prediction!=null || active!=null || analyzingLocally || !isWarm)return;
        primedSpeech=null;
        read.Prediction=Decode();
        async Task<bool> Decode()
        {
            try
            {
                await brain.AnswerAsync(request.System,request.User,read.Push,read.Token,cfg.Detailed?250:130);
                return true;
            }
            catch(Exception) { return false; } // Observed even if the phrase is abandoned.
        }
    }

    private LiveRead? TakeLive(Turn turn,Options cfg,Prior[] rows)
    {
        // A queued older question cannot consume or cancel the next preview.
        if(!committingSpeech)return null;
        if(turn.Live && live is {Plan:not null} read && running && !stopping && !closing && !protectionLost &&
            read.Fits(currentChat,audioVersion,Policy,turn,cfg,rows))
        {
            live=null;
            // A matching answer may be waiting on this last bounded batch.
            // Subsequent events belong to new speech, not to the accepted job.
            prefixStop=null;
            prefixWork=null;
            primedSpeech=null;
            turn.LiveHit=true;
            return read;
        }
        CancelLive();
        return null;
    }
}
