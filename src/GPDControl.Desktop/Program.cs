using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GPDControl.Desktop.Services;
using GPDControl.Desktop.ViewModels;
using GPDControl.Desktop.Views;

namespace GPDControl.Desktop;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
        => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var client = new DaemonClient();
            var audio = new AudioService();
            var window = new MainWindow
            {
                DataContext = new MainWindowViewModel(client, audio)
            };
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) => client.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
