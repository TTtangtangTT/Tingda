using System.IO;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    private CancellationTokenSource? preparation;
    private bool analyzingLocally;

    private void ChatDragOver(object sender,DragEventArgs e)
    {
        if(!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects=!stealth && !chatBusy && ChatOverlay.Visibility!=Visibility.Visible ?
            DragDropEffects.Copy : DragDropEffects.None;
        e.Handled=true;
    }
    private void ChatDrop(object sender,DragEventArgs e)
    {
        if(!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled=true;
        if(stealth || chatBusy || ChatOverlay.Visibility==Visibility.Visible ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        if(files.Length==0 || files.Any(Directory.Exists))
        {
            Notify("请直接拖入一个或多个文件。");
            return;
        }
        Configure(true,files);
    }
    private void CancelPreparation()
    {
        var work=preparation;
        preparation=null;
        if(analyzingLocally) currentChat.AutoAttempted=false;
        analyzingLocally=false;
        currentChat.Preparation="";
        work?.Cancel();
    }
    private void PrioritizeQuestion()
    {
        StopWebWarmup();
        currentChat.Reading.PrioritizeAnswer();
        editingProject?.ResearchPreview?.PrioritizeAnswer();
        // Local generation has a single worker. A live answer must never wait
        // behind a multi-document summary. A remote request is never retried here.
        if(!analyzingLocally) return;
        CancelPreparation();
        currentChat.Preparation="原文可查";
        UpdateChatBar();
    }
    private void PrimeOnly()
    {
        if(options.Project is not {} p || closing) return;
        var config=AnswerOptions(false);
        var token=lifetime.Token;
        _=Task.Run(()=>
        {
            try { (config.Project??p).Topics.Prepare(config.Project??p,config.Scene,config.Remote,token); }
            catch(OperationCanceledException) when(token.IsCancellationRequested) {}
        },token);
    }

    private void PrepareChat()
    {
        if(closing || options.Project==null || preparation!=null) return;
        var config=AnswerOptions(false);
        PrimeOnly();
        if(currentChat.AutoAttempted || config.Project!.Strict || options.Project.Summary.Length!=0 ||
           (!config.Remote && (active!=null || session!=null || !LocalBrain.Installed))) return;
        currentChat.AutoAttempted=true;
        StopWebWarmup();
        analyzingLocally=!config.Remote;
        currentChat.Preparation="正在整理概览";
        UpdateChatBar();
        var source=preparation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _=BuildSummary(currentChat,config,source);
    }

    private async Task BuildSummary(Chat chat,Options config,CancellationTokenSource source)
    {
        using(source)
        {
            bool Current()=>!closing && chat==currentChat && source==preparation &&
                !source.IsCancellationRequested && ReferenceEquals(options.Project,config.Project);
            try
            {
                var token=source.Token;
                var result=await Task.Run(()=>config.Project!.AnalyzeAsync(brain,config,token),token);
                if(!Current()) return;
                options=options with {Project=options.Project! with {Summary=result}};
                if(!config.Remote) isWarm=true;
                chat.Preparation="";
                TouchChat();
                RefreshStarterCaption();
            }
            catch(OperationCanceledException) when(source.IsCancellationRequested) {}
            catch(Exception e)
            {
                if(!Current()) return;
                chat.Preparation="概览未完成";
                var detail=e is InvalidOperationException or InvalidDataException or FileNotFoundException ?
                    e.Message : "可在「资料」中重试。";
                Notify("项目概览未完成，仍可检索原文。"+detail);
            }
            finally
            {
                if(source==preparation)
                {
                    preparation=null;
                    analyzingLocally=false;
                    ResumeLive();
                    UpdateChatBar();
                    WarmWebIfIdle();
                }
            }
        }
    }
    private void ResumeLocalAnalysis()
    {
        if(!closing && active==null && session==null && !currentChat.AutoAttempted && preparation==null &&
            !options.UsesApi && options.Project is {Strict:false,Summary.Length:0} && LocalBrain.Installed) PrepareChat();
    }
    private void ApplySettings(Options cfg,bool skipAuto=false,ChatResearch? research=null)
    {
        CancelLive();
        cfg=RememberAnswerService(cfg);
        if(cfg.Project?.Strict==true) cfg=cfg with {QuestionWeb=false};
        if(!cfg.QuestionWeb)cfg=cfg with {SmartTerms=false};
        if(cfg.Project==null || cfg.Project.Strict || !cfg.Remote) cfg=cfg with { AllowProjectApi=false };
        bool providerChanged=options.Remote!=cfg.Remote || options.Remote &&
            (options.Endpoint!=cfg.Endpoint || options.Key!=cfg.Key || options.Model!=cfg.Model);
        bool outboundChanged=options.UsesApi!=cfg.UsesApi;
        if(session is {Demo:false} listening && cfg.UsesApi && (providerChanged || outboundChanged))
        {
            // No pending ASR callback or unfinalized phrase from the previous
            // consent may go to a newly selected account or endpoint.
            audioVersion++;
            stopping=true;
            listening.Stop(discard:true);
            AudioControls();
            Notify("已更改外部接口的发送范围，收听已停止。请重新确认来源后开始收听。");
        }
        bool replaced=!ReferenceEquals(options.Project,cfg.Project);
        bool newMaterials=!ReferenceEquals(options.Project?.Topics,cfg.Project?.Topics);
        bool researchChanged=research!=null && !ReferenceEquals(research,currentChat.Reading);
        bool webChanged=cfg.QuestionWeb!=options.QuestionWeb || cfg.SmartTerms!=options.SmartTerms;
        if(webChanged || providerChanged || outboundChanged || replaced || researchChanged)
            InvalidateLookup(true);
        if(webChanged)
        {
            consented=false;
            // An opt-in applies to future speech, never to queued audio.
            if(cfg.QuestionWeb && session is {Demo:false} && !stopping &&
                !(providerChanged || outboundChanged || replaced || researchChanged))DiscardSpeechBoundary();
        }
        if(providerChanged || outboundChanged || replaced || researchChanged)
        {
            if(session is {Demo:false} && !stopping)DiscardSpeechBoundary();
            StopWebWarmup();
            CancelPreparation();
            DropPending();
            generation?.Cancel();
            if(providerChanged || outboundChanged) consented=false;
            cfg=cfg with { Scope=options.Scope+1 };
            currentChat.HistoryApiScope=null;
            currentChat.LastReview=null;
            if(newMaterials || options.Project?.Strict!=cfg.Project?.Strict)
                currentChat.Reopened.Clear();
            if(newMaterials || outboundChanged || providerChanged || options.Project?.Strict!=cfg.Project?.Strict)
                currentChat.AutoAttempted=false;
        }
        // A combined review is the only automatic paid request for this
        // application of the materials, including when its output is invalid.
        if(skipAuto || researchChanged && research!.IncludesOverview) currentChat.AutoAttempted=true;
        if(cfg.ModelAnalysis!=options.ModelAnalysis)
        {
            currentChat.LastReview=null;
            if(!cfg.ModelAnalysis)
            {
                DropPending();
                if(active?.State=="正在生成" && active.Answer.Length==0)generation?.Cancel();
            }
        }
        if(cfg!=options) lastSpoken=null;
        options=cfg;
        if(researchChanged)
        {
            AdoptResearch(research!);
            AdoptCombinedOverview();
        }
        var reading=currentChat.Reading;
        if(reading.Enabled && !reading.BelongsTo(options.Project))reading.Disable();
        if(reading.ReviewingRemote && (providerChanged || outboundChanged) && !researchChanged)reading.Pause();
        TouchChat();
        UpdateOptions();
        if(!stealth && CanUseRestored && (outboundChanged || providerChanged))
            Notify("恢复的问答暂未分享。要接着问，可在「聊天」中允许当前 API 参考恢复的问答。");
        if(current!=null) UpdateAnswer();
        if(options.Project!=null) PrepareChat();
        WarmWebIfIdle();
    }
}
