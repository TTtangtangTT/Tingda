using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class MainWindow
{
    // At most the last spoken line in this capture can be amended. The turn
    // reference distinguishes it from a manual question with identical text.
    private sealed record SpokenLine(Utterance Line, Turn? Reply, int Version, string LatestPart, int ExtraGap=0, int Revisions=0);
    private SpokenLine? lastSpoken;
    private bool previewingContinuation;

    private bool MayContinue(int? gapMs, bool demo)
    {
        if (gapMs is not (>=0 and <=QuestionContinuation.MaxGapMs) || (!demo && Policy==AutoMode.Manual) ||
            lastSpoken is not { } last || last.Version!=audioVersion || last.Line.Demo!=demo ||
            last.Line.Scope!=options.Scope || last.ExtraGap+gapMs.Value>QuestionContinuation.MaxGapMs ||
            !ReferenceEquals(last.Line,speech.LastOrDefault())) return false;
        return last.Reply==null || (last.Reply==history.LastOrDefault() &&
            last.Reply.State is not ("已停止" or "已取消") && (demo || last.Reply.Topic==options.Scene));
    }

    private string? ProspectiveQuestion(string text, int? gapMs, bool demo)
    {
        if (!MayContinue(gapMs,demo) || lastSpoken is not { } last || last.Revisions>=6) return null;
        return QuestionContinuation.TryJoin(last.Line.Text,text,last.ExtraGap+gapMs.GetValueOrDefault());
    }

    internal void AcceptText(string text, bool demo=false, int? gapMs=null)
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
        var joined=ProspectiveQuestion(text,gapMs,demo);
        if (joined!=null && lastSpoken is { } earlier)
        {
            var revised=earlier.Line with {
                Text=joined, IsQuestion=earlier.Line.IsQuestion || Questions.IsQuestion(joined) || Questions.IsQuestion(text)
            };
            AddTranscript(revised,true);
            Turn? reply=earlier.Reply;
            if (reply!=null)
                reply=ReviseAnswer(reply,revised);
            else if (demo || Questions.ShouldAsk(revised,Policy,speech.Take(speech.Count-1)))
                reply=Ask(revised.Text,demo?"音频试用":"会议提问",revised.Context,true,demo);
            lastSpoken=new(revised,reply,audioVersion,text,Revisions:earlier.Revisions+1);
            return;
        }
        var u=Questions.Segment(text,DateTimeOffset.Now,speech,demo,options.Scope);
        bool answer=demo || Questions.ShouldAsk(u,Policy,speech);
        AddTranscript(u,false);
        var turn=answer ? Ask(u.Text,demo?"音频试用":"会议提问",u.Context,true,demo) : null;
        lastSpoken=(!demo && Policy==AutoMode.Manual) || QuestionContinuation.IsFiller(text)
            ? null : new(u,turn,audioVersion,text);
    }

    private Turn ReviseAnswer(Turn previous, Utterance revised)
    {
        var cfg=AnswerOptions(previous.Demo);
        PrioritizeQuestion();
        var replacement=new Turn(revised.Text,previous.Source,revised.Context,cfg,previous.Demo) {
            Revised=true, Time=previous.Time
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
