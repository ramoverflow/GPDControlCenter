using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using GPDControl.Desktop.ViewModels;
using GPDControl.Desktop.Views;

namespace GPDControl.Desktop.Services;

/// <summary>
/// Child UI process. The tray host starts this process on demand and asks it
/// to close when the window should be hidden. The close either exits the whole
/// app (when close-to-tray is disabled) or only this UI process (exit code 0),
/// allowing the tray host to keep running while every UI/GPU allocation is
/// released.
/// </summary>
internal sealed class AppShell
{
    public const int ExitCodeKeepTray = 0;
    public const int ExitCodeQuitApp = 42;

    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly DaemonClient _client = new();
    private readonly AudioService _audio = new();
    private MainWindow? _window;
    private bool _exiting;
    private bool _cleanedUp;

    public AppShell(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _desktop = desktop;
    }

    public void Start()
    {
        _desktop.ShutdownRequested += OnShutdownRequested;

        var vm = new MainWindowViewModel(_client, _audio);
        var window = new MainWindow { DataContext = vm };
        var geometry = UiPreferences.LoadWindowGeometry();
        if (geometry.Width > 0)
            window.Width = Math.Max(window.MinWidth, geometry.Width);
        if (geometry.Height > 0)
            window.Height = Math.Max(window.MinHeight, geometry.Height);

        _window = window;
        _desktop.MainWindow = window;
        window.Closing += OnWindowClosing;
        window.Closed += OnWindowClosed;
        window.Show();
        if (geometry.Maximized) window.WindowState = WindowState.Maximized;
        window.Activate();

        if (_desktop.Args?.Contains("--control-stdin") == true)
            StartControlReader();
    }

    private void StartControlReader()
    {
        _ = Task.Run(() =>
        {
            try
            {
                while (true)
                {
                    var line = Console.In.ReadLine();
                    if (line is null)
                    {
                        Dispatcher.UIThread.Post(CloseFromHost);
                        break;
                    }
                    line = line.Trim();
                    if (line is "hide" or "quit" or "close")
                    {
                        Dispatcher.UIThread.Post(CloseFromHost);
                        break;
                    }
                    if (line == "show")
                        Dispatcher.UIThread.Post(ActivateWindow);
                }
            }
            catch
            {
                Dispatcher.UIThread.Post(CloseFromHost);
            }
        });
    }

    private void ActivateWindow()
    {
        if (_window is not { } window) return;
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Show();
        window.Activate();
    }

    private void CloseFromHost()
    {
        if (_exiting) return;
        _exiting = true;
        App.ExitCode = ExitCodeKeepTray;
        SaveGeometry();
        if (_window is { } window)
        {
            try { window.Close(); }
            catch { _desktop.Shutdown(); }
        }
        else
        {
            _desktop.Shutdown();
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_exiting) return;
        _exiting = true;
        SaveGeometry();
        var closeToTray = UiPreferences.LoadCloseToTray();
        App.ExitCode = closeToTray ? ExitCodeKeepTray : ExitCodeQuitApp;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is MainWindow window)
        {
            window.Closing -= OnWindowClosing;
            window.Closed -= OnWindowClosed;
        }
    }

    private void SaveGeometry()
    {
        if (_window is not { } window) return;
        var previous = UiPreferences.LoadWindowGeometry();
        var width = previous.Width > 0 ? previous.Width : window.Bounds.Width;
        var height = previous.Height > 0 ? previous.Height : window.Bounds.Height;
        if (window.WindowState == WindowState.Normal && window.Bounds.Width > 0 && window.Bounds.Height > 0)
        {
            width = window.Bounds.Width;
            height = window.Bounds.Height;
        }
        UiPreferences.SaveWindowGeometry(width, height, window.WindowState == WindowState.Maximized);
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        _exiting = true;
        Cleanup();
    }

    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        try { _client.Dispose(); } catch { }
    }
}
