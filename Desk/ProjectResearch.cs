using System.Windows;
using System.Windows.Automation;

namespace EchoDesk;

public partial class ProjectWindow
{
    private ChatResearch? appliedResearch,draftResearch;
    private IPublicSearch searchProvider=PublicSearch.Default;
    private ResearchPlanner.Reader? reviewSource;
    private bool hasLocalReader=LocalBrain.Installed;
    private Func<bool>? canReview;
    private bool CanReview=>canReview?.Invoke()??idle();
    private bool restartDraft;
    internal ChatResearch? ResearchPreview=>draftResearch;

    // Editing a project must never mutate the applied chat. Reuse the existing
    // pages by reference only while the immutable source texts are the same.
    internal void AttachResearch(ChatResearch previous,IPublicSearch provider,
        ResearchPlanner.Reader? reader=null,bool? localReader=null,Func<bool>? available=null)
    {
        canReview=available;
        appliedResearch=previous;
        searchProvider=provider;
        hasLocalReader=localReader??LocalBrain.Installed;
        reviewSource=reader;
        RefreshResearch();
    }
    private void DetachPreview(bool discard)
    {
        if(draftResearch is not {} old)return;
        draftResearch=null;
        old.Changed-=ShowProgress;
        if(discard && old!=appliedResearch)old.Disable();
    }
    private void RefreshResearch()
    {
        if(closed)
        {
            if(draftResearch!=null)
            {
                draftResearch.Changed-=ShowProgress;
                if(DialogResult!=true)DetachPreview(true);
            }
            return;
        }
        if(!AutoResearch || !HasText || Changed || library==null)
        {
            if(!AutoResearch && appliedResearch!=null)
            {
                if(appliedResearch.Busy)appliedResearch.Pause();
                restartDraft=appliedResearch.Interrupted;
            }
            DetachPreview(true);
            ResearchDetails.Visibility=Visibility.Collapsed;
            DisplayResearch();
            if(AutoResearch && HasText && Changed)
                ResearchNote.Text="点击「项目概览」或应用资料时分析";
            return;
        }
        var project=library.Strict?library with {Strict=false}:library;
        if(draftResearch?.BelongsTo(project)==true){ShowProgress();return;}
        DetachPreview(true);
        if(!restartDraft && appliedResearch?.BelongsTo(project)==true)draftResearch=appliedResearch;
        else if(!hasLocalReader && config.Remote)
        {
            // A draft never causes a paid API request. Only Apply can grant
            // permission for this particular library to reach that service.
            ResearchDetails.Visibility=Visibility.Collapsed;
            ResearchNote.Text=AllowApi?"应用后由 API 分析，可能收费":"应用后自动查阅公开资料";
            return;
        }
        else
        {
            draftResearch=new();
            var reader=hasLocalReader && CanReview?reviewSource??ResearchPlanner.Local(brain):null;
            draftResearch.Begin(project,searchProvider,reader,explain:reviewSource==null);
        }
        draftResearch.Changed+=ShowProgress;
        ShowProgress();
    }
    internal ChatResearch TakeResearch(Options cfg)
    {
        if(!AutoResearch || cfg.Project is not {Strict:false} project)
        {
            DetachPreview(true);
            return appliedResearch is {Enabled:false} inactive?inactive:new();
        }
        if(draftResearch?.BelongsTo(project)==true)
        {
            var reading=draftResearch;
            DetachPreview(false);
            return reading;
        }
        var selected=new ChatResearch();
        bool remote=!hasLocalReader && AllowApi && cfg.UsesApi && cfg.AllowProjectApi &&
            config.Endpoint==cfg.Endpoint && config.Model==cfg.Model && config.Key==cfg.Key &&
            ReferenceEquals(project.Topics,library?.Topics);
        bool combined=remote && project.Summary.Length==0 && !SkipAutomaticAnalysis;
        ResearchPlanner.Reader? read=remote?ResearchPlanner.External(cfg,combined):
            hasLocalReader && CanReview?reviewSource??ResearchPlanner.Local(brain):null;
        selected.Begin(project,searchProvider,read,remote,explain:reviewSource==null,includeSummary:combined);
        return selected;
    }
    private void ShowProgress()
    {
        if(closed || !AutoResearch || draftResearch is not {Enabled:true} reading)return;
        ResearchDetails.Visibility=Visibility.Visible;
        ResearchDetails.Content=reading.Status+" ›";
        ResearchDetails.ToolTip="查看分析进度、资料中提到的概念和网页出处";
        AutomationProperties.SetName(ResearchDetails,reading.Status+"，查看联网分析详情");
        ResearchNote.Text=reading.Interrupted?"重新勾选可继续分析":reading.Busy?"分析在后台进行，可先应用资料":
            reading.LocalCount>0?$"网页 {reading.Online} 条，内置参考 {reading.LocalCount} 条":
            reading.Missing>0?$"有 {reading.Missing} 项未查到，点击查看原因":
            reading.Related>0?$"含 {reading.Related} 条相关概念，点击查看":
            reading.Ready>0?"提问时自动参考，点击查看出处":"本次没有需要补查的内容";
        DisplayResearch();
    }
    private void DisplayResearch()
    {
        if(!researchControlReady || closed)return;
        string extra="";
        if(AutoResearch && draftResearch is {Ready:>0} study)
        {
            var notes=study.Items.Where(row=>row.Page!=null).Select(row=>{
                var page=row.Page!;
                var topic=page.Related?"（相关概念 · "+page.Topic+"）":"";
                var summary=page.Local?page.Excerpt:ResearchNotes.Preview(page,row.Note);
                return row.Term+topic+"　"+summary+" 〔"+(page.Local?"内置参考，未在线核实":page.Site)+"〕";
            });
            var title=study.LocalCount>0?"技术补充":"联网补充";
            extra="\n\n【"+title+" · 点击上方结果查看出处】\n"+string.Join("\n\n",notes);
        }
        string updated=overviewText+extra;
        if(Overview.Text==updated)return;
        var offset=Overview.VerticalOffset;
        Overview.Text=updated;
        Overview.ScrollToVerticalOffset(offset);
    }
    private void ShowResearch(object sender,RoutedEventArgs e)
    {
        if(!AutoResearch || draftResearch is not {Enabled:true} reading || closed)return;
        new ResearchWindow(reading,searchProvider){Owner=this}.ShowDialog();
    }
}
