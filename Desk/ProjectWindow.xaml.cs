using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace EchoDesk;

public partial class ProjectWindow : Window
{
    private readonly LocalBrain brain;
    private readonly Options config;
    private readonly string apiHost;
    private readonly Func<bool> idle;
    private readonly List<ProjectDocument> files=[];
    private CancellationTokenSource? job;
    private ProjectLibrary? library;
    private bool closed, loading, summarizing, researchControlReady;
    private string[] problems=[];
    internal ProjectLibrary? Result {get; private set;}
    internal ProjectLibrary? Preview => library;
    private bool HasText => files.Count>0 || !string.IsNullOrWhiteSpace(Notes.Text);
    internal bool AllowApi => config.Remote && HasText && Strict.IsChecked!=true && ShareApi.IsChecked==true;
    internal bool AutoResearch => AutoLookup.IsChecked==true && Strict.IsChecked!=true;
    // A canceled or failed request may still be billable. Applying unchanged
    // material must never repeat a one-off request in the background.
    internal bool SkipAutomaticAnalysis {get; private set;}
    private static Visibility When(bool value)=>value?Visibility.Visible:Visibility.Collapsed;

    internal ProjectWindow(Options current,LocalBrain local,Func<bool> canAutoAnalyze,bool autoResearch=false)
    {
        config=current;
        apiHost=Uri.TryCreate(current.Endpoint,UriKind.Absolute,out var endpoint) && endpoint.Host.Length>0
            ? endpoint.Authority : "配置的外部接口";
        brain=local;
        idle=canAutoAnalyze;
        InitializeComponent();
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-8);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-8);
        if(current.Scene==Scene.Defence)
            Placeholder.Text="例如\n论文题目　……\n研究问题　……\n技术路线和选择依据　……\n对照实验、主要结论和局限　……";
        pulse.Tick+=AdvanceWork;
        Closed+=(_,_)=>{
            closed=true;
            pulse.Stop();pulse.Tick-=AdvanceWork;job?.Cancel();
            RefreshResearch();
        };
        ProjectRoot.SizeChanged+=(_,e)=>FitOverview(e.NewSize.Height);
        SetLibrary(current.Project,current.AllowProjectApi);
        AutoLookup.IsChecked=autoResearch && current.Project?.Strict!=true;
        Strict.Checked+=(_,_)=>UpdatePrivacy();
        Strict.Unchecked+=(_,_)=>UpdatePrivacy();
        ShareApi.Checked+=(_,_)=>UpdatePrivacy();
        ShareApi.Unchecked+=(_,_)=>UpdatePrivacy();
        AutoLookup.Checked+=(_,_)=>UpdatePrivacy();
        AutoLookup.Unchecked+=(_,_)=>UpdatePrivacy();
        UpdatePrivacy();
        Explain();
        // Restoring the checkbox itself must not start work during construction.
        researchControlReady=true;
        Loaded+=(_,_)=>RefreshResearch();
    }
    private void UpdatePrivacy()
    {
        if(loading)return;
        bool strict=Strict.IsChecked==true, canUse=HasText && !strict;
        // This preference follows the chat across imports. Permission to send
        // extracts to the API below is tied to the current material instead.
        if(strict && AutoLookup.IsChecked==true) AutoLookup.IsChecked=false;
        AutoLookup.IsEnabled=!strict && (job==null || summarizing || AutoResearch);
        ResearchNote.Text=strict?"仅依据资料回答时不联网":"网站可见术语和 IP，可能误发内部名称";
        const string goal="联网分析只补查资料中的技术概念。提问时是否搜索由「模型设置」中的「问答联网」控制。";
        const string cost="未安装本地模型且已授权 API 时，应用后会发送重点片段和候选概念，可能收费。";
        string help=strict?"请先关闭「仅依据资料回答」，再开启联网分析。":goal+
            "\n检索站点包括 Ultralytics、arXiv、维基百科和 Crossref。站点能看到短术语和你的 IP 地址，筛选时可能把内部名称误当成公开术语。\n"+cost;
        AutoLookup.ToolTip=ResearchNote.ToolTip=help;
        System.Windows.Automation.AutomationProperties.SetHelpText(AutoLookup,help);
        ShareApi.Visibility=When(config.Remote);
        ShareApi.IsEnabled=config.Remote && canUse && job==null;
        if(!canUse || !config.Remote) ShareApi.IsChecked=false;
        Analyze.IsEnabled=canUse && job==null;
        string purpose=strict?"当前只摘取原文。关闭「仅依据资料回答」后可用模型整理概览。"
            :(config.Remote?"单次确认后，外部模型":"本地模型")+
                "会阅读选出的重点段落，整理目标、方法、分工和结果。提问时还会回查原文。";
        bool localModel=!config.Remote || hasLocalReader;
        SummaryNote.Text=strict?purpose:goal+(!localModel?cost:"");
        Analyze.ToolTip=config.Remote && !strict ? purpose+
            "\n本次整理需单独确认，不改变后续提问的授权。\n在「查找原文」中清空搜索词并查找，可预览将发送的片段。" : purpose;
        if(strict) PrivacyNote.Text="在本机摘取原文或计算时延差值，不调用模型。";
        else if(!config.Remote) PrivacyNote.Text="优先参考原文，模型可补充通用知识。";
        else if(!HasText) PrivacyNote.Text=$"问题和相关上下文（含历史问答节选和要点）会发至 {apiHost}。添加资料后需另行授权。";
        else
        {
            string local=localModel?"当前由本地模型回答。":"当前在本机摘取原文。";
            string extra=AutoResearch && !localModel
                ?"应用后会发送候选概念和重点片段分析，若需概览会一并整理，可能收费。":"若无概览，还会发送重点段落整理概览。服务商可能收费。";
            PrivacyNote.Text=(AllowApi?"":local+"授权 API 后，")+
                $"会向 {apiHost} 发送问题、资料片段、问答节选和要点。"+extra;
        }
        PrivacyNote.SetResourceReference(TextBlock.ForegroundProperty,config.Remote && !strict && (AllowApi || !HasText)?"AlertInk":"Muted");
        // RefreshSummary and successful file changes also pass through here
        // via RefreshControls. Never dispatch an intermediate SetLibrary state.
        if(researchControlReady)RefreshResearch();
    }
    private void Explain(string? details=null,bool warning=false)
    {
        HideWork();
        ProgressText.Text=details??"查找原文始终在本机完成。另存的项目可用当前 Windows 账户重新打开。";
        ProgressText.SetResourceReference(TextBlock.ForegroundProperty,warning?"AlertInk":"Muted");
    }
    private bool Changed => library==null ? files.Count!=0 || !string.IsNullOrWhiteSpace(Notes.Text)
        : library.Notes!=Notes.Text.Trim() || !library.Files.SequenceEqual(files);

    private void SetLibrary(ProjectLibrary? data,bool allowApi=false)
    {
        loading=true;
        library=data;
        files.Clear();
        if(data!=null) files.AddRange(data.Files);
        Notes.Text=data?.Notes??"";
        Strict.IsChecked=data?.Strict==true;
        ShareApi.IsChecked=config.Remote && allowApi && data is {Strict:false};
        SkipAutomaticAnalysis=false;
        Query.Text="";
        loading=false;
        RenderFiles();
        RefreshSummary();
        SetTab(data==null || data.Files.Length==0 ? NotesTab : OverviewTab);
    }
    private void SetTab(Button tab)
    {
        foreach(var button in new[]{OverviewTab,SourceTab,NotesTab})
        {
            button.SetResourceReference(BackgroundProperty,button==tab?"Wash":"TransparentBrush");
            button.SetResourceReference(ForegroundProperty,button==tab?"Sea":"Muted");
            button.FontWeight=button==tab?FontWeights.SemiBold:FontWeights.Normal;
        }
        ManualPane.Visibility=When(tab==NotesTab);
        OverviewPane.Visibility=When(tab==OverviewTab);
        SourcePane.Visibility=When(tab==SourceTab);
        TopicStrip.Visibility=When(tab!=NotesTab && TopicButtons.Children.Count>0);
        if(tab==SourceTab) ShowSearch();
    }
    private async void SwitchTab(object sender,RoutedEventArgs e)
    {
        if(sender is not Button tab) return;
        if(tab!=NotesTab && Changed)
        {
            if(job!=null)return;
            if(!await Run(async ct=>{await Build(ct);Explain();}))return;
        }
        SetTab(tab);
    }
    private string overviewText="";
    private void RefreshSummary()
    {
        var hasSummary=library?.Summary.Length>0;
        SummaryTitle.Text=hasSummary?"模型整理 · 请核对":library==null?"整理项目概览":"自动摘取的原文";
        overviewText=hasSummary?library!.Summary:library!=null?
            library.Highlights.Length>0?ProjectLibrary.Sources(library.Highlights):"未提取到可用的要点，请检查导入文字。"
            :"导入文件或粘贴补充说明后，这里会先显示资料中的重点段落。\n\n可以直接应用资料并提问。生成回答后，点击「核对资料」可查看本次参考的原文。";
        Overview.Text=overviewText;
        Overview.ScrollToHome();
        Analyze.Content=config.Remote?"用 API 整理":hasSummary?"重新整理":"整理概览";
        ShowTopics();
        QueryHint.Visibility=When(Query.Text.Length==0);
        RefreshControls();
    }
    private void ShowTopics()
    {
        TopicButtons.Children.Clear();
        foreach(string word in library?.Topics.Words ?? [])
        {
            var button=new Button{Style=(Style)FindResource("TopicButton"),Content=word,ToolTip="在本机查找原文　"+word};
            System.Windows.Automation.AutomationProperties.SetName(button,"查找原文 "+word);
            button.Click+=(_,_)=>{
                if(closed || Changed || job!=null && !summarizing)return;
                Query.Text=word;
                SetTab(SourceTab);
            };
            TopicButtons.Children.Add(button);
        }
        bool any=TopicButtons.Children.Count!=0;
        FitOverview(ProjectRoot.ActualHeight);
        TopicStrip.Visibility=When(any && ManualPane.Visibility!=Visibility.Visible);
        TopicScroll.ScrollToHome();
    }
    private void FitOverview(double height)
    {
        bool compact=height<540;
        TopicScroll.MaxHeight=compact?32:64;
        SummaryHint.Visibility=When(!compact);
    }
    private void RefreshControls()
    {
        bool busy=job!=null;
        bool canBrowse=!busy||summarizing;
        bool hasText=HasText;
        ApplyProject.IsEnabled=!busy || summarizing && !config.Remote;
        ProjectActions.IsEnabled=!busy;
        SaveProjectButton.IsEnabled=hasText;
        AddFiles.IsEnabled=RemoveAll.IsEnabled=FilesList.IsEnabled=Notes.IsEnabled=!busy;
        Strict.IsEnabled=!busy && hasText;
        if(!hasText)Strict.IsChecked=false;
        UpdatePrivacy();
        StopWork.Visibility=When(busy);
        StopWork.IsEnabled=job?.IsCancellationRequested!=true;
        Find.IsEnabled=hasText && canBrowse;
        TopicStrip.IsEnabled=canBrowse;
        OverviewTab.IsEnabled=SourceTab.IsEnabled=NotesTab.IsEnabled=canBrowse;
        Issues.Visibility=When(problems.Length!=0 && !busy);
        Issues.Content=$"查看跳过的 {problems.Length} 项";
        Total.Text=hasText?$"{files.Sum(d=>d.Length)+Notes.Text.Trim().Length:N0} 字":"本次使用";
        Count.Text=$"{Notes.Text.Length:N0} / 60,000";
        Placeholder.Visibility=When(Notes.Text.Length==0);
    }

    private void RenderFiles()
    {
        FilesLabel.Text=$"已导入 {files.Count} 份";
        RemoveAll.Visibility=FilesScroll.Visibility=When(files.Count>0);
        DropHint.Visibility=When(files.Count==0);
        FilesList.Children.Clear();
        foreach(var doc in files)
        {
            var row=new DockPanel{Margin=new(0,1,0,2)};
            var remove=new Button{Content="\uE711",Style=(Style)FindResource("IconButton"),FontSize=11,ToolTip="移除 "+doc.Name};
            System.Windows.Automation.AutomationProperties.SetName(remove,"移除 "+doc.Name);
            DockPanel.SetDock(remove,Dock.Right);
            remove.Click+=async (_,_)=>await ReplaceFiles(files.Where(x=>x!=doc).ToArray());
            row.Children.Add(remove);
            var name=new TextBlock{Text=doc.Name,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=13,FontWeight=FontWeights.Medium};
            var information=new TextBlock{Text=$"{System.IO.Path.GetExtension(doc.Name).TrimStart('.').ToUpperInvariant()}    {doc.Length:N0} 字",FontSize=12,Margin=new(0,3,0,0)};
            information.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            var content=new StackPanel();
            content.Children.Add(name);content.Children.Add(information);
            var preview=new Button{Style=(Style)FindResource("Flat"),Content=content,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Padding=new(5,7,2,7),ToolTip="查看提取的正文\n"+doc.Name};
            System.Windows.Automation.AutomationProperties.SetName(preview,"查看 "+doc.Name);
            preview.Click+=(_,_)=>ShowDocument(doc);
            row.Children.Add(preview);
            FilesList.Children.Add(row);
        }
        RefreshControls();
    }
    private void ShowDocument(ProjectDocument doc)
    {
        var pages=new List<string>();
        foreach(var part in doc.Parts)
        {
            for(int offset=0;offset<part.Text.Length;)
            {
                int size=Math.Min(8000,part.Text.Length-offset);
                if(offset+size<part.Text.Length && char.IsLowSurrogate(part.Text[offset+size]))size--;
                var paragraph=$"【{part.Location}】\n{part.Text.Substring(offset,size)}";
                if(pages.Count==0||pages[^1].Length+paragraph.Length>8500) pages.Add(paragraph);
                else pages[^1]+="\n\n"+paragraph;
                offset+=size;
            }
        }
        ReadDialog.Open(this,doc.Name,"提取的文字可能丢失版式和图片，请对照原文件核对。",pages);
    }
    private void SeeIssues(object sender,RoutedEventArgs e)
    {
        if(problems.Length==0)return;
        ReadDialog.Open(this,"未导入的资料","其他成功导入的文件不受影响。",problems.Chunk(50).Select(p=>string.Join("\n\n",p)).ToList());
    }
    private void NotesChanged(object sender,TextChangedEventArgs e)
    {
        if(loading || Count==null || ApplyProject==null)return;
        ShareApi.IsChecked=false;
        RefreshControls();
        Explain("补充说明与文件一起检索。点击「项目概览」可刷新提取结果。");
    }
    private void ClearNotes(object sender,RoutedEventArgs e){if(job!=null)return;Notes.Clear();Notes.Focus();}
    private void QueryChanged(object sender,TextChangedEventArgs e){if(QueryHint!=null)QueryHint.Visibility=When(Query.Text.Length==0);}
    private void QueryKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter){e.Handled=true;ShowSearch();}
    }
    private void FindClick(object sender,RoutedEventArgs e)=>ShowSearch();
    private void ShowSearch()
    {
        var q=Query.Text.Trim();
        var hits=library==null?[]:q.Length==0?library.AnalysisEvidence(config.Remote && Strict.IsChecked!=true):library.Select(q,"",false);
        MatchLabel.Text=q.Length==0?$"原文片段预览 · {hits.Length} 处":$"本地检索 · 匹配 {hits.Length} 处，未调用模型";
        Matches.Text=hits.Length>0?ProjectLibrary.Sources(hits):library==null?"先导入项目文件或填写补充说明。":"未找到相关原文。试试文件名、项目名称或更具体的术语。";
        Matches.ScrollToHome();
    }

    private async Task<bool> Run(Func<CancellationToken,Task> action, bool summary=false)
    {
        if(job!=null || closed) return false;
        using var run=job=new CancellationTokenSource();
        summarizing=summary;
        RefreshControls();
        try
        {
            await action(run.Token);
            return !run.IsCancellationRequested && !closed;
        }
        catch(OperationCanceledException) when(run.IsCancellationRequested)
        {
            if(!closed) Explain(summary?"已停止整理概览，仍可查找原文。":"操作已取消，资料保持不变。");
        }
        catch(Exception ex)
        {
            if(!closed) Explain(ex is InvalidDataException or InvalidOperationException or FileNotFoundException or PlatformNotSupportedException
                ? ex.Message:summary?"概览未整理完成，仍可查找原文。":"无法处理项目，请检查文件与读写权限。",true);
        }
        finally
        {
            pulse.Stop();
            meter=null;
            timing=false;
            summarizing=false;
            job=null;
            if(!closed)
            {
                if(WorkBar.IsIndeterminate)HideWork();
                RefreshControls();
            }
        }
        return false;
    }
    private void StopClick(object sender,RoutedEventArgs e)
    {
        job?.Cancel();
        pulse.Stop();
        StopWork.IsEnabled=false;
        Bar("正在停止处理…","",null);
    }
    private async Task Build(CancellationToken ct, ProjectDocument[]? replacement=null)
    {
        bool strict=Strict.IsChecked==true;
        if(replacement==null && !Changed)
        {
            if(library!=null && library.Strict!=strict)library=library with {Strict=strict};
            return;
        }
        var docs=replacement??files.ToArray();
        BusyStage("正在提取要点并建立本地索引…", docs.Length>0 ? $"共 {docs.Length} 份" : "");
        var note=Notes.Text.Trim();
        var fresh=await Task.Run(()=>ProjectLibrary.Create(docs,note,ct),ct);
        ct.ThrowIfCancellationRequested();
        SkipAutomaticAnalysis=false;
        library=fresh==null?null:fresh with {Strict=strict};
        if(replacement!=null)
        {
            // Revoke only on a committed change. Failed, skipped and canceled
            // imports leave both the previous documents and permission intact.
            ShareApi.IsChecked=false;
            files.Clear();files.AddRange(docs);
            RenderFiles();
        }
        Query.Text="";
        Matches.Clear();
        RefreshSummary();
    }
    private async Task ReplaceFiles(ProjectDocument[] replacement)
    {
        await Run(async ct=>{
            await Build(ct,replacement);
            problems=[];
            SetTab(files.Count==0?NotesTab:OverviewTab);
            Explain("文件列表已更新。应用后，新问题将使用更新后的资料。");
        });
    }
    private async void ClearFiles(object sender,RoutedEventArgs e)
    {
        if(job!=null)return;
        if(MessageBox.Show(this,"移除当前列表中的全部文件？补充说明和磁盘上的原文件会保留。","清空文件",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK)
            await ReplaceFiles([]);
    }
    private async void Import(object sender,RoutedEventArgs e)
    {
        var open=new OpenFileDialog{Multiselect=true,Filter=NotesFiles.Filter,Title="选择项目文件，可按住 Ctrl 或 Shift 多选"};
        if(open.ShowDialog(this)==true)await AddAsync(open.FileNames);
    }
    private void DragFiles(object sender,DragEventArgs e)
    {
        if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
        e.Effects=job==null?DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    private async void DropFiles(object sender,DragEventArgs e)
    {
        if(e.Data.GetData(DataFormats.FileDrop) is not string[] paths)return;
        e.Handled=true;
        await AddAsync(paths);
    }
    internal async Task AddAsync(string[] paths,bool allowAuto=true)
    {
        if(paths.Length==0 || job!=null || closed)return;
        int added=0;
        if(!await Run(async ct=>{
            var current=files.ToArray();var length=Notes.Text.Trim().Length;
            HideWork();
            var progress=meter=new ReadMeter();
            Reading(new(0,paths.Length,Path.GetFileName(paths[0])));
            pulse.Start();
            await Dispatcher.Yield(DispatcherPriority.Background);
            ct.ThrowIfCancellationRequested();
            var result=await Task.Run(()=>ProjectImport.Read(paths,current,length,progress,ct),ct);
            meter=null;
            ct.ThrowIfCancellationRequested();
            added=result.Added;
            if(added>0)
            {
                await Build(ct,result.Files);
                SetTab(OverviewTab);
            }
            problems=result.Problems;
            ImportComplete(added,paths.Length);
        }))return;
        if(allowAuto && added>0 && !config.Remote && Strict.IsChecked!=true && LocalBrain.Installed && idle())
            await AnalyzeAsync(added,paths.Length);
    }
    private async void AnalyzeClick(object sender,RoutedEventArgs e)
    {
        if(job!=null || Strict.IsChecked==true || !await Run(BuildCurrent) || library is not {Strict:false} original)return;
        if(!config.Remote){await AnalyzeAsync();return;}
        var amount=original.AnalysisEvidence(true).Sum(x=>x.Text.Length);
        string message=$"本次整理概览会向 {apiHost} 发送约 {amount:N0} 字原文片段，可能产生费用。\n\n"+
            "仅确认这一次，不会更改后续提问的授权。可先取消，在「查找原文」中清空搜索词并查找，预览这些片段。\n\n是否继续？";
        if(MessageBox.Show(this,message,"用 API 整理项目概览",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        if(closed || Changed || Strict.IsChecked==true || !ReferenceEquals(original,library))return;
        await Summarize(original,config with {Project=original,AllowProjectApi=true});
    }
    private Task BuildCurrent(CancellationToken ct)=>Build(ct);
    internal Task AnalyzeAsync(int added=0,int selected=0)
    {
        if(config.Remote || Strict.IsChecked==true || library is not {Strict:false} original || Changed)return Task.CompletedTask;
        return Summarize(original,config with {Project=original,AllowProjectApi=false},added,selected);
    }
    private Task Summarize(ProjectLibrary original,Options request,int added=0,int selected=0)
    {
        return Run(async ct=>{
            var count=added>0?$"已导入 {added} 份"+(selected>added?$"，跳过 {selected-added} 份":""):"";
            BusyStage(request.Remote?$"正在通过 {apiHost} 整理项目概览…":"正在本机整理项目概览，可先应用资料。",count);
            if(request.Remote) SkipAutomaticAnalysis=true;
            var digest=await original.AnalyzeAsync(brain,request,ct);
            ct.ThrowIfCancellationRequested();
            library=original with {Summary=digest};
            RefreshSummary();
            if(added>0) ImportComplete(added,selected);
            else Explain("已整理项目概览。请在「查找原文」中核对数字和个人分工。");
        },true);
    }
    private async void SaveProject(object sender,RoutedEventArgs e)
    {
        if(job!=null)return;
        var pick=new SaveFileDialog{Title="另存资料、说明与概览，仅当前 Windows 账户可打开",Filter=ProjectSnapshot.Filter,DefaultExt=".tingda",FileName="项目资料.tingda",AddExtension=true};
        if(pick.ShowDialog(this)!=true)return;
        await Run(async ct=>{
            await Build(ct);
            if(library==null)return;
            BusyStage("正在保存项目…");
            await Task.Run(()=>ProjectSnapshot.Save(library,pick.FileName,ct),ct);
            if(!closed)Explain("已保存，可用当前 Windows 账户打开。没有保存密钥、会议转写或问答。");
        });
    }
    internal async Task LoadProjectAsync(string path)
    {
        await Run(async ct=>{
            BusyStage("正在打开项目并建立本地索引…");
            var data=await Task.Run(()=>ProjectSnapshot.Load(path,ct),ct);
            ct.ThrowIfCancellationRequested();
            problems=[];
            SetLibrary(data);
            Explain("已打开项目。点击「应用资料」用于后续提问。");
        });
    }
    private async void OpenProject(object sender,RoutedEventArgs e)
    {
        if(job!=null)return;
        var pick=new OpenFileDialog{Title="打开听答项目",Filter=ProjectSnapshot.Filter};
        if(pick.ShowDialog(this)!=true)return;
        if((files.Count>0 || !string.IsNullOrWhiteSpace(Notes.Text)) &&
            MessageBox.Show(this,"打开项目后会替换当前窗口内的草稿。取消此窗口可恢复已应用的资料。继续吗？","打开项目",MessageBoxButton.OKCancel,
                MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        await LoadProjectAsync(pick.FileName);
    }
    private async void Confirm(object sender,RoutedEventArgs e)
    {
        if(summarizing)
        {
            if(config.Remote)return;
            job?.Cancel();
            Result=library==null?null:library with {Strict=Strict.IsChecked==true};
            DialogResult=true;
            return;
        }
        if(job!=null || !await Run(BuildCurrent) || closed)return;
        Result=library;
        DialogResult=true;
    }
}

internal static class ReadDialog
{
    internal static void Open(Window owner,string title,string hint,IReadOnlyList<string> pages)
    {
        if(pages.Count==0)return;
        var body=new DockPanel{Margin=new(20,16,20,15)};
        var caption=new TextBlock{Text=title,Style=(Style)owner.FindResource("Title"),TextTrimming=TextTrimming.CharacterEllipsis,Margin=new(0,0,0,11)};
        DockPanel.SetDock(caption,Dock.Top);body.Children.Add(caption);
        var controls=new DockPanel{Margin=new(0,12,0,0)};
        var close=new Button{Content="关闭",IsCancel=true,Padding=new(17,7,17,7)};
        DockPanel.SetDock(close,Dock.Right);controls.Children.Add(close);
        var prev=new Button{Content="上一段",Padding=new(10,6,10,6)};
        var next=new Button{Content="下一段",Padding=new(10,6,10,6)};
        var counter=new TextBlock{Style=(Style)owner.FindResource("Caption"),Margin=new(12,0,12,0)};
        if(pages.Count>1){controls.Children.Add(prev);controls.Children.Add(counter);controls.Children.Add(next);}
        controls.LastChildFill=false;
        DockPanel.SetDock(controls,Dock.Bottom);body.Children.Add(controls);
        var note=new TextBlock{Text=hint,Style=(Style)owner.FindResource("Caption"),Margin=new(0,10,0,0)};
        DockPanel.SetDock(note,Dock.Bottom);body.Children.Add(note);
        var excerpt=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,FontSize=15,Padding=new(12),VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        TextBlock.SetLineHeight(excerpt,25);
        excerpt.SetResourceReference(Control.FontFamilyProperty,"ReadingFont");body.Children.Add(excerpt);
        int page=0;
        void Show(int position)
        {
            page=Math.Clamp(position,0,pages.Count-1);excerpt.Text=pages[page];excerpt.ScrollToHome();
            prev.IsEnabled=page>0;next.IsEnabled=page+1<pages.Count;counter.Text=$"{page+1} / {pages.Count}";
        }
        prev.Click+=(_,_)=>Show(page-1);next.Click+=(_,_)=>Show(page+1);Show(0);
        new Window{Title=title,Owner=owner,Style=(Style)owner.FindResource("FrameStyle"),WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=body,Width=Math.Min(635,SystemParameters.WorkArea.Width),Height=Math.Min(550,SystemParameters.WorkArea.Height),MinWidth=350,MinHeight=300,ShowInTaskbar=false}.ShowDialog();
    }
}
