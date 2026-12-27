using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class Preferences : Window
{
    internal Options Result { get; private set; }
    private CancellationTokenSource? probe;
    private bool closed;
    private string? authority;
    private readonly bool web, hadDisk;
    private bool changed;
    internal AnswerService? EditedService {get;private set;}
    internal bool Remember=>RememberApi.IsChecked==true;
    internal bool Forget {get;private set;}
    internal Preferences(Options current,AnswerService? service=null,bool preferApi=false,bool? persisted=null,bool hasWeb=false)
    {
        Result=current;
        web=hasWeb;
        hadDisk=persisted==true;
        InitializeComponent();
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-8);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-8);
        Shortcuts.ItemsSource=new Dictionary<string,string> {
            ["Ctrl + R"]="开始或停止收听",["Ctrl + J"]="立即断句",
            ["Ctrl + M"]="切换精简窗口",["Ctrl + L"]="定位到提问框",
            ["Ctrl + ,"]="调整外观和字体",["Ctrl + 0"]="恢复不透明",
            ["Ctrl + B"]="项目资料",["Ctrl + 滚轮"]="调整回答字号",
            ["Enter"]="提交问题",["Shift + Enter"]="插入换行"
        };
        Length.ItemsSource=new[]{"简明 · 约 130 字","展开 · 约 250 字"};
        Length.SelectedIndex=current.Detailed?1:0;
        LocalName.Text=LocalBrain.ModelId+"  ·  "+LocalBrain.Quantization;
        Provider.ItemsSource=new[]{"本地模型","API 模型 · 外部接口"};
        Provider.SelectedIndex=current.Remote || preferApi?1:0;
        ModelAnalysis.IsChecked=current.ModelAnalysis;
        ModelAnalysis.IsEnabled=current.Project?.Strict!=true;
        ModelAnalysis.Checked+=(_,_)=>RefreshPrivacy();
        ModelAnalysis.Unchecked+=(_,_)=>RefreshPrivacy();
        RefreshModelTip();
        FlashPreset.Content=OnlineAnswer.DeepSeekFlash;
        ProPreset.Content=OnlineAnswer.DeepSeekPro;
        var saved=current.Remote?current:service?.Activate(current)??current;
        Url.Text=saved.Endpoint.Length>0?saved.Endpoint:"https://api.openai.com/v1/chat/completions";
        authority=Authority(Url.Text);
        Model.Text=saved.Model;
        if(saved.Remote && saved.Endpoint.Length>0 && authority!=null) KeyBox.Password=saved.Key;
        Stream.IsChecked=saved.Stream;
        RememberApi.IsChecked=persisted??true;
        ForgetApi.Visibility=service!=null || current.Remote || hadDisk?Visibility.Visible:Visibility.Collapsed;
        ServiceHint.Text=service==null && !current.Remote?"配置一次 API，随后可在「回答建议」旁切换模型。":
            (hadDisk?"已保存在本机":"本次运行可用")+"  ·  "+Questions.Limit(saved.Model,32);
        AllowProjectApi.Visibility=current.Project==null ? Visibility.Collapsed : Visibility.Visible;
        AllowProjectApi.IsEnabled=current.Project is {Strict:false};
        AllowProjectApi.IsChecked=current.Remote && AllowProjectApi.IsEnabled && current.AllowProjectApi;
        Url.TextChanged+=(_,_)=>{
            var next=Authority(Url.Text);
            if(next==null || !string.Equals(authority,next,StringComparison.OrdinalIgnoreCase)) KeyBox.Clear();
            authority=next;
            ServiceChanged();
        };
        KeyBox.PasswordChanged+=(_,_)=>ServiceChanged();
        Model.TextChanged+=(_,_)=>ServiceChanged();
        Stream.Click+=(_,_)=>{changed=true;RefreshModelOptions();};
        AllowProjectApi.Checked+=(_,_)=>RefreshPrivacy();
        AllowProjectApi.Unchecked+=(_,_)=>RefreshPrivacy();
        Closed+=(_,_)=>{closed=true;probe?.Cancel();};
        RefreshModelOptions();
        RefreshPrivacy();
    }
    private void Inform(string? text=null,string color="Muted")
    {
        Detail.Text=text??(Provider.SelectedIndex!=1?"切换模型会停止正在生成的回答，已有概览和原文索引会保留。":
            Remember?"使用当前 Windows 账户加密保存 API 配置。重启后可直接切换，不保存资料授权。":
            hadDisk?"仅本次使用。应用后会移除本机保存的 API 配置。":"仅本次使用。退出听答后清除 API 配置。");
        Detail.SetResourceReference(TextBlock.ForegroundProperty,color);
    }
    private void ShowApi(object sender,RoutedEventArgs e)=>Provider.SelectedIndex=1;
    private void RememberChanged(object sender,RoutedEventArgs e){changed=true;RefreshModelOptions();}
    private void ForgetClick(object sender,RoutedEventArgs e)
    {
        if(probe!=null || MessageBox.Show(this,"删除本机保存的 API 配置，并让所有已打开的聊天停止使用 API？项目资料、概览和问答会保留。",
            "删除 API 配置",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        Forget=true;
        DialogResult=true;
    }
    private void RefreshModelTip()
    {
        LocalTip.Text=LocalBrain.Installed
            ? "SenseVoiceSmall 负责语音转写，Qwen3 负责生成回答。\n可离线使用，无需 API 密钥。首次使用时会加载模型。"
            : "转写模型已随程序提供。要在本机生成回答，请点右上角「本地模型信息」，下载模型或选取已有文件。";
    }
    private void ShowLocalModels(object sender,RoutedEventArgs e)
    {
        LocalModels.Open(this,Result);
        RefreshModelTip();
    }
    private void ProviderChanged(object sender,SelectionChangedEventArgs e)
    {
        bool online=Provider.SelectedIndex==1;
        LocalPane.Visibility=online?Visibility.Collapsed:Visibility.Visible;
        OnlinePane.Visibility=online?Visibility.Visible:Visibility.Collapsed;
        AllowProjectApi.IsChecked=false;
        RefreshPrivacy();
        RefreshModelOptions();
        SettingsPane.ScrollToTop();
    }
    private static string? Authority(string text) =>
        Uri.TryCreate(text.Trim(),UriKind.Absolute,out var uri) && uri.UserInfo.Length==0 &&
        (uri.Scheme=="https" || (uri.Scheme=="http" && uri.IsLoopback)) && uri.Host.Length>0
            ? uri.GetLeftPart(UriPartial.Authority) : null;

    private void UseDeepSeek(object sender,RoutedEventArgs e)
    {
        Url.Text=OnlineAnswer.DeepSeekEndpoint;
        Model.Text=OnlineAnswer.DeepSeekFlash;
        KeyBox.Focus();
    }
    private void PickModel(object sender,RoutedEventArgs e)
    {
        Model.Text=sender==ProPreset ? OnlineAnswer.DeepSeekPro : OnlineAnswer.DeepSeekFlash;
    }
    private void ServiceChanged()
    {
        changed=true;
        // Sharing is scoped to the current chat, endpoint, account and model.
        AllowProjectApi.IsChecked=false;
        RefreshModelOptions();
    }
    private void RefreshModelOptions()
    {
        string endpoint=OnlineAnswer.NormalizeEndpoint(Url.Text);
        bool official=OnlineAnswer.IsDeepSeek(endpoint);
        DeepSeekModels.Visibility=official ? Visibility.Visible : Visibility.Collapsed;
        ModelHint.Visibility=official ? Visibility.Collapsed : Visibility.Visible;
        if(Provider.SelectedIndex==1 && official && Model.Text.Trim().Equals("deepseek",StringComparison.OrdinalIgnoreCase))
            Inform($"请把模型名 deepseek 改为 {OnlineAnswer.DeepSeekFlash} 或 {OnlineAnswer.DeepSeekPro}。","Danger");
        else Inform();
    }
    private void RefreshPrivacy()
    {
        var project=Result.Project;
        AnalysisHint.Text=project?.Strict==true?"仅依据资料回答时，暂停模型分析。":
            ModelAnalysis.IsChecked!=true?"从原话和历史问答中筛选相关片段。":
            Provider.SelectedIndex==1?"用当前模型提炼长问题、总结对话，可能多一次付费请求。":
            "由本地模型提炼长问题、总结较早对话，可能需要多等一会儿。";
        bool allow=project is {Strict:false} && AllowProjectApi.IsChecked==true;
        Save.Content=Provider.SelectedIndex!=1 ? "应用" : project!=null && !allow ? "保存配置" : "应用并使用 API";
        if(project==null)
            PrivacyTip.Text="外部模型会收到问题、相关转写和本聊天的相关问答节选和要点。语音留在本机。请确认有权分享，服务商可能收费或留存文字。";
        else if(project.Strict)
            PrivacyTip.Text="已开启「仅依据资料回答」，问题和资料都留在本机。要使用外部模型，请先在项目资料中关闭此选项。";
        else
            PrivacyTip.Text=(allow ? "将发送" : "未勾选时仅用本地模型，未安装则查找原文。勾选后会发送")+
                "问题、相关资料、转写和本聊天的相关问答节选和要点"+
                "。"+
                "请确认有权分享，服务商可能收费或留存文字。";
        if(ModelAnalysis.IsChecked==true && project?.Strict!=true)PrivacyTip.Text+="分析时会另发相关发言或已允许参考的历史片段。";
        if(web && (project==null || allow))PrivacyTip.Text+="相关网页摘录或内置说明也会随问题发送。";
    }
    private Options? Config()
    {
        bool online=Provider.SelectedIndex==1;
        var c=Result with {
            ModelAnalysis=ModelAnalysis.IsChecked==true,Remote=online,Detailed=Length.SelectedIndex==1,Stream=Stream.IsChecked==true,
            Endpoint=OnlineAnswer.NormalizeEndpoint(Url.Text),Model=Model.Text.Trim(),Key=online?KeyBox.Password.Trim():"",
            AllowProjectApi=online && Result.Project is {Strict:false} && AllowProjectApi.IsChecked==true
        };
        if(OnlineAnswer.Validate(c) is string error){Inform(error,"Danger");return null;}
        return c;
    }
    private async void TestConnection(object sender,RoutedEventArgs e)
    {
        if(probe!=null){probe.Cancel();return;}
        if(Config() is not {Remote:true} cfg) return;
        using var stop=probe=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        SetTesting(true);
        Test.Content="取消测试";
        Inform("正在连接 "+new Uri(cfg.Endpoint).Host+"…","Sea");
        try
        {
            await OnlineAnswer.ProbeAsync(cfg with {Project=null,AllowProjectApi=false},stop.Token);
            if(!closed) Inform("连接成功。已收到模型返回的文字。","Sea");
        }
        catch(OperationCanceledException){if(!closed) Inform("测试已取消或超时，请检查地址和模型。","AlertInk");}
        catch(Exception ex){if(!closed) Inform(ex is InvalidOperationException?ex.Message:"连接失败，请核对地址、模型和密钥。","Danger");}
        finally
        {
            probe=null;
            if(!closed)
            {
                Test.Content="测试连接";
                SetTesting(false);
            }
        }
    }
    private void SetTesting(bool testing)
    {
        Save.IsEnabled=Provider.IsEnabled=Url.IsEnabled=Model.IsEnabled=KeyBox.IsEnabled=!testing;
        DeepSeekPreset.IsEnabled=DeepSeekModels.IsEnabled=Stream.IsEnabled=!testing;
        RememberApi.IsEnabled=ForgetApi.IsEnabled=!testing;
        ModelAnalysis.IsEnabled=!testing && Result.Project?.Strict!=true;
        AllowProjectApi.IsEnabled=!testing && Result.Project is {Strict:false};
    }
    internal bool PrepareResult()
    {
        if(probe!=null || Config() is not { } c)return false;
        EditedService=c.Remote?AnswerService.From(c):changed?AnswerService.From(c with {Key=KeyBox.Password.Trim()}):null;
        // Incomplete edits in the hidden API pane must never prevent the
        // local choice or overwrite a working saved connection.
        Result=c.Remote?c:c with {Endpoint="",Model="",Key="",AllowProjectApi=false};
        return true;
    }
    private void Apply(object sender,RoutedEventArgs e)
    {
        if(!PrepareResult())return;
        DialogResult=true;
    }
}
