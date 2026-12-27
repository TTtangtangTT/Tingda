using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace EchoDesk;

public partial class ResearchWindow : Window
{
    private readonly ChatResearch research;
    private readonly IPublicSearch search;
    private readonly Dictionary<string,Expander> expanded=new();
    private bool firstOpened;
    private static Visibility Show(bool yes)=>yes?Visibility.Visible:Visibility.Collapsed;

    internal ResearchWindow(ChatResearch state,IPublicSearch provider)
    {
        research=state;search=provider;
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-8);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-8);
        research.Changed+=Refresh;
        Closed+=(_,_)=>research.Changed-=Refresh;
        Refresh();
    }
    private static TextBlock Label(string text,string color,double size=13)
    {
        var block=new TextBlock{Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        block.SetResourceReference(TextBlock.ForegroundProperty,color);
        return block;
    }
    private FrameworkElement Excerpt(ChatResearch.Lookup row)
    {
        var panel=new StackPanel{Margin=new(29,0,7,8)};
        void Add(string name,string text,string color,double size)
        {
            if(string.IsNullOrWhiteSpace(text))return;
            var box=new TextBox{Style=(Style)FindResource("ReadOnly"),Text=text,FontSize=size,
                Margin=new(0,1,0,4),TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
            AutomationProperties.SetName(box,name);
            box.SetResourceReference(ForegroundProperty,color);
            TextBlock.SetLineHeight(box,size+7);
            panel.Children.Add(box);
        }
        if(row.Context.Length>0)Add("项目原文","项目原文　"+row.Context,"Muted",12.5);
        if(row.Page is not {} page)return panel;
        if(page.Related)
            Add("参考范围",$"这里只介绍「{page.Topic}」的基础原理，不能用作「{row.Term}」的项目定义。","Sea",13);
        if(row.Note.Length>0)Add("本机整理","本机整理　"+row.Note,"Ink",13.5);
        if(page.Local)
        {
            Add("内置参考","内置参考　"+page.Excerpt,"Ink",13);
            if(page.Url.Length>0)panel.Children.Add(Label("以下链接仅供核对，本次未联网核实。","Muted",12.5));
        }
        Add("参考标题",page.Title,"Ink",14);
        Add(page.Local?"核对链接":"网页出处",page.Url,"Sea",12);
        if(!page.Local)Add("网页摘录",page.Excerpt,"Ink",13);
        return panel;
    }
    private void Summary()
    {
        var rows=research.Items;
        if(research.Interrupted || research.Busy || rows.Count==0)
        {
            Lead.Text=research.Interrupted?"已暂停，可重新开启":!research.Busy?"已读完选出的重点段落":
                rows.Count==0?"正在找出资料里没有讲清的概念":
                rows.Any(x=>x.Pending)?"正在查阅技术文档和论文":"正在用本地模型整理网页要点";
            Explain.Text=rows.Count==0 && research.Busy?"可以返回资料，分析会在后台继续。":
                rows.Any(x=>x.Pending && x.Page!=null)?"联网核对期间，可以先查看已标明的内置参考。":research.Explanation;
            return;
        }
        Lead.Text=research.Ready==0?$"{research.Missing} 项暂无可用参考":
            $"联网获取 {research.Online} 条  ·  内置参考 {research.LocalCount} 条"+
            (research.Missing>0?$"  ·  暂无参考 {research.Missing} 项":"");
        var scope=research.Related>0?$"其中 {research.Related} 条仅解释基础概念，不能用作项目定义。":"";
        if(research.LocalCount>0)scope+="本次未在线核实内置参考。";
        Explain.Text=scope.Length>0?scope:research.Ready==0?"下方列出了各项原因。仍可根据项目原文提问。":research.Explanation;
    }
    private static FrameworkElement Header(ChatResearch.Lookup row,out string description)
    {
        var page=row.Page;
        string source=page==null?row.State:(page.Local?"内置参考":"网页")+" · "+(page.Related?"基础概念":"直接匹配");
        var block=new StackPanel();
        var heading=new DockPanel();
        var color=page is {Local:false}?"Sea":page==null && !row.Pending?"AlertInk":"Muted";
        var state=Label(source,color,12.5);
        state.Margin=new(8,0,0,0);
        state.MaxWidth=145;
        DockPanel.SetDock(state,Dock.Right);
        heading.Children.Add(state);
        var label=Label(row.Term,"Ink",15);
        label.FontWeight=FontWeights.DemiBold;
        heading.Children.Add(label);
        block.Children.Add(heading);

        var info=new List<string>();
        if(page!=null && row.Pending)info.Add(row.State);
        if(page is {Related:true})info.Add($"仅参考「{page.Topic}」");
        if(page is {Local:false})info.Add(page.Site);
        if(row.Detail.Length>0)info.Add(row.Detail);
        else if(info.Count==0 || (!row.Pending && page is {Related:false}))info.Add(row.Focus);
        string detail=string.Join("  ·  ",info);
        var task=Label(detail,"Muted",12.5);
        task.Margin=new(0,3,0,0);
        TextBlock.SetLineHeight(task,19);
        block.Children.Add(task);
        description=row.Term+"，"+source+"，"+detail;
        return block;
    }
    private void Refresh()
    {
        var rows=research.Items;
        Status.Text=research.Status;
        Retry.Visibility=Show(!research.Busy && research.Retryable>0);
        Retry.ToolTip=$"重新查询 {research.Retryable} 项，保留已有参考";
        Progress.Visibility=Show(research.Busy);
        Progress.IsIndeterminate=research.Busy && !rows.Any(x=>x.Pending);
        Progress.Maximum=Math.Max(1,rows.Count);
        Progress.Value=rows.Count(x=>!x.Pending);
        ResultsHeader.Visibility=Show(rows.Count!=0);
        Summary();
        Empty.Visibility=Show(rows.Count==0);
        Empty.Text=research.Busy?"提问时会优先处理你的问题。":"可以直接根据项目原文提问。";
        var open=expanded.Where(x=>x.Value.IsExpanded).Select(x=>x.Key).ToHashSet();
        expanded.Clear();
        Results.Children.Clear();
        foreach(var row in rows)
        {
            var block=Header(row,out var description);
            FrameworkElement entry=block;
            if(row.Page!=null || row.Context.Length>0)
            {
                // Keep longer lists compact so all diagnostics are easy to scan.
                var details=new Expander{Style=(Style)FindResource("SourceRow"),Header=block,Content=Excerpt(row),
                    IsExpanded=open.Contains(row.Term) || !firstOpened && rows.Count<=3 && row.Page!=null};
                firstOpened|=details.IsExpanded;
                AutomationProperties.SetName(details,description+(row.Page==null?"，查看项目原文":"，查看参考详情"));
                expanded.Add(row.Term,details);
                entry=details;
            }
            else block.Margin=new(29,5,7,5);
            var rule=new Border {Padding=new(0,4,0,4),BorderThickness=new(0,0,0,1),Child=entry};
            rule.SetResourceReference(Border.BorderBrushProperty,"Edge");
            Results.Children.Add(rule);
        }
    }
    private void RetrySearch(object sender,RoutedEventArgs e)=>research.Retry(search);
}
