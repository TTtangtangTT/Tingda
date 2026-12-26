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
                    e.Message : "可在背景资料中重试。";
                Notify("项目概览未完成，仍可检索原文。"+detail);
            }
            finally
            {
                if(source==preparation)
                {
                    preparation=null;
                    analyzingLocally=false;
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
    private void ApplySettings(Options cfg,bool skipAuto=false)
    {
        cfg=RememberAnswerService(cfg);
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
        if(providerChanged || outboundChanged || replaced)
        {
            StopWebWarmup();
            CancelPreparation();
            DropPending();
            generation?.Cancel();
            if(providerChanged || outboundChanged) consented=false;
            cfg=cfg with { Scope=options.Scope+1 };
            if(newMaterials || outboundChanged || providerChanged || options.Project?.Strict!=cfg.Project?.Strict)
                currentChat.AutoAttempted=false;
        }
        if(skipAuto) currentChat.AutoAttempted=true;
        if(cfg!=options) lastSpoken=null;
        options=cfg;
        if(options.Project?.Strict==true)currentChat.Reading.Disable();
        else if(newMaterials)currentChat.Reading.Replace(WebTopics,publicSearch);
        TouchChat();
        UpdateOptions();
        if(current!=null) UpdateAnswer();
        if(options.Project!=null) PrepareChat();
        WarmWebIfIdle();
    }
}
