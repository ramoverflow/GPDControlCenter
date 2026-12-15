using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public partial class SettingsViewModel : PageViewModel
{
    private const int DebounceMs = 120;
    private const int FeedbackGraceMs = 1200;

    private readonly AudioService _audio;
    private bool _loaded;

    // Brightness edits are applied live. While a slider change or its RPC is
    // pending, incoming snapshots must not overwrite the value, otherwise the
    // one-second state push makes the slider jump back to the old level.
    private CancellationTokenSource? _brightnessCts;
    private bool _brightnessPending;
    private bool _brightnessInitializing;
    private long _brightnessGraceUntil;

    // Audio is a UI-local service (wpctl). Changes are applied live and the
    // current sink state is polled while this page is visible.
    private CancellationTokenSource? _volumeCts;
    private bool _volumePending;
    private bool _volumeInitializing;
    private long _volumeGraceUntil;
    private DispatcherTimer? _audioTimer;
    private bool _audioPollBusy;

    public override string Title => Strings.SettingsTitle;
    public override string Subtitle => Strings.SettingsSubtitle;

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
    [ObservableProperty] private string _diagnosticsSummary = AppStrings.Current.DiagnosticsNotRun;
    [ObservableProperty] private int _languageIndex;
    [ObservableProperty] private bool _closeToTray;
    [ObservableProperty] private bool _autoStart;
    [ObservableProperty] private string _startupError = "";

    private bool _startupInitializing;
    private bool? _diagnosticsAllOk;
    private int _diagnosticsFailedCount;

    public bool HasStartupError => !string.IsNullOrEmpty(StartupError);

    public bool NotMuted => !Muted;

    public ObservableCollection<DiagnosticItem> Diagnostics { get; } = new();

    public SettingsViewModel(DaemonClient client, AudioService audio) : base(client)
    {
        _audio = audio;
        _languageIndex = (int)AppStrings.Current.Mode;
        _startupInitializing = true;
        try
        {
            CloseToTray = UiPreferences.LoadCloseToTray();
            AutoStart = AutostartService.IsEnabled();
        }
        finally
        {
            _startupInitializing = false;
        }
    }

    partial void OnLanguageIndexChanged(int value)
        => AppStrings.Current.SetMode((LanguageMode)value);

    partial void OnCloseToTrayChanged(bool value)
    {
        if (_startupInitializing) return;
        UiPreferences.SaveCloseToTray(value);
        StartupError = "";
    }

    partial void OnAutoStartChanged(bool value)
    {
        if (_startupInitializing) return;
        try
        {
            AutostartService.SetEnabled(value);
            StartupError = "";
        }
        catch (Exception ex)
        {
            StartupError = ex.Message;
            _startupInitializing = true;
            try { AutoStart = !value; }
            finally { _startupInitializing = false; }
        }
    }

    partial void OnStartupErrorChanged(string value) => OnPropertyChanged(nameof(HasStartupError));

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        UpdateDiagnosticsSummary();
    }

    public override void ApplySnapshot(Snapshot s)
    {
        if (!_loaded)
        {
            _loaded = true;
            VersionText = $"GPD Control Center {s.DaemonVersion}";
            DeviceText = $"{s.Device.Model} · {s.Device.Cpu} · {s.Device.Kernel}";
        }

        BrightnessAvailable = s.Brightness.Available;
        if (!s.Brightness.Available) return;

        // Do not fight the user while a change is being applied, and ignore a
        // snapshot that may have been produced before the latest write.
        if (_brightnessPending || Environment.TickCount64 < _brightnessGraceUntil) return;
        SetBrightnessFromSnapshot(s.Brightness.Percent);
    }

    public override async Task ActivateAsync()
    {
        await RefreshAudioAsync();
        _audioTimer ??= CreateAudioTimer();
        if (!_audioTimer.IsEnabled) _audioTimer.Start();
    }

    public override Task DeactivateAsync()
    {
        _audioTimer?.Stop();
        return Task.CompletedTask;
    }

    partial void OnMutedChanged(bool value) => OnPropertyChanged(nameof(NotMuted));

    partial void OnBrightnessPercentChanged(int value)
    {
        if (_brightnessInitializing || !BrightnessAvailable) return;
        _brightnessPending = true;
        _brightnessCts?.Cancel();
        var cts = new CancellationTokenSource();
        _brightnessCts = cts;
        _ = ApplyBrightnessDebouncedAsync(value, cts);
    }

    partial void OnVolumePercentChanged(double value)
    {
        if (_volumeInitializing || !AudioAvailable) return;
        _volumePending = true;
        _volumeCts?.Cancel();
        var cts = new CancellationTokenSource();
        _volumeCts = cts;
        _ = ApplyVolumeDebouncedAsync(value, cts);
    }

    private void SetBrightnessFromSnapshot(int percent)
    {
        _brightnessInitializing = true;
        try
        {
            BrightnessPercent = Math.Clamp(percent, 0, 100);
        }
        finally
        {
            _brightnessInitializing = false;
        }
    }

    private async Task ApplyBrightnessDebouncedAsync(int percent, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(DebounceMs, cts.Token);
            var state = await Client.SetBrightnessAsync(percent, cts.Token);
            if (state is null) return;
            BrightnessAvailable = state.Available;
            if (!string.IsNullOrWhiteSpace(state.LastError))
                DiagnosticsSummary = state.LastError;
            _brightnessGraceUntil = Environment.TickCount64 + FeedbackGraceMs;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            DiagnosticsSummary = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_brightnessCts, cts))
            {
                _brightnessPending = false;
                _brightnessCts = null;
            }
            cts.Dispose();
        }
    }

    private DispatcherTimer CreateAudioTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (_volumePending || _audioPollBusy) return;
            if (Environment.TickCount64 < _volumeGraceUntil) return;
            _ = PollAudioAsync();
        };
        return timer;
    }

    private async Task PollAudioAsync()
    {
        if (_audioPollBusy) return;
        _audioPollBusy = true;
        try
        {
            await RefreshAudioCoreAsync();
        }
        catch (Exception ex)
        {
            AudioError = ex.Message;
        }
        finally
        {
            _audioPollBusy = false;
        }
    }

    private async Task RefreshAudioCoreAsync()
    {
        var state = await _audio.GetAsync();
        AudioAvailable = state.Available;
        AudioError = state.Error ?? "";
        if (!state.Available) return;

        _volumeInitializing = true;
        try
        {
            VolumePercent = Math.Round(state.Volume * 100);
        }
        finally
        {
            _volumeInitializing = false;
        }
        Muted = state.Muted;
    }

    private async Task ApplyVolumeDebouncedAsync(double percent, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(DebounceMs, cts.Token);
            var error = await _audio.SetVolumeAsync(percent / 100.0);
            AudioError = error ?? "";
            _volumeGraceUntil = Environment.TickCount64 + FeedbackGraceMs;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AudioError = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_volumeCts, cts))
            {
                _volumePending = false;
                _volumeCts = null;
            }
            cts.Dispose();
        }
    }

    [RelayCommand]
    private async Task RefreshAudioAsync()
    {
        try
        {
            await RefreshAudioCoreAsync();
        }
        catch (Exception ex)
        {
            AudioError = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ToggleMuteAsync()
    {
        _volumePending = true;
        try
        {
            var error = await _audio.ToggleMuteAsync();
            AudioError = error ?? "";
            await RefreshAudioCoreAsync();
            _volumeGraceUntil = Environment.TickCount64 + FeedbackGraceMs;
        }
        catch (Exception ex)
        {
            AudioError = ex.Message;
        }
        finally
        {
            _volumePending = false;
        }
    }

    private void UpdateDiagnosticsSummary()
    {
        DiagnosticsSummary = _diagnosticsAllOk switch
        {
            null => Strings.DiagnosticsNotRun,
            true => Strings.DiagnosticsAllOk,
            false => Strings.DiagnosticsFailed(_diagnosticsFailedCount),
        };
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
                _diagnosticsAllOk = report.AllOk;
                _diagnosticsFailedCount = report.Items.Count(x => !x.Ok);
                UpdateDiagnosticsSummary();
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
