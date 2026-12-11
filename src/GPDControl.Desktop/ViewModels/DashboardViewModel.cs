using CommunityToolkit.Mvvm.ComponentModel;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public partial class DashboardViewModel : PageViewModel
{
    public override string Title => Strings.DashboardTitle;
    public override string Subtitle => Strings.DashboardSubtitle;

    [ObservableProperty] private string _cpuTemp = "--";
    [ObservableProperty] private string _gpuTemp = "--";
    [ObservableProperty] private string _cpuUsage = "--";
    [ObservableProperty] private string _gpuUsage = "--";
    [ObservableProperty] private string _cpuFreq = "--";
    [ObservableProperty] private string _gpuFreq = "--";
    [ObservableProperty] private string _cpuPower = "--";
    [ObservableProperty] private string _gpuPower = "--";
    [ObservableProperty] private string _fanRpm = "--";
    [ObservableProperty] private string _fanPwm = "--";
    [ObservableProperty] private string _battery = "--";
    [ObservableProperty] private string _batteryPower = "--";
    [ObservableProperty] private string _memory = "--";
    [ObservableProperty] private string _vram = "--";
    [ObservableProperty] private string _tdp = "--";
    [ObservableProperty] private string _controller = "--";
    [ObservableProperty] private string _fanState = "--";
    [ObservableProperty] private bool _acOnline;
    [ObservableProperty] private string _deviceInfo = "";

    private string? _controllerState;
    private FanMode? _fanMode;
    private string? _fanStatus;

    public DashboardViewModel(DaemonClient client) : base(client) { }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        Controller = _controllerState switch
        {
            "running" => Strings.ControllerRunning,
            "waiting" => Strings.ControllerWaiting,
            "disabled" => Strings.ControllerDisabled,
            "error" => Strings.ControllerErrorState,
            null => "--",
            _ => _controllerState
        };
        FanState = _fanMode switch
        {
            FanMode.Auto => Strings.FanAuto,
            FanMode.Manual => Strings.FanManual,
            FanMode.Full => Strings.FanFull,
            _ => _fanStatus ?? "--"
        };
    }

    public override void ApplySnapshot(Snapshot s)
    {
        var m = s.Metrics;
        CpuTemp = Fmt(m.CpuTempC, "0.0", "°C");
        GpuTemp = Fmt(m.GpuTempC, "0.0", "°C");
        CpuUsage = Fmt(m.CpuUsagePercent, "0", "%");
        GpuUsage = Fmt(m.GpuUsagePercent, "0", "%");
        CpuFreq = Fmt(m.CpuFreqMhz, "0", " MHz");
        GpuFreq = Fmt(m.GpuFreqMhz, "0", " MHz");
        CpuPower = Fmt(m.CpuPowerW, "0.0", " W");
        GpuPower = Fmt(m.GpuPowerW, "0.0", " W");
        FanRpm = m.FanRpm is null ? "--" : $"{m.FanRpm} RPM";
        FanPwm = m.FanPwm is null ? "--" : $"{Math.Round(m.FanPwm.Value * 100.0 / 255)}%";
        Battery = m.BatteryPercent is null ? "--" : $"{m.BatteryPercent:0}%";
        BatteryPower = Fmt(m.BatteryPowerW, "0.0", " W");
        Memory = m.MemoryUsedGb is null || m.MemoryTotalGb is null ? "--" : $"{m.MemoryUsedGb:0.0} / {m.MemoryTotalGb:0.0} GB";
        Vram = m.VramUsedGb is null || m.VramTotalGb is null ? "--" : $"{m.VramUsedGb:0.0} / {m.VramTotalGb:0.0} GB";
        AcOnline = m.AcOnline == true;
        Tdp = s.Tdp.Status == "applied" ? $"{s.Tdp.AppliedWatts} W" : s.Tdp.LastError ?? "--";
        _controllerState = s.Controller.State;
        _fanMode = s.Fan.Mode;
        _fanStatus = s.Fan.Status;
        RefreshStatus();
        DeviceInfo = $"{s.Device.Model} · BIOS {s.Device.Bios} · {s.Device.Kernel}";
    }

    private static string Fmt(double? value, string format, string unit)
        => value is null ? "--" : value.Value.ToString(format) + unit;
}
