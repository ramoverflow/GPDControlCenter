using System.Text.Json;
using System.Text.Json.Serialization;

namespace GPDControl.Protocol;

public static class ProtocolInfo
{
    public const int Version = 1;
    public const string AppVersion = "1.0.0";
    public const string SocketPath = "/run/gpd-control-center/daemon.sock";
    public const string DefaultConfigPath = "/etc/gpd-control-center/config.json";
    public const string StateDirectory = "/var/lib/gpd-control-center";
    public const string FooterCredit = "A Product Made By Deepseek+OpenCode";
}

public static class Methods
{
    public const string Hello = "hello";
    public const string GetSnapshot = "getSnapshot";
    public const string GetConfig = "getConfig";
    public const string SetTdp = "setTdp";
    public const string SetFan = "setFan";
    public const string SetController = "setController";
    public const string SetWinControls = "setWinControls";
    public const string PreviewVibration = "previewVibration";
    public const string SetBrightness = "setBrightness";
    public const string GetLogs = "getLogs";
    public const string RunDiagnostics = "runDiagnostics";
    public const string RestartController = "restartController";
    public const string ResetWinControls = "resetWinControls";
    public const string Subscribe = "subscribe";
    public const string SubscribeGyro = "subscribeGyro";
    public const string SubscribeInput = "subscribeInput";
    public const string Gyro = "gyro";
    public const string Metrics = "metrics";
    public const string State = "state";
    public const string Input = "input";
    public const string Toast = "toast";
}

public sealed class RpcRequest
{
    public string Jsonrpc { get; set; } = "2.0";
    public int? Id { get; set; }
    public string Method { get; set; } = "";
    public JsonElement? Params { get; set; }
}

public sealed class RpcResponse
{
    public string Jsonrpc { get; set; } = "2.0";
    public int? Id { get; set; }
    public JsonElement? Result { get; set; }
    public RpcError? Error { get; set; }
}

public sealed class RpcNotification
{
    public string Jsonrpc { get; set; } = "2.0";
    public string Method { get; set; } = "";
    public JsonElement? Params { get; set; }
}

public sealed class RpcError
{
    public int Code { get; set; }
    public string Message { get; set; } = "";
}

public sealed class HelloResult
{
    public int ProtocolVersion { get; set; } = ProtocolInfo.Version;
    public string DaemonVersion { get; set; } = ProtocolInfo.AppVersion;
    public string Product { get; set; } = "GPD Control Center";
    public string Device { get; set; } = "";
    public string Dmi { get; set; } = "";
    public string Kernel { get; set; } = "";
    public string Oss { get; set; } = "";
    public long UptimeSeconds { get; set; }
    public string Footer { get; set; } = ProtocolInfo.FooterCredit;
}

public sealed class DeviceInfo
{
    public string Dmi { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Model { get; set; } = "";
    public string Cpu { get; set; } = "";
    public string Gpu { get; set; } = "";
    public string Kernel { get; set; } = "";
    public string Os { get; set; } = "";
    public string Bios { get; set; } = "";
    public bool Supported { get; set; }
}

public sealed class Metrics
{
    public long TimestampMs { get; set; }
    public double? CpuTempC { get; set; }
    public double? CpuUsagePercent { get; set; }
    public double? CpuFreqMhz { get; set; }
    public double? CpuPowerW { get; set; }
    public double? GpuTempC { get; set; }
    public double? GpuUsagePercent { get; set; }
    public double? GpuFreqMhz { get; set; }
    public double? GpuPowerW { get; set; }
    public int? FanRpm { get; set; }
    public int? FanPwm { get; set; }
    public double? BatteryPercent { get; set; }
    public string? BatteryStatus { get; set; }
    public double? BatteryPowerW { get; set; }
    public bool? AcOnline { get; set; }
    public double? MemoryUsedGb { get; set; }
    public double? MemoryTotalGb { get; set; }
    public double? VramUsedGb { get; set; }
    public double? VramTotalGb { get; set; }
}

public enum TdpMode
{
    Quiet,
    Balanced,
    Performance,
    Custom
}

public sealed class TdpConfig
{
    public TdpMode Mode { get; set; } = TdpMode.Balanced;
    public int TdpWatts { get; set; } = 15;
    public bool Boost { get; set; } = true;
    public int TempTargetC { get; set; } = 90;
    public bool EnforceLimits { get; set; } = true;
    public bool Unlocked { get; set; }
}

public enum FanMode
{
    Auto,
    Manual,
    Full
}

public enum FanSensor
{
    Edge,
    Tctl
}

public sealed class FanPoint
{
    public int TempC { get; set; }
    public int Percent { get; set; }

    public FanPoint() { }
    public FanPoint(int tempC, int percent)
    {
        TempC = tempC;
        Percent = percent;
    }
}

public sealed class FanConfig
{
    public FanMode Mode { get; set; } = FanMode.Auto;
    public FanSensor Sensor { get; set; } = FanSensor.Edge;
    public List<FanPoint> Curve { get; set; } = FanDefaults.DefaultEdgeCurve();
}

public static class FanDefaults
{
    public static List<FanPoint> DefaultEdgeCurve() =>
    [
        new(40, 45), new(45, 45), new(50, 45), new(55, 45),
        new(60, 55), new(65, 60), new(70, 70), new(80, 85), new(90, 100)
    ];

    public static List<FanPoint> DefaultTctlCurve() =>
    [
        new(40, 40), new(50, 45), new(60, 50), new(70, 80),
        new(80, 90), new(90, 100), new(100, 100)
    ];
}

public enum ControllerMode
{
    // Legacy values kept for old config migration; not shown in the UI.
    DualSense,
    DualSenseCompat,
    Xbox,
    XboxElite,
    Ps4,
    SwitchPro,
    Disabled
}

public enum TouchpadMode
{
    Desktop,
    DualSense,
    Disabled
}

public enum PaddleMode
{
    SteamInput,
    Keyboard,
    Disabled
}

public enum VibrationMode
{
    Off,
    Medium,
    High
}

public sealed class GyroAxisMapping
{
    // 0 = X, 1 = Y, 2 = Z. Output axes are remapped from the device axes.
    public int XSource { get; set; } = 0;
    public int YSource { get; set; } = 1;
    public int ZSource { get; set; } = 2;
    public bool XInvert { get; set; }
    // This unit's intuitive yaw direction is inverted relative to the raw
    // GPD/Steam axis; keep Y inverted by default and expose it in the UI.
    public bool YInvert { get; set; } = true;
    public bool ZInvert { get; set; }
}

public sealed class ControllerConfig
{
    public ControllerMode Mode { get; set; } = ControllerMode.Ps4;
    public bool GyroEnabled { get; set; } = true;
    public int ImuHz { get; set; } = 400;
    public TouchpadMode Touchpad { get; set; } = TouchpadMode.Desktop;
    public PaddleMode Paddles { get; set; } = PaddleMode.SteamInput;
    public bool NintendoAb { get; set; }
    public VibrationMode Vibration { get; set; } = VibrationMode.Medium;
    public int StickDeadzonePercent { get; set; } = 4;
    public GyroAxisMapping GyroAxes { get; set; } = new();
}

public enum MouseMode
{
    Unchanged,
    Mouse,
    Wasd
}

public enum TriggerMode
{
    Unchanged,
    Gpd,
    MouseClicks
}

public enum L4R4Mode
{
    // Legacy preset, kept only so configs written before schema 2 can migrate.
    Unchanged,
    Hhd,
    Default
}

/// <summary>
/// What a rear L4/R4 button should emit. The EC only supplies a keyboard
/// trigger; ControllerPipeline synthesizes the selected gamepad button.
/// </summary>
public enum BackButtonTarget
{
    Unchanged = 0,
    Independent = 1,
    SystemKeys = 2,
    A = 3,
    B = 4,
    X = 5,
    Y = 6,
    Lb = 7,
    Rb = 8,
    Lt = 9,
    Rt = 10,
    Ls = 11,
    Rs = 12,
    Select = 13,
    Start = 14,
    Guide = 15,
    DpadUp = 16,
    DpadDown = 17,
    DpadLeft = 18,
    DpadRight = 19
}

[Flags]
public enum PadButtons
{
    None = 0,
    A = 1 << 0,
    B = 1 << 1,
    X = 1 << 2,
    Y = 1 << 3,
    Lb = 1 << 4,
    Rb = 1 << 5,
    Lt = 1 << 6,
    Rt = 1 << 7,
    Ls = 1 << 8,
    Rs = 1 << 9,
    Select = 1 << 10,
    Start = 1 << 11,
    Guide = 1 << 12,
    DpadUp = 1 << 13,
    DpadDown = 1 << 14,
    DpadLeft = 1 << 15,
    DpadRight = 1 << 16
}

public enum RgbMode
{
    Unsupported,
    Off,
    Solid,
    Pulse,
    Rainbow
}

public sealed class WinControlsConfig
{
    public MouseMode MouseMode { get; set; } = MouseMode.Unchanged;
    public TriggerMode Triggers { get; set; } = TriggerMode.Unchanged;
    // Legacy field; migration in ConfigStore maps it into L4Target/R4Target.
    public L4R4Mode L4R4 { get; set; } = L4R4Mode.Unchanged;
    public BackButtonTarget L4Target { get; set; } = BackButtonTarget.Independent;
    public BackButtonTarget R4Target { get; set; } = BackButtonTarget.Independent;
    // Legacy schema <= 2 preset; ConfigStore migrates it into VibrationStrength.
    public VibrationMode? Vibration { get; set; }
    public int VibrationStrength { get; set; } = 50;
    public bool CustomDeadzones { get; set; }
    public int LeftCenter { get; set; }
    public int LeftBoundary { get; set; }
    public int RightCenter { get; set; }
    public int RightBoundary { get; set; }
    public RgbMode RgbMode { get; set; } = RgbMode.Off;
    public int RgbHue { get; set; } = 30;
    public int RgbBrightness { get; set; } = 80;
}

public sealed class AppConfig
{
    public int Schema { get; set; } = 2;
    public TdpConfig Tdp { get; set; } = new();
    public FanConfig Fan { get; set; } = new();
    public ControllerConfig Controller { get; set; } = new();
    public WinControlsConfig WinControls { get; set; } = new();
    public int BrightnessPercent { get; set; } = -1;
}

public sealed class ControllerStatus
{
    public string State { get; set; } = "starting";
    public ControllerMode Mode { get; set; } = ControllerMode.Ps4;
    public bool Running { get; set; }
    public bool GamepadPresent { get; set; }
    public bool ImuPresent { get; set; }
    public bool TouchpadPresent { get; set; }
    public bool BackButtonsPresent { get; set; }
    public int ReportHz { get; set; }
    public string? LastError { get; set; }
    public string? EmulatedName { get; set; }
}

public sealed class TdpState
{
    public int AppliedWatts { get; set; }
    public bool Boost { get; set; }
    public int TempTargetC { get; set; }
    public string Status { get; set; } = "starting";
    public string? LastError { get; set; }
    public bool AcpiCallAvailable { get; set; }
    public long LastApplyMs { get; set; }
}

public sealed class FanState
{
    public FanMode Mode { get; set; } = FanMode.Auto;
    public FanSensor Sensor { get; set; } = FanSensor.Edge;
    public int? Pwm { get; set; }
    public int? Rpm { get; set; }
    public double? SensorTempC { get; set; }
    public double? EdgeTempC { get; set; }
    public double? TctlTempC { get; set; }
    public double? TargetPercent { get; set; }
    public double? CurrentPercent { get; set; }
    public string Status { get; set; } = "starting";
    public string? LastError { get; set; }
    public bool Available { get; set; }
}

public sealed class WinControlsState
{
    public bool Available { get; set; }
    public string? Firmware { get; set; }
    public bool ConfigLoaded { get; set; }
    public bool SupportsRgb { get; set; }
    public bool BackupAvailable { get; set; }
    public string Status { get; set; } = "starting";
    public string? LastError { get; set; }
}

public sealed class BrightnessState
{
    public bool Available { get; set; }
    public int Percent { get; set; }
    public int Raw { get; set; }
    public int Max { get; set; }
    public string? LastError { get; set; }
}

public sealed class Snapshot
{
    public long TimestampMs { get; set; }
    public long UptimeSeconds { get; set; }
    public string DaemonVersion { get; set; } = ProtocolInfo.AppVersion;
    public DeviceInfo Device { get; set; } = new();
    public ControllerStatus Controller { get; set; } = new();
    public TdpState Tdp { get; set; } = new();
    public FanState Fan { get; set; } = new();
    public WinControlsState WinControls { get; set; } = new();
    public BrightnessState Brightness { get; set; } = new();
    public Metrics Metrics { get; set; } = new();
    public AppConfig Config { get; set; } = new();
    public string Footer { get; set; } = ProtocolInfo.FooterCredit;
}

public sealed class LogEntry
{
    public long TimestampMs { get; set; }
    public string Level { get; set; } = "info";
    public string Message { get; set; } = "";
}

public sealed class LogsResult
{
    public List<LogEntry> Entries { get; set; } = [];
}

public sealed class LogsRequest
{
    public int Limit { get; set; } = 200;
}

public sealed class DiagnosticItem
{
    public string Name { get; set; } = "";
    public bool Ok { get; set; }
    public string Detail { get; set; } = "";

    [JsonIgnore]
    public string Status => Ok ? "OK" : "FAIL";
}

public sealed class DiagnosticsReport
{
    public long TimestampMs { get; set; }
    public List<DiagnosticItem> Items { get; set; } = [];
    public bool AllOk => Items.TrueForAll(x => x.Ok);
}

public sealed class BrightnessRequest
{
    public int Percent { get; set; }
}

public sealed class VibrationPreviewRequest
{
    public int Strength { get; set; } = 50;
    public int DurationMs { get; set; } = 350;
}

public sealed class SubscribeRequest
{
    public bool Metrics { get; set; } = true;
    public bool State { get; set; } = true;
    public bool Input { get; set; }
}

public sealed class SubscribeGyroRequest
{
    public bool Enabled { get; set; } = true;
}

public sealed class SubscribeInputRequest
{
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Live output buttons of the emulated pad, used by the WinControls diagram.
/// </summary>
public sealed class PadInputState
{
    public long TimestampMs { get; set; }
    public PadButtons Buttons { get; set; }
    public bool L4Pressed { get; set; }
    public bool R4Pressed { get; set; }
    // Normalized -1..1 stick axes (X right, Y down).
    public double LeftStickX { get; set; }
    public double LeftStickY { get; set; }
    public double RightStickX { get; set; }
    public double RightStickY { get; set; }
}

public sealed class GyroPreview
{
    public long TimestampMs { get; set; }
    public double W { get; set; } = 1;
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public double RollDeg { get; set; }
    public double PitchDeg { get; set; }
    public double YawDeg { get; set; }
    public double GyroX { get; set; }
    public double GyroY { get; set; }
    public double GyroZ { get; set; }
    public double AccelX { get; set; }
    public double AccelY { get; set; }
    public double AccelZ { get; set; }
}

public sealed class InputEventDto
{
    public long TimestampMs { get; set; }
    public string Kind { get; set; } = "";
    public string Code { get; set; } = "";
    public double Value { get; set; }
    public bool Pressed { get; set; }
}

public sealed class ToastDto
{
    public string Level { get; set; } = "info";
    public string Message { get; set; } = "";
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    WriteIndented = false)]
[JsonSerializable(typeof(RpcRequest))]
[JsonSerializable(typeof(RpcResponse))]
[JsonSerializable(typeof(RpcNotification))]
[JsonSerializable(typeof(RpcError))]
[JsonSerializable(typeof(HelloResult))]
[JsonSerializable(typeof(DeviceInfo))]
[JsonSerializable(typeof(Metrics))]
[JsonSerializable(typeof(TdpConfig))]
[JsonSerializable(typeof(FanConfig))]
[JsonSerializable(typeof(ControllerConfig))]
[JsonSerializable(typeof(GyroAxisMapping))]
[JsonSerializable(typeof(WinControlsConfig))]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(ControllerStatus))]
[JsonSerializable(typeof(TdpState))]
[JsonSerializable(typeof(FanState))]
[JsonSerializable(typeof(WinControlsState))]
[JsonSerializable(typeof(BrightnessState))]
[JsonSerializable(typeof(Snapshot))]
[JsonSerializable(typeof(LogEntry))]
[JsonSerializable(typeof(LogsResult))]
[JsonSerializable(typeof(LogsRequest))]
[JsonSerializable(typeof(DiagnosticItem))]
[JsonSerializable(typeof(DiagnosticsReport))]
[JsonSerializable(typeof(BrightnessRequest))]
[JsonSerializable(typeof(VibrationPreviewRequest))]
[JsonSerializable(typeof(SubscribeRequest))]
[JsonSerializable(typeof(SubscribeGyroRequest))]
[JsonSerializable(typeof(SubscribeInputRequest))]
[JsonSerializable(typeof(PadInputState))]
[JsonSerializable(typeof(GyroPreview))]
[JsonSerializable(typeof(InputEventDto))]
[JsonSerializable(typeof(ToastDto))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(string))]
public partial class AppJsonContext : JsonSerializerContext;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(AppJsonContext.Default.Options)
    {
        TypeInfoResolver = AppJsonContext.Default
    };
}
