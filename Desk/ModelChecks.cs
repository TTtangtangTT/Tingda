#if VERIFICATION
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;
public partial class MainWindow
{
    private async Task VerifyLocalModels(string folder, Action<string> log)
    {
        string root = Environment.GetEnvironmentVariable("ECHODESK_TEST_ASSETS") ?? AppContext.BaseDirectory;
        string Shot(string name) => Path.Combine(folder, name + ".png");
        var saved = options;
        var appearance = look;
        var remote = new Options(Remote:true, Key:"dummy-model-check-secret", Model:"model-name-not-for-export",
            Endpoint:"https://private.invalid/v1/chat/completions");
        var project = ProjectLibrary.Create([], "测试资料不得出现在复制信息中", CancellationToken.None)!;
        var strict = remote with { Project=project with { Strict=true } };
        string text = ModelCatalog.Summary(strict);
        Verify(ModelCatalog.Models.All(m=>text.Contains(m.Name) && text.Contains(m.File)) &&
            !text.Contains(remote.Key) && !text.Contains(remote.Model) && !text.Contains("private.invalid") &&
            !text.Contains(project.Notes) && text.Contains("仅依据资料"), "copied information must not include private content");
        try
        {
            PreviewLook(new Appearance(Mode:"Light"));
            options = new();
            UpdateOptions();
            Verify(ModelEntry.Visibility == Visibility.Visible && EngineBadge.Visibility == Visibility.Collapsed &&
                ModelEntry.ToolTip.ToString()!.Contains(LocalBrain.ModelId), "model entry in local mode");
            Picture(Root,842,521,Shot("model-home-narrow"));
            var cfg = new Preferences(options);
            Picture((FrameworkElement)cfg.Content,574,629,Shot("model-settings"));
            Verify(cfg.ModelsButton.Visibility==Visibility.Visible && cfg.LocalName.Text.Contains(LocalBrain.ModelId),"settings link");
            cfg.Provider.SelectedIndex=1;
            Verify(cfg.ModelsButton.Visibility==Visibility.Visible && cfg.OnlinePane.Visibility==Visibility.Visible &&
                !cfg.Result.Remote && cfg.Result.Key.Length==0,"view info does not apply pending provider");
            Picture((FrameworkElement)cfg.Content,424,394,Shot("model-settings-small"));
            cfg.Close();
            options=remote;
            UpdateOptions();
            Verify(ModelEntry.Visibility==Visibility.Collapsed && EngineLabel.Text=="外部接口","no misleading local action on remote label");
            options=strict;
            UpdateOptions();
            Verify(ModelEntry.Visibility==Visibility.Collapsed && EngineLabel.Text=="依据原文","strict label");
            options=new();
            UpdateOptions();

            var info = new LocalModels(options);
            await info.InspectAsync(false,root);
            Verify(info.FileState.Text.Contains("齐全") && !info.FileState.Text.Contains("通过") &&
                info.Issues.Visibility==Visibility.Collapsed,"initial file status: "+info.Issues.Text);
            Picture(info.ModelRoot,614,669,Shot("model-info"));
            log($"Info panel height {info.ModelScroll.ExtentHeight}/{info.ModelScroll.ViewportHeight}, {info.FileState.Text}");
            Verify(info.ModelList.Items.Count==3 && info.CheckButton.IsEnabled &&
                info.ModelScroll.ScrollableWidth<1 && info.ModelScroll.ScrollableHeight<1, "default view fits");
            var job=info.InspectAsync(true,root);
            Verify((string)info.CheckButton.Content=="取消校验","cancel available during check");
            info.CheckButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await job;
            Verify(info.FileState.Text.Contains("取消") && info.CheckButton.IsEnabled,"cancel does not count as success");
            await info.InspectAsync(true,root);
            Verify(info.FileState.Text.Contains("通过 SHA-256 校验") && info.Issues.Visibility==Visibility.Collapsed, "full file check: "+info.Issues.Text);
            Picture(info.ModelRoot,614,669,Shot("model-checked"));
            Picture(info.ModelRoot,394,359,Shot("model-small"));
            Verify(info.ModelScroll.ScrollableHeight>0 && info.ModelScroll.ScrollableWidth<1,"small dialog scrolls vertically");
            info.ModelScroll.ScrollToBottom();
            Picture(info.ModelRoot,394,359,Shot("model-small-bottom"));
            info.Close();

            PreviewLook(new Appearance(Mode:"Dark",Accent:"#7251DD"));
            var api = new LocalModels(remote);
            await api.InspectAsync(false,root);
            Picture(api.ModelRoot,614,669,Shot("model-night"));
            Verify(api.ModeText.Text.Contains("外部接口") && api.ModeText.Text.Contains("本机转写"),"remote mode description");
            var fixture = Directory.CreateDirectory(Path.Combine(folder,"fixtures","model-"+Guid.NewGuid().ToString("N"))).FullName;
            Directory.CreateDirectory(Path.Combine(fixture,"speech"));
            var wrong = Path.Combine(fixture, "speech",Transcriber.Vocabulary.Name);
            File.WriteAllBytes(wrong, new byte[Transcriber.Vocabulary.Bytes]);
            File.WriteAllBytes(Path.Combine(fixture, "speech",Transcriber.Detector.Name), [0,1]);
            await api.InspectAsync(false,fixture);
            Verify(api.Issues.Text.Contains("缺少 brain/") && api.Issues.Text.Contains("大小不符 speech/silero_vad.onnx") &&
                !api.Issues.Text.Contains("tokens.txt"), "metadata check reports missing and short files only");
            await api.InspectAsync(true,fixture);
            Verify(api.Issues.Text.Contains("校验不符 speech/tokens.txt") && api.Issues.Visibility == Visibility.Visible,
                "hash check catches damaged file of correct size");
            api.ModelScroll.ScrollToBottom();
            Picture(api.ModelRoot,456,545,Shot("model-missing"));
            api.Close();
            var ending=new LocalModels(strict);
            var pendingCheck=ending.InspectAsync(true,root);
            ending.Close();
            await pendingCheck;
            Verify(ending.ModeText.Text.Contains("仅依据资料") && !ending.FileState.Text.Contains("通过"),"closing cancels check");
            log("PASS model panel, light/dark, narrow screen, local, remote, strict, privacy, 7 SHA-256 hashes, missing/truncated/damaged, cancellation");
        }
        finally
        {
            options=saved;
            PreviewLook(appearance);
            UpdateOptions();
        }
    }
}
#endif
