using CommunityToolkit.Mvvm.ComponentModel;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public partial class DashboardViewModel : PageViewModel
{
    public override string Title => "概览";
    public override string Subtitle => "CPU / GPU / 风扇 / 电池";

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

    public DashboardViewModel(DaemonClient client) : base(client) { }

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
        Controller = s.Controller.State switch
        {
            "running" => "运行中",
            "waiting" => "等待手柄",
            "disabled" => "已禁用",
            "error" => "错误",
            _ => s.Controller.State
        };
        FanState = s.Fan.Mode switch
        {
            FanMode.Auto => "自动",
            FanMode.Manual => "手动曲线",
            FanMode.Full => "全速",
            _ => s.Fan.Status
        };
        DeviceInfo = $"{s.Device.Model} · BIOS {s.Device.Bios} · {s.Device.Kernel}";
    }

    private static string Fmt(double? value, string format, string unit)
        => value is null ? "--" : value.Value.ToString(format) + unit;
}
