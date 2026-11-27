using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public sealed record ControllerModeOption(ControllerMode Value, string Label);
public sealed record TouchpadOption(TouchpadMode Value, string Label);
public sealed record PaddleOption(PaddleMode Value, string Label);
public sealed record GyroAxisOption(int Value, string Label);

public partial class ControllerViewModel : PageViewModel
{
    public override string Title => "控制器";
    public override string Subtitle => "PS4（蓝牙/体感）/ Xbox 360 / Switch Pro（蓝牙/体感）";

    private bool _loaded;

    [ObservableProperty] private ControllerModeOption? _selectedMode;
    [ObservableProperty] private bool _gyroEnabled = true;
    [ObservableProperty] private int _imuHz = 400;
    [ObservableProperty] private GyroAxisOption? _gyroXSource;
    [ObservableProperty] private GyroAxisOption? _gyroYSource;
    [ObservableProperty] private GyroAxisOption? _gyroZSource;
    [ObservableProperty] private bool _gyroXInvert;
    [ObservableProperty] private bool _gyroYInvert;
    [ObservableProperty] private bool _gyroZInvert;
    [ObservableProperty] private TouchpadOption? _selectedTouchpad;
    [ObservableProperty] private PaddleOption? _selectedPaddles;
    [ObservableProperty] private bool _nintendoAb;
    [ObservableProperty] private int _stickDeadzone = 4;

    [ObservableProperty] private string _stateText = "等待连接";
    [ObservableProperty] private string _emulatedName = "--";
    [ObservableProperty] private string _imuText = "--";
    [ObservableProperty] private string _touchpadText = "--";
    [ObservableProperty] private string _backButtonsText = "--";
    [ObservableProperty] private string _lastError = "";
    [ObservableProperty] private Quaternion _orientation = Quaternion.Identity;
    [ObservableProperty] private bool _gyroLive;
    [ObservableProperty] private bool _isPlayStation = true;
    [ObservableProperty] private string _gyroAngles = "体感未启动";
    [ObservableProperty] private string _gyroRates = "";

    public bool SupportsGyro => SelectedMode?.Value is ControllerMode.Ps4 or ControllerMode.SwitchPro;
    public bool ShowGyroControls => SupportsGyro && GyroEnabled;
    public bool ShowTouchpadControls => IsPlayStation;
    public bool IsLoaded => _loaded;

    public string GyroMapSummary
    {
        get
        {
            static string Axis(GyroAxisOption? option, bool invert)
                => (invert ? "-" : "") + (option?.Label ?? "?");
            return $"当前映射：X←{Axis(GyroXSource, GyroXInvert)}  Y←{Axis(GyroYSource, GyroYInvert)}  Z←{Axis(GyroZSource, GyroZInvert)}";
        }
    }

    public IReadOnlyList<ControllerModeOption> Modes { get; } = new[]
    {
        new ControllerModeOption(ControllerMode.Ps4, "PS4（蓝牙/体感）"),
        new ControllerModeOption(ControllerMode.Xbox, "Xbox 360（无体感）"),
        new ControllerModeOption(ControllerMode.SwitchPro, "Switch Pro（蓝牙/体感）"),
        new ControllerModeOption(ControllerMode.Disabled, "禁用"),
    };

    public IReadOnlyList<TouchpadOption> Touchpads { get; } = new[]
    {
        new TouchpadOption(TouchpadMode.Desktop, "桌面直通（推荐）"),
        new TouchpadOption(TouchpadMode.DualSense, "模拟 PS4 触摸板"),
        new TouchpadOption(TouchpadMode.Disabled, "禁用"),
    };

    public IReadOnlyList<PaddleOption> PaddleModes { get; } = new[]
    {
        new PaddleOption(PaddleMode.SteamInput, "Steam Input 背键"),
        new PaddleOption(PaddleMode.Keyboard, "键盘按键"),
        new PaddleOption(PaddleMode.Disabled, "禁用"),
    };

    public IReadOnlyList<int> ImuRates { get; } = new[] { 100, 200, 400, 800 };
    public IReadOnlyList<GyroAxisOption> GyroAxes { get; } = new[]
    {
        new GyroAxisOption(0, "X"),
        new GyroAxisOption(1, "Y"),
        new GyroAxisOption(2, "Z"),
    };

    partial void OnSelectedModeChanged(ControllerModeOption? value)
    {
        IsPlayStation = value?.Value == ControllerMode.Ps4;
        OnPropertyChanged(nameof(SupportsGyro));
        OnPropertyChanged(nameof(ShowGyroControls));
        OnPropertyChanged(nameof(ShowTouchpadControls));
    }

    partial void OnGyroEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowGyroControls));
    }

    partial void OnGyroXSourceChanged(GyroAxisOption? value) => OnPropertyChanged(nameof(GyroMapSummary));
    partial void OnGyroYSourceChanged(GyroAxisOption? value) => OnPropertyChanged(nameof(GyroMapSummary));
    partial void OnGyroZSourceChanged(GyroAxisOption? value) => OnPropertyChanged(nameof(GyroMapSummary));
    partial void OnGyroXInvertChanged(bool value) => OnPropertyChanged(nameof(GyroMapSummary));
    partial void OnGyroYInvertChanged(bool value) => OnPropertyChanged(nameof(GyroMapSummary));
    partial void OnGyroZInvertChanged(bool value) => OnPropertyChanged(nameof(GyroMapSummary));

    public ControllerViewModel(DaemonClient client) : base(client)
    {
        SelectedMode = Modes[0];
        SelectedTouchpad = Touchpads[0];
        SelectedPaddles = PaddleModes[0];
        GyroXSource = GyroAxes[0];
        GyroYSource = GyroAxes[1];
        GyroZSource = GyroAxes[2];
        Client.GyroReceived += OnGyro;
    }

    private void OnGyro(GyroPreview g)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Orientation = new Quaternion((float)g.X, (float)g.Y, (float)g.Z, (float)g.W);
            GyroLive = true;
            GyroAngles = $"Roll {g.RollDeg:0.0}°   Pitch {g.PitchDeg:0.0}°   Yaw {g.YawDeg:0.0}°";
            GyroRates = $"Gyro {g.GyroX:0.0} / {g.GyroY:0.0} / {g.GyroZ:0.0} °/s";
        });
    }

    public override async Task ActivateAsync()
    {
        try { await Client.SubscribeGyroAsync(true); } catch { }
    }

    public override async Task DeactivateAsync()
    {
        try { await Client.SubscribeGyroAsync(false); } catch { }
    }

    public override void ApplySnapshot(Snapshot s)
    {
        if (!_loaded)
        {
            var c = s.Config.Controller;
            SelectedMode = Modes.FirstOrDefault(x => x.Value == c.Mode) ?? Modes[0];
            GyroEnabled = c.GyroEnabled;
            ImuHz = c.ImuHz;
            SelectedTouchpad = Touchpads.FirstOrDefault(x => x.Value == c.Touchpad) ?? Touchpads[0];
            SelectedPaddles = PaddleModes.FirstOrDefault(x => x.Value == c.Paddles) ?? PaddleModes[0];
            NintendoAb = c.NintendoAb;
            StickDeadzone = c.StickDeadzonePercent;
            var axes = c.GyroAxes ?? new GyroAxisMapping();
            GyroXSource = GyroAxes.FirstOrDefault(x => x.Value == axes.XSource) ?? GyroAxes[0];
            GyroYSource = GyroAxes.FirstOrDefault(x => x.Value == axes.YSource) ?? GyroAxes[1];
            GyroZSource = GyroAxes.FirstOrDefault(x => x.Value == axes.ZSource) ?? GyroAxes[2];
            GyroXInvert = axes.XInvert;
            GyroYInvert = axes.YInvert;
            GyroZInvert = axes.ZInvert;
            _loaded = true;
            OnPropertyChanged(nameof(IsLoaded));
        }

        StateText = s.Controller.State switch
        {
            "running" => "运行中",
            "waiting" => "等待物理手柄（请切到 Gamepad 模式）",
            "disabled" => "已禁用",
            "error" => $"错误：{s.Controller.LastError}",
            _ => s.Controller.State
        };
        EmulatedName = s.Controller.EmulatedName ?? "--";
        ImuText = s.Controller.ImuPresent ? $"可用 · {s.Controller.ReportHz} Hz" : "不可用";
        if (!s.Controller.ImuPresent || s.Controller.State != "running")
        {
            GyroLive = false;
            GyroAngles = "体感未启动";
        }
        TouchpadText = s.Controller.TouchpadPresent ? "已检测到" : "未检测到 / 未启用";
        BackButtonsText = s.Controller.BackButtonsPresent ? "已检测到" : "未检测到";
        LastError = s.Controller.LastError ?? "";
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        try
        {
            var cfg = new ControllerConfig
            {
                Mode = SelectedMode?.Value ?? ControllerMode.Ps4,
                GyroEnabled = GyroEnabled,
                ImuHz = ImuHz,
                Touchpad = SelectedTouchpad?.Value ?? TouchpadMode.Desktop,
                Paddles = SelectedPaddles?.Value ?? PaddleMode.SteamInput,
                NintendoAb = NintendoAb,
                StickDeadzonePercent = StickDeadzone,
                GyroAxes = new GyroAxisMapping
                {
                    XSource = GyroXSource?.Value ?? 0,
                    YSource = GyroYSource?.Value ?? 1,
                    ZSource = GyroZSource?.Value ?? 2,
                    XInvert = GyroXInvert,
                    YInvert = GyroYInvert,
                    ZInvert = GyroZInvert
                }
            };
            var state = await Client.SetControllerAsync(cfg);
            if (state is not null) StateText = state.State;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    [RelayCommand]
    private void ResetGyroAxes()
    {
        GyroXSource = GyroAxes[0];
        GyroYSource = GyroAxes[1];
        GyroZSource = GyroAxes[2];
        GyroXInvert = false;
        GyroYInvert = true;
        GyroZInvert = false;
    }

    [RelayCommand]
    private async Task RestartAsync()
    {
        try
        {
            var state = await Client.RestartControllerAsync();
            if (state is not null) StateText = state.State;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }
}
