using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace EchoDesk;

// Only the connection can be reused. Project permissions, previous turns and
// active requests belong to the current chat, never to a service profile.
internal sealed record AnswerService(string Endpoint, string Model, string Key, bool Stream)
{
    internal static AnswerService? From(Options cfg)
    {
        if(string.IsNullOrWhiteSpace(cfg.Endpoint) || cfg.Key==null) return null;
        var candidate=cfg with {Remote=true,Endpoint=OnlineAnswer.NormalizeEndpoint(cfg.Endpoint)};
        return OnlineAnswer.Validate(candidate)==null
            ? new(candidate.Endpoint,candidate.Model,candidate.Key,candidate.Stream) : null;
    }

    internal Options Activate(Options target) => target with {
        Remote=true, Endpoint=Endpoint, Model=Model, Key=Key, Stream=Stream, AllowProjectApi=false
    };

    public override string ToString() => "模型服务配置";
}

public partial class MainWindow
{
    private ContextMenu? answerModelMenu;
    private AnswerService? ActiveAnswerService => options.Remote ? AnswerService.From(options) : answerService;
    private bool CanChooseAnswerModel => !closing && !stealth && !protectionLost && !swapping && !chatBusy &&
        confirmation==null && ChatOverlay.Visibility!=Visibility.Visible;

    private Options RememberAnswerService(Options cfg)
    {
        if(!cfg.Remote)
            return cfg with {Endpoint="",Model="",Key="",AllowProjectApi=false};
        // Applying documents to a chat that still uses an older connection
        // must not silently change the most recently configured service.
        if(!options.Remote || answerService==null || cfg.Endpoint!=options.Endpoint || cfg.Model!=options.Model ||
            cfg.Key!=options.Key || cfg.Stream!=options.Stream)
            answerService=AnswerService.From(cfg);
        return cfg;
    }

    private static string AnswerModelLabel(Options cfg,bool installed) =>
        cfg.UsesApi ? "API 模型" : cfg.Project?.Strict==true || !installed && cfg.Project!=null ? "依据原文" :
        installed ? "本地模型" : "获取模型";

    private static string AnswerOrigin(Turn turn)
    {
        string source=turn switch
        {
            { State:"未找到依据" } => "资料检索",
            { State:var state } when state.StartsWith("填空稿") => "待补充",
            { Direct:true } or { DirectOnly:true } => "依据原文",
            { Remote:true } => "API 模型",
            _ => "本地模型"
        };
        return source+(turn.Revised?"  ·  已合并补充":"");
    }

    private void FitAnswerHeader()
    {
        double width=AnswerHeader.ActualWidth;
        ReferenceLabel.Visibility=ShowWhen(!stealth && width>=(options.QuestionWeb?528:495));
        HistoryLabel.Visibility=ShowWhen(history.Count>0 && width>=360);
    }

    private void CloseAnswerModelMenu()
    {
        if(answerModelMenu is not {} menu) return;
        answerModelMenu=null;
        menu.IsOpen=false;
    }

    private void OpenAnswerModels(object sender,RoutedEventArgs e)
    {
        if(!CanChooseAnswerModel) return;
        if(answerModelMenu is {IsOpen:true}) { CloseAnswerModelMenu(); return; }
        CloseFloatingMenus();
        var menu=answerModelMenu=CreateAnswerModelMenu();
        menu.Closed+=(_,_)=>{ if(answerModelMenu==menu) answerModelMenu=null; };
        menu.PreviewKeyDown+=(_,key)=>{
            if(key.Key!=Key.H || Keyboard.Modifiers!=(ModifierKeys.Control|ModifierKeys.Shift)) return;
            key.Handled=true;
            CloseAnswerModelMenu();
            if(!key.IsRepeat && CanChooseAnswerModel) SetPrivacy(true);
        };
        menu.IsOpen=true;
    }

    private ContextMenu CreateAnswerModelMenu()
    {
        var owner=currentChat;
        int scope=options.Scope;
        var menu=new ContextMenu {
            Style=(Style)FindResource("ActionMenu"),PlacementTarget=ModelEntry,Placement=PlacementMode.Bottom,
            VerticalOffset=5, MinWidth=222, MaxWidth=315
        };
        AutomationProperties.SetName(menu,"下一问的回答模型");
        void Add(string name,string hint,bool selected,Action click,bool enabled=true)
        {
            var stack=new StackPanel();
            stack.Children.Add(new TextBlock{Text=name,FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal});
            if(hint.Length>0)
            {
                var detail=new TextBlock{Text=hint,FontSize=12,Margin=new(0,3,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
                LabelInk(detail,"Muted");
                stack.Children.Add(detail);
            }
            var item=new MenuItem{Header=stack,IsChecked=selected,IsEnabled=enabled};
            AutomationProperties.SetName(item,name);
            AutomationProperties.SetHelpText(item,hint);
            item.Click+=(_,_)=>{
                CloseAnswerModelMenu();
                if(enabled && owner==currentChat && scope==options.Scope && CanChooseAnswerModel) click();
            };
            menu.Items.Add(item);
        }

        bool installed=LocalBrain.Installed, strict=options.Project?.Strict==true;
        bool extract=!installed && options.Project!=null;
        var service=ActiveAnswerService;
        if(strict) Add("仅依据资料回答","在「项目资料」中关闭后可切换模型",true,()=>Configure(true));
        Add(extract && !strict?"本机摘取原文":"本地模型",
            installed?LocalBrain.ModelId:extract?"未安装模型，直接查找项目资料":"未安装，点击获取本地模型",
            !strict && !options.UsesApi && (installed || extract),ChooseLocalAnswer,!strict);
        string apiHint=service==null?"尚未接入，打开模型设置":
            new Uri(service.Endpoint).Authority+"  ·  "+service.Model;
        Add("API 模型",apiHint,options.UsesApi,ChooseApiAnswer,!strict);
        if(installed || extract || strict)
            Add(installed?"本地模型信息":"获取本地模型","",false,()=>ShowLocalModels(this,new RoutedEventArgs()));
        Add("模型设置…","",false,()=>Configure(false,preferApi:true));
        return menu;
    }

    private void ChooseLocalAnswer()
    {
        if(!CanChooseAnswerModel || options.Project?.Strict==true) return;
        if(!LocalBrain.Installed && options.Project==null)
        {
            ShowLocalModels(this,new RoutedEventArgs());
            if(!CanChooseAnswerModel) return;
            if(!LocalBrain.Installed)
            {
                if(options.UsesApi) Notify("本地模型尚未安装，下一问仍会使用外部接口。");
                return;
            }
        }
        if(!options.Remote) return;
        answerService=ActiveAnswerService;
        ApplySettings(options with {Remote=false,AllowProjectApi=false},skipAuto:true);
    }

    private void ChooseApiAnswer()
    {
        if(!CanChooseAnswerModel || options.Project?.Strict==true || options.UsesApi) return;
        if(ActiveAnswerService==null){Configure(false,preferApi:true);return;}
        EnableAnswerApi(text=>MessageBox.Show(this,text,"允许 API 使用当前资料",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes);
    }

    private bool EnableAnswerApi(Func<string,bool> authorize)
    {
        if(!CanChooseAnswerModel || options.UsesApi || options.Project?.Strict==true || ActiveAnswerService is not {} service)
            return false;
        var owner=currentChat;
        var material=options.Project?.Topics;
        int scope=options.Scope;
        if(material!=null || currentChat.Reading.Enabled || options.QuestionWeb)
        {
            string message=$"允许 {new Uri(service.Endpoint).Authority} 使用当前聊天的相关资料吗？\n\n"+
                "从下一问开始，会发送问题、"+(material!=null?"相关原文片段、":"")+"必要的转写、本聊天的相关问答节选和要点。服务商可能收费或留存文字。"+
                (options.ModelAnalysis?"实时收听仅发送定稿。手动提问可另发相关片段分析，可能增加费用。":"")+
                (currentChat.Reading.Enabled || options.QuestionWeb?"相关网页摘录或内置说明也会随问题一起发送。":"")+
                (options.SmartTerms?"已启用智能提词，遇到新术语时会将问题片段发给该 API，每题最多增加一次可能收费的请求。":"")+
                "\n\n本次切换不会重发已有问题，也不会重新整理项目概览。";
            if(!authorize(message)) return false;
        }
        // A modal prompt can run nested dispatcher callbacks. Never grant a
        // different chat, endpoint or document set the approval just obtained.
        if(!CanChooseAnswerModel || currentChat!=owner || scope!=options.Scope || options.Project?.Strict==true ||
            !ReferenceEquals(material,options.Project?.Topics) || service!=ActiveAnswerService) return false;
        ApplySettings(service.Activate(options) with {AllowProjectApi=material!=null},skipAuto:true);
        if(options.UsesApi && options.ModelAnalysis && material==null && !currentChat.Reading.Enabled && !CanUseRestored)
            Notify("已切换到 API。收听时定稿后发送，手动提问可能多一次付费请求。");
        return options.UsesApi;
    }
}
