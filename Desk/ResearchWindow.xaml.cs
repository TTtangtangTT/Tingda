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
    private FrameworkElement Excerpt(ChatResearch.Lookup row,WebPage page)
    {
        var panel=new StackPanel{Margin=new(29,0,7,8)};
        if(row.Note.Length>0)
        {
            var summary=Label("本机整理　"+row.Note,"Ink",13.5);
            TextBlock.SetLineHeight(summary,22);
            summary.Margin=new(0,1,0,8);
            panel.Children.Add(summary);
        }
        if(row.Context.Length>0)
        {
            var context=Label("资料原文　"+row.Context,"Muted",12.5);
            context.Margin=new(0,0,0,9);
            TextBlock.SetLineHeight(context,19);
            panel.Children.Add(context);
        }
        var title=Label(page.Title,"Ink",14);
        title.FontWeight=FontWeights.Medium;
        panel.Children.Add(title);
        TextBox Copyable(string text,string color,int size)
        {
            var box=new TextBox{Style=(Style)FindResource("ReadOnly"),Text=text,FontSize=size,
                Margin=new(0,4,0,3),TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
            box.SetResourceReference(ForegroundProperty,color);
            TextBlock.SetLineHeight(box,size+7);
            return box;
        }
        panel.Children.Add(Copyable(page.Url,"Sea",12));
        panel.Children.Add(Copyable(page.Excerpt,"Ink",13));
        return panel;
    }
    private void Refresh()
    {
        var rows=research.Items;
        Status.Text=research.Status;
        Retry.Visibility=Show(!research.Busy && research.Missing>0);
        Progress.Visibility=Show(research.Busy);
        Progress.IsIndeterminate=research.Busy && rows.Count==0;
        Progress.Maximum=Math.Max(1,rows.Count);
        Progress.Value=rows.Count(x=>!x.Pending);
        ResultsHeader.Visibility=Show(rows.Count!=0);
        Lead.Text=research.Interrupted?"已暂停，可重新开启":research.Busy?rows.Count==0?"正在找出资料里没有讲清的概念":
            rows.Any(x=>x.Pending)?"正在查阅技术文档和论文":"正在用本地模型整理网页要点":
            research.Ready>0?$"找到 {research.Ready} 条参考资料":
            research.Missing>0?"暂时没有找到可靠出处":"已读完选出的重点段落";
        Explain.Text=rows.Count==0 && research.Busy?"结合原文判断哪些方法需要补充说明。可以返回资料，分析会在后台继续。":
            research.Explanation;
        Empty.Visibility=Show(rows.Count==0);
        Empty.Text=research.Busy?"提问时会优先处理你的问题。":"可以直接根据项目原文提问。";
        var open=expanded.Where(x=>x.Value.IsExpanded).Select(x=>x.Key).ToHashSet();
        expanded.Clear();
        Results.Children.Clear();
        foreach(var row in rows)
        {
            var block=new DockPanel{LastChildFill=true,Margin=new(0,2,0,2)};
            var state=Label(row.Page?.Site??row.State,row.Page!=null?"Sea":"Muted",12);
            state.Margin=new(6,0,2,0);
            DockPanel.SetDock(state,Dock.Right);
            block.Children.Add(state);
            var name=new StackPanel();
            var label=Label(row.Term,"Ink",15);
            label.FontWeight=FontWeights.DemiBold;
            name.Children.Add(label);
            var task=Label(row.Focus,"Muted",12);
            task.Margin=new(0,3,0,0);
            name.Children.Add(task);
            block.Children.Add(name);
            FrameworkElement entry=block;
            if(row.Page is {} page)
            {
                var details=new Expander{Style=(Style)FindResource("SourceRow"),Header=block,Content=Excerpt(row,page),
                    IsExpanded=!firstOpened || open.Contains(row.Term)};
                firstOpened=true;
                AutomationProperties.SetName(details,row.Term+"，"+page.Site+"，查看原文和出处");
                expanded.Add(row.Term,details);
                entry=details;
            }
            else block.Margin=new(29,6,7,6);
            var rule=new Border {Padding=new(0,5,0,5),BorderThickness=new(0,0,0,1),Child=entry};
            rule.SetResourceReference(Border.BorderBrushProperty,"Edge");
            Results.Children.Add(rule);
        }
    }
    private void RetrySearch(object sender,RoutedEventArgs e)=>research.Retry(search);
}
