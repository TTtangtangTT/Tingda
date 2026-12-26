using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class Preferences : Window
{
    internal Options Result { get; private set; }
    private CancellationTokenSource? probe;
    private bool closed;
    private const string DefaultNote = "模型设置和密钥仅本次有效。切换模型会停止未完成的回答。";
    internal Preferences(Options current)
    {
        Result=current;
        InitializeComponent();
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-8);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-8);
        Title="问答设置";
        Shortcuts.ItemsSource=new Dictionary<string,string> {
            ["Ctrl + R"]="开始或停止收听",["Ctrl + J"]="立即断句",
            ["Ctrl + M"]="切换精简窗口",["Ctrl + L"]="定位到提问框",
            ["Ctrl + ,"]="调整外观和字体",["Ctrl + 0"]="恢复不透明",
            ["Ctrl + B"]="项目资料",["Ctrl + 滚轮"]="调整回答字号",
            ["Enter"]="提交问题",["Shift + Enter"]="插入换行"
        };
        Length.ItemsSource=new[]{"简明口述  ·  约 130 字","展开说明  ·  约 250 字"};
        Length.SelectedIndex=current.Detailed?1:0;
        LocalName.Text=LocalBrain.ModelId+"  ·  "+LocalBrain.Quantization;
        Provider.ItemsSource=new[]{"本地模型  ·  在本机运行","外部接口  ·  自行配置"};
        Provider.SelectedIndex=current.Remote?1:0;
        RefreshModelTip();
        Url.Text=current.Endpoint.Length>0?current.Endpoint:"https://api.openai.com/v1/chat/completions";
        Model.Text=current.Model;
        KeyBox.Password=current.Key;
        Url.TextChanged+=(_,_)=>{if(KeyBox.Password.Length>0) KeyBox.Clear(); Inform();};
        KeyBox.PasswordChanged+=(_,_)=>Inform();
        Model.TextChanged+=(_,_)=>Inform();
        Closed+=(_,_)=>{closed=true;probe?.Cancel();};
        Inform();
    }
    private void Inform(string text=DefaultNote,string color="Muted")
    {
        Detail.Text=text;
        Detail.SetResourceReference(TextBlock.ForegroundProperty,color);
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
        Save.Content=online?"启用外部接口":"应用";
        Inform();
    }
    private Options? Config()
    {
        string endpoint=Url.Text.Trim();
        if(endpoint.TrimEnd('/').EndsWith("/v1",StringComparison.OrdinalIgnoreCase))
            endpoint=endpoint.TrimEnd('/')+"/chat/completions";
        var c=Result with {
            Remote=Provider.SelectedIndex==1,Detailed=Length.SelectedIndex==1,
            Endpoint=endpoint,Model=Model.Text.Trim(),Key=Provider.SelectedIndex==1?KeyBox.Password.Trim():""
        };
        if(OnlineAnswer.Validate(c) is string error){Inform(error,"Danger");return null;}
        return c;
    }
    private async void TestConnection(object sender,RoutedEventArgs e)
    {
        if(probe!=null){probe.Cancel();return;}
        if(Config() is not {Remote:true} cfg) return;
        using var stop=probe=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        Save.IsEnabled=Provider.IsEnabled=Url.IsEnabled=Model.IsEnabled=KeyBox.IsEnabled=false;
        Test.Content="取消测试";
        Inform("正在连接 "+new Uri(cfg.Endpoint).Host+"…","Sea");
        try
        {
            await OnlineAnswer.ProbeAsync(cfg,stop.Token);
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
                Save.IsEnabled=Provider.IsEnabled=Url.IsEnabled=Model.IsEnabled=KeyBox.IsEnabled=true;
            }
        }
    }
    private void Apply(object sender,RoutedEventArgs e)
    {
        if(probe!=null || Config() is not { } c)return;
        Result=c;
        DialogResult=true;
    }
}
