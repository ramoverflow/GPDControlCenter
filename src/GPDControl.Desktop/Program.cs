using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GPDControl.Desktop.Services;

namespace GPDControl.Desktop;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--ui"))
        {
            var lifetimeCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return lifetimeCode != 0 ? lifetimeCode : App.ExitCode;
        }
        return TrayHost.Run(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}

public partial class App : Application
{
    internal static int ExitCode { get; set; }
    private AppShell? _shell;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _shell = new AppShell(desktop);
            _shell.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
