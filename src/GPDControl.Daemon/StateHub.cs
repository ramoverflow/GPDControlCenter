using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class StateHub
{
    private readonly object _gate = new();
    private readonly DateTimeOffset _start = DateTimeOffset.UtcNow;
    private readonly DeviceInfo _device;
    private readonly ConfigStore _config;

    private Metrics _metrics = new();
    private ControllerStatus _controller = new();
    private TdpState _tdp = new();
    private FanState _fan = new();
    private WinControlsState _winControls = new();
    private BrightnessState _brightness = new();
    private PadInputState _padInput = new();
    private int _monitoringSubscribers;
    private int _inputSubscribers;
    private int _gyroSubscribers;

    public StateHub(ConfigStore config)
    {
        _config = config;
        _device = DeviceInfoProvider.Detect();
    }

    public DeviceInfo Device => _device;
    public bool HasMonitoringSubscribers => Volatile.Read(ref _monitoringSubscribers) > 0;
    public bool HasInputSubscribers => Volatile.Read(ref _inputSubscribers) > 0;
    public bool HasGyroSubscribers => Volatile.Read(ref _gyroSubscribers) > 0;

    public void SetSubscriberCounts(int monitoring, int input, int gyro)
    {
        Volatile.Write(ref _monitoringSubscribers, monitoring);
        Volatile.Write(ref _inputSubscribers, input);
        Volatile.Write(ref _gyroSubscribers, gyro);
    }

    public void SetMetrics(Metrics m) { lock (_gate) _metrics = m; }
    public void SetController(ControllerStatus s) { lock (_gate) _controller = s; }
    public void SetTdp(TdpState s) { lock (_gate) _tdp = s; }
    public void SetFan(FanState s) { lock (_gate) _fan = s; }
    public void SetWinControls(WinControlsState s) { lock (_gate) _winControls = s; }
    public void SetBrightness(BrightnessState s) { lock (_gate) _brightness = s; }
    public void SetPadInput(PadInputState s) { lock (_gate) _padInput = s; }

    public Metrics Metrics { get { lock (_gate) return _metrics; } }
    public ControllerStatus Controller { get { lock (_gate) return _controller; } }
    public TdpState Tdp { get { lock (_gate) return _tdp; } }
    public FanState Fan { get { lock (_gate) return _fan; } }
    public WinControlsState WinControls { get { lock (_gate) return _winControls; } }
    public BrightnessState Brightness { get { lock (_gate) return _brightness; } }
    public PadInputState PadInput { get { lock (_gate) return _padInput; } }

    public Snapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new Snapshot
            {
                TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                UptimeSeconds = (long)(DateTimeOffset.UtcNow - _start).TotalSeconds,
                DaemonVersion = ProtocolInfo.AppVersion,
                Device = _device,
                Controller = _controller,
                Tdp = _tdp,
                Fan = _fan,
                WinControls = _winControls,
                Brightness = _brightness,
                Metrics = _metrics,
                Config = _config.Snapshot(),
                Footer = ProtocolInfo.FooterCredit
            };
        }
    }

    public HelloResult GetHello()
    {
        return new HelloResult
        {
            ProtocolVersion = ProtocolInfo.Version,
            DaemonVersion = ProtocolInfo.AppVersion,
            Device = _device.Model,
            Dmi = _device.Dmi,
            Kernel = _device.Kernel,
            Oss = _device.Os,
            UptimeSeconds = (long)(DateTimeOffset.UtcNow - _start).TotalSeconds,
            Footer = ProtocolInfo.FooterCredit
        };
    }
}

public static class DeviceInfoProvider
{
    public static DeviceInfo Detect()
    {
        string Read(string p) => Sysfs.Read(p) ?? "";
        var dmi = Read("/sys/devices/virtual/dmi/id/product_name");
        var vendor = Read("/sys/devices/virtual/dmi/id/sys_vendor");
        var bios = Read("/sys/devices/virtual/dmi/id/bios_version");
        var cpu = ReadCpuModel();
        var gpu = cpu.Contains("7840U", StringComparison.Ordinal) ? "AMD Radeon 780M" : "AMD Radeon";
        var model = dmi switch
        {
            "G1619-04" => "GPD Win Max 2 (2023)",
            "G1619-05" => "GPD Win Max 2 (2024/2025)",
            _ => dmi
        };
        return new DeviceInfo
        {
            Dmi = dmi,
            Vendor = vendor,
            Model = string.IsNullOrWhiteSpace(model) ? "Unknown GPD device" : model,
            Cpu = cpu,
            Gpu = gpu,
            Kernel = Sysfs.Kernel,
            Os = Sysfs.OsPretty,
            Bios = bios,
            Supported = dmi == "G1619-04"
        };
    }

    private static string ReadCpuModel()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/cpuinfo"))
            {
                if (line.StartsWith("model name", StringComparison.Ordinal))
                {
                    var i = line.IndexOf(':');
                    return i >= 0 ? line[(i + 1)..].Trim() : line;
                }
            }
        }
        catch { }
        return "Unknown CPU";
    }
}
