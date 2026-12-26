using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    private IPublicSearch publicSearch=PublicSearch.Default;
    private CancellationTokenSource? readingWarmup;
    private (WebPage Page,bool Structured,bool Detailed)? prefetched;
    private string[] WebTopics=>options.Project?.Topics.Public??[];
    private void OpenResearch(object sender,RoutedEventArgs e)
    {
        if(!CanChooseAnswerModel || compact)return;
        if(options.Project?.Strict==true)
        {
            Notify("「仅依据资料回答」已开启。如需联网检索，请先在「背景资料」中关闭该选项。");
            return;
        }
        CloseFloatingMenus();
        var dialog=new ResearchWindow(currentChat.Reading,publicSearch,WebTopics,options.UsesApi,ChangeWebScope){Owner=this};
        dialog.ShowDialog();
    }
    private void ChangeWebScope()
    {
        // Do not submit previously queued questions under a new permission.
        options=options with {Scope=options.Scope+1};
        lastSpoken=null;
        consented=false;
        if(currentChat.Reading.IncludeQuestions && session is {Demo:false} listening)
        {
            audioVersion++;
            stopping=true;
            listening.Stop(discard:true);
            AudioControls();
            Notify("已更改提问检索范围，收听已停止。请确认后重新开始收听。");
        }
        UpdateChatBar();
        UpdatePrivacyNote();
        RefreshStarterCaption();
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
        if(options.Project?.Strict==true) currentChat.Reading.Disable();
        else currentChat.Reading.Prepare(WebTopics,publicSearch);
    }
    private void ResearchUpdated()
    {
        RefreshWebBadge();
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
        if(active!=null || preparation!=null || warming || session?.Demo==true)return;
        var first=currentChat.Reading.Items.FirstOrDefault(x=>x.Pending!=null || x.Page!=null)?.Page;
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
    private void RefreshWebBadge()
    {
        if(WebSearchButton==null || closing)return;
        var state=currentChat.Reading;
        WebSearchButton.Visibility=ShowWhen(!compact && !stealth);
        bool direct=options.Project?.Strict==true;
        WebLabel.Text=!state.Enabled?"联网检索":state.Busy?"检索中…":
            state.Ready>0?$"网页 · {state.Ready}":state.Items.Count==0?"检索已开":"暂无结果";
        WebSearchButton.ToolTip=stealth?null:direct?"仅依据资料回答时不联网":
            state.Enabled?$"联网检索  ·  {state.Status}\n查看网页出处或关闭检索":
            "查询资料中的公开技术词，仅当前聊天有效。默认不联网。";
        SetBack(WebSearchButton,state.Enabled?"Wash":"TransparentBrush");
        SetInk(WebSearchButton,state.Enabled?"Sea":"ButtonInk");
        System.Windows.Automation.AutomationProperties.SetName(WebSearchButton,"联网检索，"+state.Status);
    }
    private void UpdatePrivacyNote()
    {
        var state=currentChat.Reading;
        string web=state.Enabled?(state.IncludeQuestions?"资料及问题的公开术语可联网查询":"已开启术语检索"):"";
        Privacy.Text=options.UsesApi ?
            (state.Enabled?"问题和相关片段（含网页）发至 ":"语音在本机转写  ·  问题及相关文字会发送至 ")+new Uri(options.Endpoint).Host :
            options.Project?.Strict==true?"本机摘取原文  ·  提问不发送到外部接口  ·  不保存录音":
            state.Enabled?"本机问答  ·  "+web+"  ·  不保存录音":
            options.Remote?"本聊天未授权外部接口  ·  资料和问答仅在本机处理":
            "本地处理  ·  不保存录音  ·  回答仅供参考，请遵守会议规则";
    }
}
