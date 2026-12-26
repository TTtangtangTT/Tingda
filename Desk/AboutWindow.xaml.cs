using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

namespace EchoDesk;

public partial class AboutWindow : Window
{
    internal const string Email="yiyeservice@163.com";
    internal const string Home="https://tttangtangtt.github.io/Tingda/";
    internal const string Repository="https://github.com/TTtangtangTT/Tingda";

    public AboutWindow()
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 8);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 8);
        var assembly=typeof(AboutWindow).Assembly;
        VersionLabel.Text="v"+assembly.GetName().Version!.ToString(3);
        Contact.Text=Email;
        Site.ToolTip=Home;
        Source.ToolTip=Repository;
        Notice.Text=assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        using var reader = new StreamReader(assembly.GetManifestResourceStream("EchoDesk.License.txt")!);
        LicenseText.Text=reader.ReadToEnd().Trim();
        LicenseText.ScrollToHome();
    }

    private void CopyContact(object sender,RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Email);
            CopyAddress.Content="已复制";
            Notice.Text="邮箱已复制。反馈问题时，请隐去个人资料和 API 密钥。";
        }
        catch (ExternalException) { Notice.Text="剪贴板正忙，请稍后重试。"; }
    }

    private void OpenLink(object sender,RoutedEventArgs e)
    {
        string address=sender==Site ? Home : Repository;
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute=true }); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            Notice.Text="无法打开浏览器，请访问 "+address;
        }
    }
}
