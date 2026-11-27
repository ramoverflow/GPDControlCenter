using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public sealed record TdpModeOption(TdpMode Value, string Label);
public sealed record FanModeOption(FanMode Value, string Label);
public sealed record FanSensorOption(FanSensor Value, string Label);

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
    public override string Title => "TDP 与风扇";
    public override string Subtitle => "功耗、温度目标与风扇曲线";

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

    [ObservableProperty] private string _tdpStatus = "等待连接";
    [ObservableProperty] private string _fanStatus = "等待连接";
    [ObservableProperty] private string _fanRpm = "--";
    [ObservableProperty] private string _edgeTemp = "--";
    [ObservableProperty] private string _tctlTemp = "--";
    [ObservableProperty] private string _fanPwm = "--";
    [ObservableProperty] private string _lastError = "";

    public ObservableCollection<FanPointVm> FanPoints { get; } = new();
    public IReadOnlyList<TdpModeOption> TdpModes { get; } = new[]
    {
        new TdpModeOption(TdpMode.Quiet, "静音"),
        new TdpModeOption(TdpMode.Balanced, "均衡"),
        new TdpModeOption(TdpMode.Performance, "性能"),
        new TdpModeOption(TdpMode.Custom, "自定义"),
    };
    public IReadOnlyList<FanModeOption> FanModes { get; } = new[]
    {
        new FanModeOption(FanMode.Auto, "自动（固件）"),
        new FanModeOption(FanMode.Manual, "手动曲线"),
        new FanModeOption(FanMode.Full, "全速"),
    };
    public IReadOnlyList<FanSensorOption> FanSensors { get; } = new[]
    {
        new FanSensorOption(FanSensor.Edge, "Edge（GPU 边缘）"),
        new FanSensorOption(FanSensor.Tctl, "Tctl（CPU 结温）"),
    };

    public TdpViewModel(DaemonClient client) : base(client)
    {
        SelectedTdpMode = TdpModes[1];
        SelectedFanMode = FanModes[0];
        SelectedFanSensor = FanSensors[0];
    }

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

    public override void ApplySnapshot(Snapshot s)
    {
        if (!_loaded)
        {
            LoadFromConfig(s.Config);
            _loaded = true;
        }
        TdpStatus = s.Tdp.Status switch
        {
            "applied" => $"已应用 {s.Tdp.AppliedWatts} W{(s.Tdp.Boost ? " · Boost" : "")}",
            "unavailable" => "不可用：acpi_call 未加载",
            "error" => $"错误：{s.Tdp.LastError}",
            _ => s.Tdp.Status
        };
        FanStatus = s.Fan.Status switch
        {
            "auto" => "固件自动控制",
            "manual" => "手动曲线运行中",
            "unavailable" => "不可用：未找到 gpdfan",
            "error" => $"错误：{s.Fan.LastError}",
            _ => s.Fan.Status
        };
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
                TdpStatus = state.Status == "applied" ? $"已应用 {cfg.TdpWatts} W" : state.LastError ?? state.Status;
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
            if (state is not null) FanStatus = state.Status;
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
