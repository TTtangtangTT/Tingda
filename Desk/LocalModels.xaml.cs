using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace EchoDesk;

public partial class LocalModels : Window
{
    private readonly string copyText;
    private readonly string total = ModelCatalog.DiskSize(ModelCatalog.Files.Sum(x => x.Bytes));
    private CancellationTokenSource? check;
    private CancellationTokenSource? install;
    private bool closed, closeAfterCancel;

    internal static void Open(Window owner, Options active) =>
        new LocalModels(active) { Owner = owner }.ShowDialog();

    internal LocalModels(Options active)
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 8);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 8);
        ModelList.ItemsSource = ModelCatalog.Models;
        ConfigList.ItemsSource = ModelCatalog.Details;
        InstallTitle.Text = $"未安装本地回答模型  ·  {ModelCatalog.DiskSize(ModelCatalog.Answer.Bytes)}";
        DownloadButton.ToolTip = ModelDownload.Source.AbsoluteUri;
        ModeText.Text = ModelCatalog.Mode(active);
        if (active.Remote && active.Project?.Strict != true)
            ModeText.SetResourceReference(TextBlock.ForegroundProperty, "AlertInk");
        copyText = ModelCatalog.Summary(active);
        CpuState.Text = LocalBrain.CpuSupported ? "CPU 支持 AVX2、FMA 和 BMI2" : "CPU 指令集不支持";
        if (!LocalBrain.CpuSupported)
        {
            CpuState.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            CpuWarning.Visibility = Visibility.Visible;
        }
        Footnote.Text = "以上为文件大小，运行时内存占用会变化。";
        Loaded += async (_, _) => await InspectAsync(false);
        Closing += (_, e) =>
        {
            if (install == null) return;
            e.Cancel = true;
            closeAfterCancel = true;
            StopInstall();
        };
        Closed += (_, _) => { closed = true; check?.Cancel(); install?.Cancel(); };
    }

    private void ModelWidthChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) ModelList.Tag = e.NewSize.Width < 430 ? "Narrow" : null;
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(copyText);
            CopyLabel.Text = "已复制";
            Footnote.Text = "已复制模型信息，不含项目资料、接口地址和密钥。";
        }
        catch (ExternalException)
        {
            CopyLabel.Text = "重新复制";
            Footnote.Text = "剪贴板正忙，请稍后再试。";
        }
    }

    private async void CheckClick(object sender, RoutedEventArgs e)
    {
        if (check != null) { check.Cancel(); return; }
        await InspectAsync(true);
    }

    private async void DownloadClick(object sender, RoutedEventArgs e) => await InstallAsync(null);

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        if (closed || install != null || check != null) return;
        var picker = new OpenFileDialog
        {
            Title = "选取已有的回答模型", Filter = "GGUF 模型|*.gguf|所有文件|*.*",
            FileName = LocalBrain.ModelName, CheckFileExists = true, Multiselect = false
        };
        if (picker.ShowDialog(this) == true) await InstallAsync(picker.FileName);
    }

    private void CancelInstallClick(object sender, RoutedEventArgs e) => StopInstall();

    private void StopInstall()
    {
        if (install == null || install.IsCancellationRequested) return;
        CancelInstall.IsEnabled = false;
        InstallMessage.Text = "正在取消并清理临时文件…";
        install.Cancel();
    }

    private void SetTransferring(bool busy)
    {
        InstallActions.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        TransferRow.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CancelInstall.IsEnabled = busy;
        CheckButton.IsEnabled = !busy;
        Dismiss.Content = busy ? "取消并关闭" : "关闭";
    }

    private async Task InstallAsync(string? selected)
    {
        if (closed || install != null || check != null || InstallCard.Visibility != Visibility.Visible) return;
        using var cancel = install = new CancellationTokenSource();
        SetTransferring(true);
        InstallMessage.Visibility = Visibility.Visible;
        InstallMessage.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        InstallMessage.Text = selected == null ? "正在连接 ModelScope…" : "正在检查选中的文件…";
        TransferBar.Value = 0;
        TransferBar.IsIndeterminate = true;
        var progress = new Progress<ModelDownload.Update>(p =>
        {
            if (closed || install != cancel || cancel.IsCancellationRequested) return;
            string operation = p.Stage switch
            {
                ModelDownload.Stage.Download => "正在下载",
                ModelDownload.Stage.Copy => "正在复制",
                _ => "正在校验 SHA-256"
            };
            TransferBar.IsIndeterminate = false;
            TransferBar.Value = 100d * p.Bytes / p.Total;
            InstallMessage.Text = $"{operation}  {TransferBar.Value:0.0}%  ·  {ModelCatalog.DiskSize(p.Bytes)} / {ModelCatalog.DiskSize(p.Total)}";
        });
        string note;
        bool failed = false;
        try
        {
            var outcome = await Task.Run(() => ModelDownload.InstallAsync(selected, progress, cancel.Token), cancel.Token);
            note = outcome == ModelDownload.Result.AlreadyHere
                ? "所选模型已在正确位置，并已通过 SHA-256 校验。"
                : "回答模型已安装到 brain 文件夹，并已通过 SHA-256 校验。";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            note = selected == null ? "已取消安装。再次下载会从头开始。" : "已取消导入，原文件未改动。";
        }
        catch (Exception error)
        {
            note = ModelDownload.Explain(error);
            failed = true;
        }
        finally
        {
            install = null;
            if (!closed) SetTransferring(false);
        }
        if (closed) return;
        if (closeAfterCancel) { Close(); return; }
        await InspectAsync(false);
        if (closed) return;
        if (InstallCard.Visibility == Visibility.Visible)
        {
            InstallMessage.Visibility = Visibility.Visible;
            InstallMessage.Text = note;
            InstallMessage.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Danger" : "Ink");
        }
        else Footnote.Text = note;
    }

    private void Status(string state, string hint, string[]? errors = null)
    {
        bool bad = errors is { Length: > 0 };
        FileState.Text = state;
        FileHint.Text = hint;
        FileState.SetResourceReference(TextBlock.ForegroundProperty, bad ? "Danger" : "Ink");
        Issues.Visibility = bad ? Visibility.Visible : Visibility.Collapsed;
        Issues.Text = bad ? string.Join(Environment.NewLine, errors!) : "";
    }

    internal async Task InspectAsync(bool verify, string? folder = null)
    {
        if (closed || check != null || install != null) return;
        using var cancel = check = new CancellationTokenSource();
        int count = ModelCatalog.Files.Length;
        CheckButton.IsEnabled = verify;
        InstallActions.IsEnabled = false;
        InstallMessage.Visibility = Visibility.Collapsed;
        CheckButton.Content = verify ? "取消校验" : "检查中";
        Status(verify ? $"正在校验 {count} 个文件…" : "正在检查本地文件…",
               verify ? $"正在读取 {total} 并比对 SHA-256，可随时取消。" : "只检查文件名和大小。");
        try
        {
            var root = folder ?? AppContext.BaseDirectory;
            var result = await Task.Run(() => ModelCatalog.Inspect(root, verify, cancel.Token), cancel.Token);
            if (closed) return;
            cancel.Token.ThrowIfCancellationRequested();
            InstallCard.Visibility = result.MissingAnswer ? Visibility.Visible : Visibility.Collapsed;
            InstallHint.Text = !LocalBrain.CpuSupported
                ? "这台电脑的 CPU 不支持本地回答，安装模型后仍无法使用。"
                : "其余组件也需要检查。请从听答安装包恢复下方列出的其他文件。";
            InstallHint.Visibility = !LocalBrain.CpuSupported || result.OtherProblems ? Visibility.Visible : Visibility.Collapsed;
            if (result.MissingAnswer && !result.OtherProblems)
            {
                Status("仅缺少本地回答模型", verify ? $"其他 {count - 1} 个文件已通过 SHA-256 校验。" : "语音转写和外部接口回答不需要此模型。");
                ModelScroll.ScrollToTop();
            }
            else if (result.Issues.Length > 0)
            {
                string hint = result.AnswerProblem && !result.MissingAnswer
                    ? "已保留原有模型。请检查读写权限，或将异常文件移到别处并重新校验，再安装模型。"
                    : "请从软件包恢复其他缺少或损坏的组件，再重新校验。";
                Status($"{result.Issues.Length} 个文件需要检查", hint, result.Issues);
                if (result.MissingAnswer) ModelScroll.ScrollToTop();
                else FileCard.BringIntoView();
            }
            else if (verify)
                Status($"{count} 个文件均通过 SHA-256 校验", "模型、词表和运行库与随附版本一致。");
            else
                Status($"本地文件齐全  ·  共 {total}", $"已核对 {count} 个文件的名称和大小，可进一步校验内容。");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            if (!closed) Status("已取消校验", "校验未完成，可以重新校验。");
        }
        finally
        {
            check = null;
            if (!closed)
            {
                CheckButton.Content = "校验文件";
                CheckButton.IsEnabled = true;
                InstallActions.IsEnabled = true;
            }
        }
    }
}
