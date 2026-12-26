#if VERIFICATION
using System.IO;
using System.Windows;
namespace EchoDesk;

public partial class MainWindow
{
    private void VerifyNotice(string folder,Action<string> log)
    {
        var saved=look;
        try
        {
            foreach(var mode in new[]{"Light","Dark"})
            {
                PreviewLook(new Appearance(Mode:mode));
                var panel=new AboutWindow();
                string license=panel.LicenseText.Text;
                Verify(license.StartsWith("听答（Tingda）非商业使用许可协议") &&
                    new[]{"TTtangtangTT","禁止商业使用","非商业教学","书面许可","第三方许可",
                        AboutWindow.Email,AboutWindow.Repository}.All(v=>license.Contains(v)) &&
                    !license.Contains("译页"),"offline license and contact");
                var file=Path.Combine(AppContext.BaseDirectory,"LICENSE.txt");
                Verify(File.Exists(file) && File.ReadAllText(file).Replace("\r","").Trim()==license.Replace("\r","").Trim(),
                    "packaged and embedded licenses differ");
                Verify(panel.Contact.Text==AboutWindow.Email && panel.VersionLabel.Text=="v"+typeof(MainWindow).Assembly.GetName().Version!.ToString(3) &&
                    panel.Notice.Text.Contains("仅限非商业使用") && panel.CloseAbout.IsCancel,"about details, version and copyright");
                string shot(string name) => Path.Combine(folder,"about-"+mode+name+".png");
                Picture(panel.AboutRoot,612,689,shot(""));
                Verify(panel.LicenseText.IsReadOnly && panel.LicenseText.ViewportHeight>210 && panel.LicenseText.ExtentHeight>panel.LicenseText.ViewportHeight,"readable license");
                panel.LicenseText.ScrollToEnd();
                Picture(panel.AboutRoot,382,485,shot("-small"));
                Verify(panel.LicenseText.ViewportHeight>=68 && panel.CloseAbout.ActualWidth>=60 && panel.Source.ActualWidth>=80,"narrow license and links");
                panel.Close();
            }
            Picture(Root,842,521,Path.Combine(folder,"about-header.png"));
            Verify(BrandButton.ActualWidth>=86 && LicenseButton.ActualWidth>84 && Privacy.ActualWidth>=325,
                $"license link at minimum width: {BrandButton.ActualWidth}, {LicenseButton.ActualWidth}, {Privacy.ActualWidth}");
            log("PASS full offline license, version, contact, light/dark, compact layout and header links");
        }
        finally { PreviewLook(saved); }
    }
}
#endif
