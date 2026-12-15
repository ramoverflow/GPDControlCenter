using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public AppStrings Strings { get; } = AppStrings.Current;

    private readonly DaemonClient _client;
    private readonly NavItem _dashboardNav;
    private readonly NavItem _tdpNav;
    private readonly NavItem _controllerNav;
    private readonly NavItem _winControlsNav;
    private readonly NavItem _settingsNav;
    private Snapshot? _snapshot;
    private bool _pageSuspended;

    [ObservableProperty] private PageViewModel _currentPage;
    [ObservableProperty] private NavItem? _selectedNavItem;
    [ObservableProperty] private string _connectionText = AppStrings.Current.ConnectingText;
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

        _dashboardNav = new NavItem { Name = AppStrings.Current.DashboardNav, Glyph = "◈", Page = dashboard };
        _tdpNav = new NavItem { Name = AppStrings.Current.TdpNav, Glyph = "◍", Page = tdp };
        _controllerNav = new NavItem { Name = AppStrings.Current.ControllerNav, Glyph = "◉", Page = controller };
        _winControlsNav = new NavItem { Name = "WinControls", Glyph = "⚙", Page = winControls };
        _settingsNav = new NavItem { Name = AppStrings.Current.SettingsNav, Glyph = "☰", Page = settings };
        NavItems.Add(_dashboardNav);
        NavItems.Add(_tdpNav);
        NavItems.Add(_controllerNav);
        NavItems.Add(_winControlsNav);
        NavItems.Add(_settingsNav);
        AppStrings.Current.LanguageChanged += OnLanguageChanged;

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
        if (!_pageSuspended) _ = value.Page.ActivateAsync();
    }

    public async Task SuspendAsync()
    {
        if (_pageSuspended) return;
        _pageSuspended = true;
        try { await CurrentPage.DeactivateAsync(); } catch { }
    }

    public async Task ResumeAsync()
    {
        if (!_pageSuspended) return;
        _pageSuspended = false;
        if (_snapshot is not null) CurrentPage.ApplySnapshot(_snapshot);
        try { await CurrentPage.ActivateAsync(); } catch { }
    }

    private void OnLanguageChanged()
    {
        _dashboardNav.Name = AppStrings.Current.DashboardNav;
        _tdpNav.Name = AppStrings.Current.TdpNav;
        _controllerNav.Name = AppStrings.Current.ControllerNav;
        _settingsNav.Name = AppStrings.Current.SettingsNav;
        if (!_client.IsConnected) ConnectionText = AppStrings.Current.ConnectingText;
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
            ConnectionText = Connected ? AppStrings.Current.ConnectedText : AppStrings.Current.DisconnectedText;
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
            ConnectionText = AppStrings.Current.RestartFailed(ex.Message);
        }
        await Task.CompletedTask;
    }

    private string FormatUptime(long seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours} {AppStrings.Current.HoursUnit} {t.Minutes} {AppStrings.Current.MinutesUnit}"
            : $"{t.Minutes} {AppStrings.Current.MinutesUnit} {t.Seconds} {AppStrings.Current.SecondsUnit}";
    }
}
