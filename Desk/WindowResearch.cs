using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    private IPublicSearch publicSearch=PublicSearch.Default;
    private ProjectWindow? editingProject;
    private CancellationTokenSource? readingWarmup;
    private (WebPage Page,bool Structured,bool Detailed)? prefetched;
    private ProjectWindow ProjectEditor()
    {
        var dialog=new ProjectWindow(options,brain,
            ()=>session==null && active==null && !closing && preparation==null,
            currentChat.Reading.Enabled);
        dialog.AttachResearch(currentChat.Reading,publicSearch,
            available:()=>session==null && active==null && !closing);
        editingProject=dialog;
        dialog.Closed+=(_,_)=>{if(editingProject==dialog)editingProject=null;};
        return dialog;
    }
    private void AdoptResearch(ChatResearch reading)
    {
        var previous=currentChat.Reading;
        if(previous==reading)return;
        previous.Changed-=ResearchUpdated;
        previous.Disable();
        currentChat.Reading=reading;
        ResumeWeb();
    }
    private void PauseWeb()
    {
        currentChat.Reading.Changed-=ResearchUpdated;
        StopWebWarmup();
        currentChat.Reading.Pause();
    }
    private void ResumeWeb()
    {
        currentChat.Reading.Changed+=ResearchUpdated;
        if(options.Project?.Strict==true)currentChat.Reading.Disable();
    }
    private void AdoptCombinedOverview()
    {
        var state=currentChat.Reading;
        if(!state.IncludesOverview || !options.UsesApi || options.Project is not {Strict:false} project ||
            !state.BelongsTo(project) || project.Summary.Length!=0)return;
        var summary=state.TakeOverview();
        if(summary.Length==0)return;
        options=options with {Project=project with {Summary=summary}};
        TouchChat();
    }
    private void ResearchUpdated()
    {
        if(closing)return;
        AdoptCombinedOverview();
        UpdateChatBar();
        UpdatePrivacyNote();
        RefreshStarterCaption();
        WarmWebIfIdle();
    }
    private void StopWebWarmup()
    {
        var old=readingWarmup;
        readingWarmup=null;
        prefetched=null;
        old?.Cancel();
    }
    private void WarmWebIfIdle()
    {
        if(closing || protectionLost || !currentChat.Reading.Enabled || options.UsesApi ||
            options.Project?.Strict==true || !LocalBrain.Installed)
        {
            StopWebWarmup();
            return;
        }
        if(active!=null || live!=null || preparation!=null || warming || session?.Demo==true || currentChat.Reading.Busy)return;
        var first=currentChat.Reading.Items.FirstOrDefault(x=>x.Pending || x.Page!=null)?.Page;
        if(first==null)return;
        var key=(first,stealth,options.Detailed);
        if(prefetched==key)return;
        StopWebWarmup();
        prefetched=key;
        var source=readingWarmup=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _=PrepareWebPrefix(ChatResearch.PreviewPrefix(first,AnswerOptions(false)),source);
    }
    private async Task PrepareWebPrefix(Prompt prompt,CancellationTokenSource source)
    {
        using(source)
        {
            try
            {
                // The native model holds one matching prefix. Never generate a
                // speculative answer or let background prefill delay a question.
                await Task.Delay(350,source.Token);
                if(active!=null || preparation!=null || warming || source!=readingWarmup)return;
                await brain.WarmupAsync(source.Token,prompt.System,prompt.User);
                if(!source.IsCancellationRequested)isWarm=true;
            }
            catch(OperationCanceledException) when(source.IsCancellationRequested) {}
            catch(Exception) { /* Optional acceleration. A real question reports model errors. */ }
            finally { if(source==readingWarmup)readingWarmup=null; }
        }
    }
    private void UpdatePrivacyNote()
    {
        var state=currentChat.Reading;
        bool web=options.QuestionWeb && options.Project?.Strict!=true;
        WebActive.Visibility=ShowWhen(web);
        FitAnswerHeader();
        if(web)
        {
            Privacy.Text=(options.UsesApi?"API · "+new Uri(options.Endpoint).Host:"本地回答")+
                (options.SmartTerms?"  ·  智能提词已开":"  ·  问答联网已开");
            Privacy.ToolTip=(options.SmartTerms?"当前模型可从定稿中选择新术语，可能误传内部名称。"+
                (options.UsesApi?"提词可能额外计费。":""):"定稿后按需查询公开技术术语。")+"检索站点可见术语或对应页面和 IP。"+
                (options.UsesApi?"问题、相关转写、授权资料、问答节选和技术参考会发送给当前 API。":"语音和模型生成留在本机。")+
                (state.Enabled?"已单独开启项目资料的联网分析。":"");
            return;
        }
        Privacy.Text=options.UsesApi?"API · "+new Uri(options.Endpoint).Host:
            state.Busy?"正在联网分析":options.Remote?"本聊天仅本机处理":"本机处理  ·  不保存录音";
        Privacy.ToolTip=options.UsesApi ?
            (state.Enabled?"问题、问答节选和要点、相关资料及技术参考发至 ":"本机转写  ·  问题、相关转写、问答节选和要点发至 ")+new Uri(options.Endpoint).Host :
            options.Project?.Strict==true?"本机摘取原文  ·  提问不发送到外部接口  ·  不保存录音":
            state.Busy?"本机问答  ·  正在联网分析项目资料  ·  不保存录音":
            state.Enabled?"本机问答  ·  提问不触发联网检索  ·  不保存录音":
            options.Remote?"本聊天未授权外部接口  ·  资料和问答仅在本机处理":
            "本地处理  ·  不保存录音  ·  回答仅供参考，请遵守会议规则";
    }
}
