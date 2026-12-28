using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class MainWindow
{
    // At most the last spoken line in this capture can be amended. The turn
    // reference distinguishes it from a manual question with identical text.
    private sealed record SpokenLine(Utterance Line, Turn? Reply, int Version, string LatestPart,
        int BackgroundStart, int ExtraGap=0, int Revisions=0);
    private SpokenLine? lastSpoken;
    private bool previewingContinuation,committingSpeech;

    private bool InSameExchange(int? gapMs, bool demo)
    {
        if (gapMs is not (>=0 and <=QuestionContinuation.MaxGapMs) ||
            lastSpoken is not { } last || last.Version!=audioVersion || last.Line.Demo!=demo ||
            last.Line.Scope!=options.Scope || last.ExtraGap+gapMs.Value>QuestionContinuation.MaxGapMs ||
            !ReferenceEquals(last.Line,speech.LastOrDefault())) return false;
        return last.Reply==null || (last.Reply==history.LastOrDefault() &&
            last.Reply.State is not ("已停止" or "已取消") && (demo || last.Reply.Topic==options.Scene));
    }

    private bool MayContinue(int? gapMs,bool demo) =>
        (demo || Policy!=AutoMode.Manual) && InSameExchange(gapMs,demo);

    private string? ProspectiveQuestion(string text, int? gapMs, bool demo, bool continuesCut=false)
    {
        if (!MayContinue(gapMs,demo) || lastSpoken is not { } last || last.Revisions>=6) return null;
        // Completed setup sentences belong in Context, not in one enormous
        // question heading. Keep their sentence boundaries and timestamps.
        if(last.Reply==null && !last.Line.IsQuestion && last.Line.Text[^1] is '。' or '.' or '！' or '!')return null;
        bool sameSentence=continuesCut && last.Reply!=null && last.Line.IsQuestion && !Questions.IsQuestion(text);
        return QuestionContinuation.TryJoin(last.Line.Text,text,last.ExtraGap+gapMs.GetValueOrDefault(),sameSentence);
    }

    // The preview and committed answer must agree about pauses, continuations,
    // previous context and repeated questions. Only AcceptFinal mutates the chat.
    private (Utterance Line, SpokenLine? Previous, int First, bool Answer) SpokenCandidate(
        string text,int? gapMs,bool demo,bool continuesCut)
    {
        var joined=ProspectiveQuestion(text,gapMs,demo,continuesCut);
        if(joined!=null && lastSpoken is {} earlier)
        {
            var revised=Questions.Segment(joined,earlier.Line.When,speech,demo,options.Scope,
                earlier.BackgroundStart,speech.Count-1,earlier.Line.IsQuestion || Questions.IsQuestion(text));
            return (revised,earlier,earlier.BackgroundStart,earlier.Reply!=null || demo ||
                Questions.ShouldAsk(revised,Policy,speech.Take(speech.Count-1)));
        }
        // The whole background belongs to a single capture, permission
        // scope, topic and question. Manual flush or restart has no gap.
        bool same=InSameExchange(gapMs,demo);
        int first=same && lastSpoken is {Line.IsQuestion:false} last &&
            !PhraseTiming.StartsNewTopic(text)?last.BackgroundStart:speech.Count;
        var u=Questions.Segment(text,DateTimeOffset.Now,speech,demo,options.Scope,first);
        bool answer=demo || Questions.ShouldAsk(u,Policy,same?speech:[]);
        return (u,null,first,answer);
    }

    internal void AcceptText(string text, bool demo=false, int? gapMs=null, bool continuesCut=false)
    {
        // Generate claims a matching draft synchronously before its first await.
        // A filler, duplicate, cancelled or queued turn never leaves one behind.
        committingSpeech=true;
        try { AcceptFinal(text,demo,gapMs,continuesCut); }
        finally { committingSpeech=false; CancelLive(); }
    }

    private void AcceptFinal(string text,bool demo,int? gapMs,bool continuesCut)
    {
        waitingForSpeech=previewingContinuation=false;
        DraftBox.Visibility=Visibility.Collapsed;
        DraftText.ClearValue(TextBlock.TextProperty);
        text=text.Trim();
        if (text.Length==0) return;
        if (MayContinue(gapMs,demo) && lastSpoken is { } prev &&
            (QuestionContinuation.IsFiller(text) || Questions.Normalize(text)==Questions.Normalize(prev.Line.Text)
                || Questions.Normalize(text)==Questions.Normalize(prev.LatestPart)))
        {
            // A hesitation/echo between clauses must not become the new anchor,
            // nor grant a fresh 30 seconds after each sound.
            lastSpoken=prev with {ExtraGap=prev.ExtraGap+gapMs.GetValueOrDefault()};
            ShowMiniLine(prev.Line.Text);
            return;
        }
        Intro.Visibility=Visibility.Collapsed;
        var (u,earlier,first,answer)=SpokenCandidate(text,gapMs,demo,continuesCut);
        if (earlier!=null)
        {
            var revised=u;
            AddTranscript(revised,true);
            Turn? reply=earlier.Reply;
            if (reply!=null)
                reply=ReviseAnswer(reply,revised);
            else if (answer)
                reply=Ask(revised.Text,demo?"音频试用":"会议提问",revised.Context,true,demo);
            // Bound repeated regenerations, not setup statements that have
            // never been submitted to a model.
            lastSpoken=new(revised,reply,audioVersion,text,earlier.BackgroundStart,
                Revisions:earlier.Reply==null?0:earlier.Revisions+1);
            return;
        }
        AddTranscript(u,false);
        var turn=answer ? Ask(u.Text,demo?"音频试用":"会议提问",u.Context,true,demo) : null;
        lastSpoken=QuestionContinuation.IsFiller(text)?null:new(u,turn,audioVersion,text,first);
    }

    private Turn ReviseAnswer(Turn previous, Utterance revised)
    {
        var cfg=AnswerOptions(previous.Demo);
        PrioritizeQuestion();
        InvalidateLookup();
        var replacement=new Turn(revised.Text,previous.Source,revised.Context,cfg,previous.Demo) {
            Revised=true, Live=session!=null, Time=previous.Time, SearchEpoch=searchEpoch
        };
        // Replace exactly one slot. Each generation owns a distinct buffer and
        // cancellation token; late callbacks cannot write into the successor.
        history[^1]=replacement;
        if (History.ContextMenu is { } menu) menu.IsOpen=false;
        History.ContextMenu=null;
        if (previous.Config!=null)
        {
            // Queued behind a different question: preserve its FIFO position and
            // do not interrupt a response to another question.
            int n=pending.Count;
            while (n-->0)
            {
                var item=pending.Dequeue();
                pending.Enqueue(item==previous?replacement:item);
            }
            previous.Config=null;
            if (current==previous) ShowTurn(replacement);
            return replacement;
        }
        if (previous==active)
        {
            var obsolete=generation;
            generation=null;
            active=null;
            obsolete?.Cancel();
        }
        if (current==previous)
        {
            string visible=previous.BeforeRevision ?? previous.Answer;
            if (visible.Length>0) replacement.BeforeRevision=visible;
            ShowTurn(replacement);
        }
        else if (arriving==previous)
        {
            arriving=replacement;
        }
        else if (current==null) ShowTurn(replacement);
        _=Generate(replacement);
        return replacement;
    }
}
