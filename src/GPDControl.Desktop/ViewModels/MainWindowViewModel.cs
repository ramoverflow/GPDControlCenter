using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly DaemonClient _client;
    private Snapshot? _snapshot;

    [ObservableProperty] private PageViewModel _currentPage;
    [ObservableProperty] private NavItem? _selectedNavItem;
    [ObservableProperty] private string _connectionText = "正在连接守护进程…";
    [ObservableProperty] private bool _connected;
    public bool NotConnected => !Connected;
    [ObservableProperty] private string _deviceText = "GPD Win Max 2";
    [ObservableProperty] private string _daemonText = "gpd-daemon 1.0.0";
    [ObservableProperty] private string _uptimeText = "";
    [ObservableProperty] private string _footer = ProtocolInfo.FooterCredit;

    public ObservableCollection<NavItem> NavItems { get; } = new();

    public MainWindowViewModel(DaemonClient client, AudioService audio)
    {
        _client = client;

        var dashboard = new DashboardViewModel(client);
        var tdp = new TdpViewModel(client);
        var controller = new ControllerViewModel(client);
        var winControls = new WinControlsViewModel(client);
        var settings = new SettingsViewModel(client, audio);

        NavItems.Add(new NavItem { Name = "概览", Glyph = "◈", Page = dashboard });
        NavItems.Add(new NavItem { Name = "TDP 与风扇", Glyph = "◍", Page = tdp });
        NavItems.Add(new NavItem { Name = "控制器", Glyph = "◉", Page = controller });
        NavItems.Add(new NavItem { Name = "WinControls", Glyph = "⚙", Page = winControls });
        NavItems.Add(new NavItem { Name = "设置", Glyph = "☰", Page = settings });

        _currentPage = dashboard;
        _selectedNavItem = NavItems[0];

        _client.ConnectionChanged += OnConnectionChanged;
        _client.SnapshotReceived += OnSnapshot;
        _client.MetricsReceived += OnMetrics;
        _client.ToastReceived += OnToast;
    }

    partial void OnSelectedNavItemChanged(NavItem? value)
    {
        if (value is null) return;
        var previous = CurrentPage;
        CurrentPage = value.Page;
        if (_snapshot is not null) value.Page.ApplySnapshot(_snapshot);
        if (!ReferenceEquals(previous, value.Page)) _ = previous.DeactivateAsync();
        _ = value.Page.ActivateAsync();
    }

    private void OnConnectionChanged(string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ConnectionText = text;
            Connected = _client.IsConnected;
            OnPropertyChanged(nameof(NotConnected));
        });
    }

    private void OnSnapshot(Snapshot snapshot)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _snapshot = snapshot;
            DeviceText = $"{snapshot.Device.Model}  ·  {snapshot.Device.Cpu}";
            DaemonText = $"gpd-daemon {snapshot.DaemonVersion}";
            UptimeText = FormatUptime(snapshot.UptimeSeconds);
            Connected = _client.IsConnected;
            OnPropertyChanged(nameof(NotConnected));
            ConnectionText = Connected ? "已连接" : "未连接";
            CurrentPage.ApplySnapshot(snapshot);
        });
    }

    private void OnMetrics(Metrics metrics)
    {
        // Full state is pushed as well; metrics are kept for future low-latency charts.
    }

    private void OnToast(ToastDto toast)
    {
        Dispatcher.UIThread.Post(() => ConnectionText = toast.Message);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        try
        {
            var snap = await _client.GetSnapshotAsync();
            if (snap is not null) OnSnapshot(snap);
        }
        catch (Exception ex)
        {
            ConnectionText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task RestartDaemonAsync()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/pkexec", "systemctl restart gpd-daemon")
            {
                UseShellExecute = false
            };
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex)
        {
            ConnectionText = $"重启失败: {ex.Message}";
        }
        await Task.CompletedTask;
    }

    private static string FormatUptime(long seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} 小时 {t.Minutes} 分" : $"{t.Minutes} 分 {t.Seconds} 秒";
    }
}
