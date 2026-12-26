using System.Windows;

namespace EchoDesk;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Palette.Apply(AppearanceData.Load());
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, args) => { if (sender is Window w && w == args.OriginalSource) Palette.SetCaption(w); }));
#if VERIFICATION
        if (e.Args is ["--verify", var folder])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = VerifyAsync(folder);
            return;
        }
#endif
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
