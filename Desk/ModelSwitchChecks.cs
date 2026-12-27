#if VERIFICATION
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace EchoDesk;

public partial class MainWindow
{
    // Exercise the selector and its real ApplySettings path with synthetic
    // state only. No menu window, HTTP request, key store or model is opened.
    private void VerifyModelSwitch(string folder,Action<string> log)
    {
        Verify(session==null && preparation==null && active==null && pending.Count==0 &&
            current==null && history.Count==0 && speech.Count==0 && !compact && CanChooseAnswerModel,
            "model selector fixture requires an idle blank window");
        var originalChat=currentChat;
        var savedOptions=options;
        var savedService=answerService;
        var oldConsent=consented;
        string draft=Input.Text;
        var project=ProjectLibrary.Create(
            [new("检索方案.txt",[new("第 2 段","订单查询按商家编号和创建时间建立联合索引。")])],"",default)!;
        var api=new Options(Scene.Technical,project,true,"https://api.example.com/v1/chat/completions",
            "demo-chat","selector-test-key",Scope:3,Stream:false,AllowProjectApi:true);
        var connection=AnswerService.From(api)!;
        try
        {
            currentChat=new Chat();
            options=new();
            answerService=null;
            UpdateOptions();
            Verify(AnswerModelLabel(options,false)=="获取模型" && AnswerModelLabel(options,true)=="本地模型" &&
                AnswerModelLabel(options with {Project=project},false)=="依据原文" &&
                !EnableAnswerApi(_=>throw new Exception("missing connection prompted for consent")),
                "missing model and missing API entry");
            answerService=connection;
            Verify(EnableAnswerApi(_=>throw new Exception("asked for permission without documents")) &&
                options.UsesApi && !options.AllowProjectApi && !options.Stream && options.Key==api.Key &&
                history.Count==0 && preparation==null,"reuse configured service without replay");
            var prompt=new Turn("为什么要建立联合索引？","手动提问","",new Options(Scene.Technical),false) {
                State="已完成",Answer="商家编号用于定位商家，创建时间用于限定查询范围。",Config=null,
                Reference="检索方案.txt · 第 2 段",Revised=true
            };
            history.Add(prompt);
            ShowTurn(prompt);
            History.IsEnabled=true;
            HistoryLabel.Text="历史问题 1";
            ApplySettings(api,skipAuto:true);
            Verify(options.UsesApi && ActiveAnswerService==connection && EngineLabel.Text=="API 模型" &&
                AutomationProperties.GetName(ModelEntry).Contains("下一问") && Origin.Text.Contains("本地模型") &&
                !Origin.Text.Contains("API 模型") && Output.Text==prompt.Answer,"historical source versus next model");
            var menu=CreateAnswerModelMenu();
            var choices=menu.Items.Cast<MenuItem>().ToArray();
            Verify(choices.Count(x=>x.IsChecked)==1 && AutomationProperties.GetName(choices.Single(x=>x.IsChecked))=="API 模型" &&
                choices.Any(x=>AutomationProperties.GetName(x)=="模型设置…") &&
                choices.All(x=>!AutomationProperties.GetHelpText(x).Contains(api.Key)) &&
                !ModelEntry.ToolTip.ToString()!.Contains(api.Key) && !connection.ToString().Contains(api.Key),
                "model picker service, settings and key privacy");
            Picture(Root,1054,705,Path.Combine(folder,"model-switch.png"),menu);
            HistoryLabel.Text="历史问题 10000";
            Picture(Root,842,521,Path.Combine(folder,"model-switch-narrow.png"));
            Verify(ModelChevron.TranslatePoint(new Point(ModelChevron.ActualWidth,0),ModelEntry).X<=ModelEntry.ActualWidth-4 &&
                EngineLabel.TranslatePoint(new Point(EngineLabel.ActualWidth,0),ModelEntry).X<ModelEntry.ActualWidth-10,
                "selector chevron and model label fit the actual button");
            Verify(EngineLabel.ActualWidth>=49 && ReferenceLabel.Visibility==Visibility.Collapsed &&
                CheckReference.Visibility==Visibility.Visible &&
                CheckReference.TranslatePoint(new Point(CheckReference.ActualWidth,0),AnswerHeader).X<=
                Smaller.TranslatePoint(new Point(0,0),AnswerHeader).X+1,"narrow model and reference controls");

            answerService=connection with {Endpoint="https://other.invalid/v1/chat/completions"};
            Verify(ActiveAnswerService==connection,"current chat retains its own active service");
            int scope=options.Scope;
            choices[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Verify(!options.Remote && !options.AllowProjectApi && options.Key=="" && options.Endpoint=="" && options.Model=="" &&
                options.Scope>scope && ActiveAnswerService==connection && AnswerOptions(false).Key=="" &&
                AnswerOptions(false).Project?.Strict==!LocalBrain.Installed,"local model with a reusable but inactive API");
            var local=options;
            string message="";
            Verify(!EnableAnswerApi(text=>{message=text;return false;}) && options==local &&
                message.Contains("api.example.com") && message.Contains("原文") && message.Contains("问答节选和要点") && message.Contains("收费") &&
                !message.Contains(api.Key),"declined permission makes no change");
            Verify(!EnableAnswerApi(_=>{answerService=null;return true;}) && options==local &&
                ActiveAnswerService==null,"forgotten service cannot use a stale confirmation");
            answerService=connection;
            var queued=new Turn("旧问题","会议提问","",local,false);
            pending.Enqueue(queued);
            Verify(EnableAnswerApi(_=>true) && options.UsesApi && options.AllowProjectApi &&
                options.Key==api.Key && options.Model==api.Model && !options.Stream && options.Scope>local.Scope &&
                queued.Config==null && pending.Count==0 && preparation==null && currentChat.AutoAttempted &&
                history.Count==1 && current==prompt && Output.Text==prompt.Answer,"authorized switch without resending");
            // A stale command must not affect an updated scope.
            choices[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Verify(options.UsesApi,"stale model command");
            ApplySettings(api with {Project=project with {Strict=true}},skipAuto:true);
            Verify(!EnableAnswerApi(_=>throw new Exception("strict mode attempted consent")) &&
                !options.UsesApi && !options.AllowProjectApi && EngineLabel.Text=="依据原文" &&
                CreateAnswerModelMenu().Items.Cast<MenuItem>().Any(x=>!x.IsEnabled && AutomationProperties.GetName(x)=="API 模型"),
                "strict mode cannot be bypassed");
            answerModelMenu=CreateAnswerModelMenu();
            CloseFloatingMenus();
            Verify(answerModelMenu==null,"model menu detached before privacy mode");
            log("PASS model selector: API/local, reuse, stale command, consent, no replay, strict, history and narrow header");
        }
        finally
        {
            CloseAnswerModelMenu();
            CancelPreparation();
            ResetSession(true);
            currentChat=originalChat;
            options=savedOptions;
            answerService=savedService;
            consented=oldConsent;
            UpdateOptions();
            if(draft.Length!=0) Input.Text=draft;
        }
    }
}
#endif
