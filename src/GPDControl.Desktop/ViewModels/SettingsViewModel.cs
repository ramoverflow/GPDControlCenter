using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public partial class SettingsViewModel : PageViewModel
{
    private readonly AudioService _audio;
    private bool _loaded;

    public override string Title => "设置";
    public override string Subtitle => "屏幕、音量、诊断、日志与关于";

    [ObservableProperty] private int _brightnessPercent = 50;
    [ObservableProperty] private bool _brightnessAvailable = true;
    [ObservableProperty] private double _volumePercent = 50;
    [ObservableProperty] private bool _muted;
    [ObservableProperty] private bool _audioAvailable;
    [ObservableProperty] private string _audioError = "";
    [ObservableProperty] private string _versionText = "GPD Control Center 1.0.0";
    [ObservableProperty] private string _footer = ProtocolInfo.FooterCredit;
    [ObservableProperty] private string _deviceText = "";
    [ObservableProperty] private string _logsText = "";
    [ObservableProperty] private string _diagnosticsSummary = "尚未运行";

    public ObservableCollection<DiagnosticItem> Diagnostics { get; } = new();

    public SettingsViewModel(DaemonClient client, AudioService audio) : base(client)
    {
        _audio = audio;
    }

    public override void ApplySnapshot(Snapshot s)
    {
        if (!_loaded)
        {
            BrightnessPercent = s.Brightness.Available ? s.Brightness.Percent : 50;
            BrightnessAvailable = s.Brightness.Available;
            VersionText = $"GPD Control Center {s.DaemonVersion}";
            DeviceText = $"{s.Device.Model} · {s.Device.Cpu} · {s.Device.Kernel}";
            _loaded = true;
        }
        else if (s.Brightness.Available)
        {
            BrightnessPercent = s.Brightness.Percent;
        }
        BrightnessAvailable = s.Brightness.Available;
    }

    public override async Task ActivateAsync()
    {
        await RefreshAudioAsync();
    }

    [RelayCommand]
    private async Task RefreshAudioAsync()
    {
        var state = await _audio.GetAsync();
        AudioAvailable = state.Available;
        AudioError = state.Error ?? "";
        VolumePercent = Math.Round(state.Volume * 100);
        Muted = state.Muted;
    }

    [RelayCommand]
    private async Task ApplyVolumeAsync()
    {
        await _audio.SetVolumeAsync(VolumePercent / 100.0);
        await RefreshAudioAsync();
    }

    [RelayCommand]
    private async Task ToggleMuteAsync()
    {
        await _audio.ToggleMuteAsync();
        await RefreshAudioAsync();
    }

    [RelayCommand]
    private async Task ApplyBrightnessAsync()
    {
        try
        {
            var state = await Client.SetBrightnessAsync(BrightnessPercent);
            if (state is not null) BrightnessAvailable = state.Available;
        }
        catch (Exception ex)
        {
            DiagnosticsSummary = ex.Message;
        }
    }

    [RelayCommand]
    private async Task RunDiagnosticsAsync()
    {
        try
        {
            var report = await Client.RunDiagnosticsAsync();
            Diagnostics.Clear();
            if (report is not null)
            {
                foreach (var item in report.Items) Diagnostics.Add(item);
                DiagnosticsSummary = report.AllOk ? "全部通过" : $"{report.Items.Count(x => !x.Ok)} 项失败";
            }
        }
        catch (Exception ex)
        {
            DiagnosticsSummary = ex.Message;
        }
    }

    [RelayCommand]
    private async Task LoadLogsAsync()
    {
        try
        {
            var logs = await Client.GetLogsAsync(300);
            LogsText = logs is null
                ? ""
                : string.Join("\n", logs.Entries.Select(x =>
                    $"{DateTimeOffset.FromUnixTimeMilliseconds(x.TimestampMs).LocalDateTime:HH:mm:ss} {x.Level.ToUpperInvariant(),-5} {x.Message}"));
        }
        catch (Exception ex)
        {
            LogsText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task OpenConfigFolderAsync()
    {
        try
        {
            Process.Start(new ProcessStartInfo("/usr/bin/xdg-open", "/etc/gpd-control-center") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            DiagnosticsSummary = ex.Message;
        }
        await Task.CompletedTask;
    }
}
