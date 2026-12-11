using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public sealed class TdpModeOption : LocalizedOption<TdpMode>
{
    public TdpModeOption(TdpMode value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public sealed class FanModeOption : LocalizedOption<FanMode>
{
    public FanModeOption(FanMode value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public sealed class FanSensorOption : LocalizedOption<FanSensor>
{
    public FanSensorOption(FanSensor value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public partial class FanPointVm : ObservableObject
{
    public int TempC { get; }
    [ObservableProperty] private int _percent;

    public FanPointVm(int tempC, int percent)
    {
        TempC = tempC;
        _percent = percent;
    }

    public string TempLabel => $"{TempC} °C";
}

public partial class TdpViewModel : PageViewModel
{
    public override string Title => Strings.TdpTitle;
    public override string Subtitle => Strings.TdpSubtitle;

    private bool _loaded;
    private bool _loading;

    [ObservableProperty] private TdpModeOption? _selectedTdpMode;
    [ObservableProperty] private int _tdpWatts = 15;
    [ObservableProperty] private bool _boost = true;
    [ObservableProperty] private int _tempTargetC = 90;
    [ObservableProperty] private bool _enforceLimits = true;
    [ObservableProperty] private bool _unlocked;

    [ObservableProperty] private FanModeOption? _selectedFanMode;
    [ObservableProperty] private FanSensorOption? _selectedFanSensor;

    [ObservableProperty] private string _tdpStatus = "";
    [ObservableProperty] private string _fanStatus = "";
    [ObservableProperty] private string _fanRpm = "--";
    [ObservableProperty] private string _edgeTemp = "--";
    [ObservableProperty] private string _tctlTemp = "--";
    [ObservableProperty] private string _fanPwm = "--";
    [ObservableProperty] private string _lastError = "";

    public string CurrentPwmText => Strings.CurrentPwmLabel(FanPwm);

    public ObservableCollection<FanPointVm> FanPoints { get; } = new();
    public IReadOnlyList<TdpModeOption> TdpModes { get; } = new[]
    {
        new TdpModeOption(TdpMode.Quiet, s => s.TdpQuiet),
        new TdpModeOption(TdpMode.Balanced, s => s.TdpBalanced),
        new TdpModeOption(TdpMode.Performance, s => s.TdpPerformance),
        new TdpModeOption(TdpMode.Custom, s => s.TdpCustom),
    };
    public IReadOnlyList<FanModeOption> FanModes { get; } = new[]
    {
        new FanModeOption(FanMode.Auto, s => s.FanAutoFirmware),
        new FanModeOption(FanMode.Manual, s => s.FanManualCurve),
        new FanModeOption(FanMode.Full, s => s.FanFullSpeed),
    };
    public IReadOnlyList<FanSensorOption> FanSensors { get; } = new[]
    {
        new FanSensorOption(FanSensor.Edge, s => s.FanSensorEdge),
        new FanSensorOption(FanSensor.Tctl, s => s.FanSensorTctl),
    };

    private string? _tdpState;
    private int _tdpAppliedWatts;
    private bool _tdpAppliedBoost;
    private string? _tdpLastError;
    private string? _fanState;
    private string? _fanLastError;

    public TdpViewModel(DaemonClient client) : base(client)
    {
        SelectedTdpMode = TdpModes[1];
        SelectedFanMode = FanModes[0];
        SelectedFanSensor = FanSensors[0];
        TdpStatus = Strings.WaitingConnection;
        FanStatus = Strings.WaitingConnection;
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        RefreshTdpStatus();
        RefreshFanStatus();
        OnPropertyChanged(nameof(CurrentPwmText));
    }

    partial void OnFanPwmChanged(string value) => OnPropertyChanged(nameof(CurrentPwmText));

    partial void OnSelectedTdpModeChanged(TdpModeOption? value)
    {
        if (value is null || _loading) return;
        if (value.Value != TdpMode.Custom)
        {
            TdpWatts = value.Value switch
            {
                TdpMode.Quiet => 8,
                TdpMode.Balanced => 15,
                TdpMode.Performance => 25,
                _ => TdpWatts
            };
        }
    }

    private void RefreshTdpStatus()
    {
        TdpStatus = _tdpState switch
        {
            null => Strings.WaitingConnection,
            "applied" => Strings.TdpApplied(_tdpAppliedWatts, _tdpAppliedBoost),
            "unavailable" => Strings.TdpUnavailable,
            "error" => Strings.ErrorPrefix + _tdpLastError,
            _ => _tdpState
        };
    }

    private void RefreshFanStatus()
    {
        FanStatus = _fanState switch
        {
            null => Strings.WaitingConnection,
            "auto" => Strings.FanFirmwareAuto,
            "manual" => Strings.FanManualRunning,
            "unavailable" => Strings.FanUnavailable,
            "error" => Strings.ErrorPrefix + _fanLastError,
            _ => _fanState
        };
    }

    public override void ApplySnapshot(Snapshot s)
    {
        if (!_loaded)
        {
            LoadFromConfig(s.Config);
            _loaded = true;
        }
        _tdpState = s.Tdp.Status;
        _tdpAppliedWatts = s.Tdp.AppliedWatts;
        _tdpAppliedBoost = s.Tdp.Boost;
        _tdpLastError = s.Tdp.LastError;
        RefreshTdpStatus();
        _fanState = s.Fan.Status;
        _fanLastError = s.Fan.LastError;
        RefreshFanStatus();
        FanRpm = s.Fan.Rpm is null ? "--" : $"{s.Fan.Rpm} RPM";
        FanPwm = s.Fan.Pwm is null ? "--" : $"{Math.Round(s.Fan.Pwm.Value * 100.0 / 255)}%";
        EdgeTemp = s.Fan.EdgeTempC is null ? "--" : $"{s.Fan.EdgeTempC:0.0} °C";
        TctlTemp = s.Fan.TctlTempC is null ? "--" : $"{s.Fan.TctlTempC:0.0} °C";
        LastError = s.Tdp.LastError ?? s.Fan.LastError ?? "";
    }

    private void LoadFromConfig(AppConfig c)
    {
        _loading = true;
        SelectedTdpMode = TdpModes.FirstOrDefault(x => x.Value == c.Tdp.Mode) ?? TdpModes[1];
        TdpWatts = c.Tdp.TdpWatts;
        Boost = c.Tdp.Boost;
        TempTargetC = c.Tdp.TempTargetC;
        EnforceLimits = c.Tdp.EnforceLimits;
        Unlocked = c.Tdp.Unlocked;
        SelectedFanMode = FanModes.FirstOrDefault(x => x.Value == c.Fan.Mode) ?? FanModes[0];
        SelectedFanSensor = FanSensors.FirstOrDefault(x => x.Value == c.Fan.Sensor) ?? FanSensors[0];
        FanPoints.Clear();
        foreach (var p in c.Fan.Curve) FanPoints.Add(new FanPointVm(p.TempC, p.Percent));
        _loading = false;
    }

    [RelayCommand]
    private async Task ApplyTdpAsync()
    {
        try
        {
            var cfg = new TdpConfig
            {
                Mode = SelectedTdpMode?.Value ?? TdpMode.Balanced,
                TdpWatts = TdpWatts,
                Boost = Boost,
                TempTargetC = TempTargetC,
                EnforceLimits = EnforceLimits,
                Unlocked = Unlocked
            };
            var state = await Client.SetTdpAsync(cfg);
            if (state is not null)
            {
                _tdpState = state.Status;
                _tdpAppliedWatts = cfg.TdpWatts;
                _tdpAppliedBoost = state.Boost;
                _tdpLastError = state.LastError;
                TdpStatus = state.Status == "applied"
                    ? Strings.TdpApplied(cfg.TdpWatts, state.Boost)
                    : state.LastError ?? state.Status;
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ApplyFanAsync()
    {
        try
        {
            var cfg = new FanConfig
            {
                Mode = SelectedFanMode?.Value ?? FanMode.Auto,
                Sensor = SelectedFanSensor?.Value ?? FanSensor.Edge,
                Curve = FanPoints.OrderBy(p => p.TempC).Select(p => new FanPoint(p.TempC, p.Percent)).ToList()
            };
            var state = await Client.SetFanAsync(cfg);
            if (state is not null)
            {
                _fanState = state.Status;
                _fanLastError = state.LastError;
                RefreshFanStatus();
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    [RelayCommand]
    private void ResetFanCurve()
    {
        var sensor = SelectedFanSensor?.Value ?? FanSensor.Edge;
        var curve = sensor == FanSensor.Tctl ? FanDefaults.DefaultTctlCurve() : FanDefaults.DefaultEdgeCurve();
        FanPoints.Clear();
        foreach (var p in curve) FanPoints.Add(new FanPointVm(p.TempC, p.Percent));
    }

    [RelayCommand]
    private async Task ApplyQuickPresetAsync(string preset)
    {
        var mode = preset switch
        {
            "quiet" => TdpMode.Quiet,
            "performance" => TdpMode.Performance,
            _ => TdpMode.Balanced
        };
        SelectedTdpMode = TdpModes.First(x => x.Value == mode);
        TdpWatts = mode switch { TdpMode.Quiet => 8, TdpMode.Performance => 25, _ => 15 };
        await ApplyTdpAsync();
    }
}
