using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class DiagnosticsService
{
    private readonly StateHub _hub;
    private readonly IpcServer _ipc;

    public DiagnosticsService(StateHub hub, IpcServer ipc)
    {
        _hub = hub;
        _ipc = ipc;
    }

    public DiagnosticsReport Run()
    {
        var items = new List<DiagnosticItem>();
        var dev = _hub.Device;
        Add(items, "机型识别", dev.Supported, dev.Supported ? $"{dev.Model} ({dev.Dmi})" : $"不支持: {dev.Dmi}");

        Add(items, "uhid", File.Exists("/dev/uhid"), File.Exists("/dev/uhid") ? "/dev/uhid 存在" : "缺少 /dev/uhid，执行 modprobe uhid");
        Add(items, "acpi_call", CanOpenWrite("/proc/acpi/call"), CanOpenWrite("/proc/acpi/call") ? "/proc/acpi/call 可写" : "acpi_call 不可写，TDP 不可用");

        var fan = Sysfs.FindHwmon("gpdfan");
        Add(items, "gpdfan", fan is not null, fan ?? "未找到 gpdfan hwmon");

        var imu = Sysfs.FindIio("bmi260") ?? Sysfs.FindIio("BMI");
        Add(items, "IMU bmi260", imu is not null, imu ?? "未找到 IIO bmi260");

        var wc = _hub.WinControls;
        Add(items, "WinControls", wc.Available, wc.Available ? $"固件 {wc.Firmware}" : wc.LastError ?? "未找到");

        var gamepad = Sysfs.InputDevices().FirstOrDefault(d => d.Vendor == 0x045E && d.Product == 0x028E);
        Add(items, "物理手柄", gamepad.Event is not null, gamepad.Event ?? "未找到 Xbox 360 pad（可能处于鼠标模式）");

        Add(items, "守护进程 socket", _ipc.IsListening || File.Exists(_ipc.SocketPath), _ipc.SocketPath);
        Add(items, "内核", true, $"{dev.Kernel} / {dev.Os}");

        return new DiagnosticsReport
        {
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Items = items
        };
    }

    private static void Add(List<DiagnosticItem> items, string name, bool ok, string detail)
        => items.Add(new DiagnosticItem { Name = name, Ok = ok, Detail = detail });

    private static bool CanOpenWrite(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            return f.CanWrite;
        }
        catch { return false; }
    }
}
