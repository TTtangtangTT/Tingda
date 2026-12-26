using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EchoDesk;

public partial class ResearchWindow : Window
{
    private readonly ChatResearch research;
    private readonly IPublicSearch search;
    private readonly string[] terms;
    private readonly Action changeScope;
    private readonly Dictionary<string,Expander> expanded=new();
    private static Visibility Show(bool yes)=>yes?Visibility.Visible:Visibility.Collapsed;

    internal ResearchWindow(ChatResearch state,IPublicSearch provider,string[] topics,bool api,Action onChanged)
    {
        research=state;search=provider;terms=topics;changeScope=onChanged;
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-8);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-8);
        foreach(string term in terms)
        {
            var label=new TextBlock {Text=term,FontSize=13};
            label.SetResourceReference(TextBlock.ForegroundProperty,"Sea");
            var chip=new Border {Child=label,CornerRadius=new(6),Padding=new(9,4,9,4),Margin=new(0,0,7,4)};
            chip.SetResourceReference(Border.BackgroundProperty,"Wash");
            Terms.Children.Add(chip);
        }
        Empty.Text="暂未识别到公开术语。可以先开启，应用资料后自动查询，也可手动补一个词。";
        Empty.Visibility=Show(terms.Length==0);
        NewTerms.IsChecked=state.IncludeQuestions;
        Details.Text="Ultralytics、arXiv 或维基百科能看到查询词或页面及 IP 地址。手填的词会原样查询，请勿输入个人信息。检索不会发送文件、语音、问题原文或 API 密钥。"+
            (api?" 选用 API 回答时，相关网页摘录会发给该模型服务。":"")+
            "\n退出后不保留检索开关和缓存。已保存的问答会保留引用片段。";
        research.Changed+=Refresh;
        Closed+=(_,_)=>research.Changed-=Refresh;
        Refresh();
    }

    private void Refresh()
    {
        bool enabled=research.Enabled;
        Status.Text=research.Status;
        Add.Visibility=Off.Visibility=Show(enabled);
        Cancel.Visibility=Show(!enabled);
        Preview.Visibility=Show(!enabled || research.Items.Count==0);
        Found.Visibility=Show(enabled && research.Items.Count>0);
        UpdateAction();
        Retry.Visibility=Show(research.Items.Any(x=>x.Pending==null && x.Page==null));
        Progress.Visibility=Show(research.Busy);
        Progress.Maximum=Math.Max(1,research.Items.Count);
        Progress.Value=research.Items.Count(x=>x.Pending==null);
        var open=expanded.Where(x=>x.Value.IsExpanded).Select(x=>x.Key).ToHashSet();
        expanded.Clear();
        Results.Children.Clear();
        foreach(var row in research.Items)
        {
            var block=new DockPanel{LastChildFill=true,Margin=new(0,2,0,2)};
            var state=new TextBlock{Text=row.Page?.Site??row.State,FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new(8,0,2,0)};
            state.SetResourceReference(TextBlock.ForegroundProperty,row.Page!=null?"Sea":"Muted");
            DockPanel.SetDock(state,Dock.Right);
            block.Children.Add(state);
            var label=new TextBlock{Text=row.Term,FontSize=14,FontWeight=FontWeights.Medium,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            label.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
            block.Children.Add(label);
            FrameworkElement entry=block;
            if(row.Page is {} page)
            {
                var excerpt=new TextBox {Style=(Style)FindResource("ReadOnly"),Text=page.Title+"\n"+page.Url+"\n\n"+page.Excerpt,
                    FontSize=13,Margin=new(29,2,6,5),VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,TextWrapping=TextWrapping.Wrap};
                excerpt.SetValue(TextBlock.LineHeightProperty,20d);
                var details=new Expander {Style=(Style)FindResource("SourceRow"),Header=block,Content=excerpt,IsExpanded=open.Contains(row.Term)};
                System.Windows.Automation.AutomationProperties.SetName(details,row.Term+" · "+page.Site+"，展开查看出处");
                expanded.Add(row.Term,details);
                entry=details;
            }
            else block.Margin=new(29,6,7,6);
            var rule=new Border {Padding=new(0,5,0,5),BorderThickness=new(0,0,0,1),Child=entry};
            rule.SetResourceReference(Border.BorderBrushProperty,"Edge");
            Results.Children.Add(rule);
        }
    }
    private void Warn(string text)
    {
        Warning.Text=text;
        Warning.Visibility=Show(text.Length!=0);
    }
    private void TermChanged(object sender,TextChangedEventArgs e)
    {
        if(Placeholder==null)return;
        Placeholder.Visibility=Show(string.IsNullOrWhiteSpace(Manual.Text));
        UpdateAction();
        Warn("");
    }
    private void UpdateAction() => Primary.Content=!research.Enabled?"开启联网检索":
        string.IsNullOrWhiteSpace(Manual.Text)?"完成":"查询并完成";
    private void TermKey(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Enter)return;
        e.Handled=true;
        if(!e.IsRepeat && research.Enabled)AddTerm(this,e);
    }
    private bool HasTerm(bool required)
    {
        string term=Manual.Text.Trim();
        if(term.Length==0 && !required)return true;
        if(!PublicSearch.ValidTerm(term))
        {
            Warn("请填写一个公开技术词，不要包含网址、文件路径、账号或密钥。");
            return false;
        }
        return true;
    }
    private void AddTerm(object sender,RoutedEventArgs e)
    {
        if(!research.Enabled || !HasTerm(true))return;
        string term=Manual.Text.Trim();
        if(!research.AddManual(term,search))
        {
            Warn(research.Items.Count>=ChatResearch.Limit?"当前聊天已达到检索上限。关闭检索后可重新准备。":"这个词已在检索列表中。");
            return;
        }
        Manual.Clear();
        ResearchScroll.ScrollToTop();
    }
    private void QuestionMode(object sender,RoutedEventArgs e)
    {
        if(!research.Enabled)return;
        research.Enable([],NewTerms.IsChecked==true,search);
        changeScope();
    }
    private void RetrySearch(object sender,RoutedEventArgs e)=>research.Retry(search);
    private void MainAction(object sender,RoutedEventArgs e)
    {
        if(research.Enabled)
        {
            if(!string.IsNullOrWhiteSpace(Manual.Text)) AddTerm(sender,e);
            if(string.IsNullOrWhiteSpace(Manual.Text)) Close();
            return;
        }
        if(!HasTerm(false))return;
        research.Enable(terms,NewTerms.IsChecked==true,search);
        changeScope();
        if(Manual.Text.Trim().Length>0)
        {
            if(terms.Contains(Manual.Text.Trim(),StringComparer.OrdinalIgnoreCase))Manual.Clear();
            else AddTerm(this,e);
        }
        ResearchScroll.ScrollToTop();
    }
    private void TurnOff(object sender,RoutedEventArgs e)
    {
        research.Disable();
        NewTerms.IsChecked=false;
        Warn("");
        changeScope();
        ResearchScroll.ScrollToTop();
    }
}
