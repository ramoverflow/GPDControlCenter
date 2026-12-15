using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using GPDControl.Desktop.ViewModels;
using GPDControl.Desktop.Views;

namespace GPDControl.Desktop.Services;

/// <summary>
/// Owns the desktop lifetime: daemon client, tray icon and the main window.
/// Closing to the tray destroys the window (releasing its native/GPU
/// resources) and keeps only the tray icon and backing services alive; the
/// window is recreated from the retained view model when shown again.
/// </summary>
internal sealed class AppShell
{
    private readonly Application _app;
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly DaemonClient _client = new();
    private readonly AudioService _audio = new();
    private readonly SemaphoreSlim _pageGate = new(1, 1);

    private TrayIcon? _tray;
    private NativeMenuItem? _toggleItem;
    private NativeMenuItem? _exitItem;
    private MainWindow? _window;
    private MainWindowViewModel? _viewModel;
    private bool _shuttingDown;
    private bool _hidingToTray;
    private bool _cleanedUp;
    private long _lastTrayClick;
    private double _savedWidth = 1280;
    private double _savedHeight = 820;
    private bool _hasSavedGeometry;
    private bool _savedMaximized;

    public AppShell(Application app, IClassicDesktopStyleApplicationLifetime desktop)
    {
        _app = app;
        _desktop = desktop;
    }

    public void Start()
    {
        _desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _desktop.ShutdownRequested += OnShutdownRequested;
        AppStrings.Current.LanguageChanged += UpdateTrayTexts;
        CreateTray();

        var startMinimized = _desktop.Args?.Any(a =>
            a is "--minimized" or "--tray" or "-m") == true;
        if (!startMinimized) ShowWindow();
    }

    private void CreateTray()
    {
        try
        {
            using var iconStream = AssetLoader.Open(
                new Uri("avares://gpd-control-center/Assets/gpd-control-center.png"));
            _tray = new TrayIcon
            {
                Icon = new WindowIcon(iconStream),
                ToolTipText = "GPD Control Center",
                IsVisible = true
            };

            var menu = new NativeMenu();
            _toggleItem = new NativeMenuItem();
            _toggleItem.Click += (_, _) => Dispatcher.UIThread.Post(ToggleWindow);
            _exitItem = new NativeMenuItem();
            _exitItem.Click += (_, _) => Dispatcher.UIThread.Post(RequestExit);
            menu.Add(_toggleItem);
            menu.Add(new NativeMenuItemSeparator());
            menu.Add(_exitItem);
            menu.Opening += (_, _) => UpdateTrayTexts();

            _tray.Menu = menu;
            _tray.Clicked += OnTrayClicked;
            TrayIcon.SetIcons(_app, new TrayIcons { _tray });
            UpdateTrayTexts();
        }
        catch
        {
            _tray?.Dispose();
            _tray = null;
        }
    }

    private void OnTrayClicked(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var last = Interlocked.Exchange(ref _lastTrayClick, now);
        if (last == 0) return;
        if (Stopwatch.GetElapsedTime(last, now) > TimeSpan.FromMilliseconds(450)) return;

        Interlocked.Exchange(ref _lastTrayClick, 0);
        Dispatcher.UIThread.Post(ToggleWindow);
    }

    private void UpdateTrayTexts()
    {
        if (_toggleItem is null || _exitItem is null) return;
        var strings = AppStrings.Current;
        _toggleItem.Header = _window is null ? strings.TrayShowWindow : strings.TrayHideWindow;
        _exitItem.Header = strings.TrayExit;
        if (_tray is not null) _tray.ToolTipText = strings.TrayTooltip;
    }

    private void ShowWindow()
    {
        if (_window is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;
            existing.Show();
            existing.Activate();
            QueuePageActivation(true);
            UpdateTrayTexts();
            return;
        }

        _viewModel ??= new MainWindowViewModel(_client, _audio);
        var window = new MainWindow { DataContext = _viewModel };
        if (_hasSavedGeometry)
        {
            window.Width = Math.Max(window.MinWidth, _savedWidth);
            window.Height = Math.Max(window.MinHeight, _savedHeight);
        }
        _window = window;
        _desktop.MainWindow = window;
        window.Closing += OnWindowClosing;
        window.Closed += OnWindowClosed;
        window.Show();
        if (_savedMaximized) window.WindowState = WindowState.Maximized;
        window.Activate();
        QueuePageActivation(true);
        UpdateTrayTexts();
    }

    private void HideToTray()
    {
        if (_window is not { } window || _hidingToTray) return;
        SaveWindowGeometry(window);
        _hidingToTray = true;
        QueuePageActivation(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(_window, window)) window.Close();
        });
    }

    private void ToggleWindow()
    {
        if (_hidingToTray) return;
        if (_window is null) ShowWindow();
        else HideToTray();
    }

    private void SaveWindowGeometry(Window window)
    {
        _savedMaximized = window.WindowState == WindowState.Maximized;
        if (!_savedMaximized)
        {
            if (window.Bounds.Width > 0) _savedWidth = window.Bounds.Width;
            if (window.Bounds.Height > 0) _savedHeight = window.Bounds.Height;
        }
        _hasSavedGeometry = true;
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_shuttingDown) return;
        if (_hidingToTray) return;
        if (!UiPreferences.LoadCloseToTray())
        {
            _shuttingDown = true;
            Dispatcher.UIThread.Post(RequestExit);
            return;
        }

        e.Cancel = true;
        HideToTray();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _hidingToTray = false;
        if (sender is MainWindow window)
        {
            window.Closing -= OnWindowClosing;
            window.Closed -= OnWindowClosed;
            if (ReferenceEquals(_window, window)) _window = null;
            if (ReferenceEquals(_desktop.MainWindow, window)) _desktop.MainWindow = null;
        }
        UpdateTrayTexts();
    }

    private void QueuePageActivation(bool active)
    {
        var vm = _viewModel;
        if (vm is null) return;
        _ = SetPageActiveAsync(vm, active);
    }

    private async Task SetPageActiveAsync(MainWindowViewModel vm, bool active)
    {
        await _pageGate.WaitAsync();
        try
        {
            if (active) await vm.ResumeAsync();
            else await vm.SuspendAsync();
        }
        catch
        {
            // Page subscriptions are best-effort.
        }
        finally
        {
            _pageGate.Release();
        }
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        _shuttingDown = true;
        Cleanup();
    }

    private void RequestExit()
    {
        if (_cleanedUp) return;
        _shuttingDown = true;
        Cleanup();
        _desktop.Shutdown();
    }

    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        AppStrings.Current.LanguageChanged -= UpdateTrayTexts;
        try { _client.Dispose(); } catch { }
        try { _tray?.Dispose(); } catch { }
        _tray = null;
    }
}
