using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public sealed record MouseModeOption(MouseMode Value, string Label);
public sealed record TriggerOption(TriggerMode Value, string Label);
public sealed record BackButtonTargetOption(BackButtonTarget Value, string Label);
public sealed record VibrationOption(VibrationMode Value, string Label);
public sealed record RgbOption(RgbMode Value, string Label);

public partial class WinControlsViewModel : PageViewModel
{
    public override string Title => "WinControls";
    public override string Subtitle => "GPD 硬件：背键映射、鼠标模式、震动、RGB";

    private bool _loaded;

    [ObservableProperty] private MouseModeOption? _selectedMouseMode;
    [ObservableProperty] private TriggerOption? _selectedTrigger;
    [ObservableProperty] private BackButtonTargetOption? _selectedL4Target;
    [ObservableProperty] private BackButtonTargetOption? _selectedR4Target;
    [ObservableProperty] private VibrationOption? _selectedVibration;
    [ObservableProperty] private bool _customDeadzones;
    [ObservableProperty] private int _leftCenter;
    [ObservableProperty] private int _leftBoundary;
    [ObservableProperty] private int _rightCenter;
    [ObservableProperty] private int _rightBoundary;

    [ObservableProperty] private bool _supportsRgb;
    public bool RgbUnsupported => !SupportsRgb;
    [ObservableProperty] private RgbOption? _selectedRgbMode;
    [ObservableProperty] private int _rgbHue = 30;
    [ObservableProperty] private int _rgbBrightness = 80;

    [ObservableProperty] private string _firmware = "--";
    [ObservableProperty] private string _statusText = "等待连接";
    [ObservableProperty] private bool _backupAvailable;
    [ObservableProperty] private string _lastError = "";

    [ObservableProperty] private PadButtons _pressedButtons;
    [ObservableProperty] private bool _l4Down;
    [ObservableProperty] private bool _r4Down;
    [ObservableProperty] private bool _padInputLive;
    public bool PadInputIdle => !PadInputLive;

    public IReadOnlyList<MouseModeOption> MouseModes { get; } = new[]
    {
        new MouseModeOption(MouseMode.Unchanged, "不修改"),
        new MouseModeOption(MouseMode.Mouse, "GPD 鼠标模式"),
        new MouseModeOption(MouseMode.Wasd, "游戏 WASD"),
    };

    public IReadOnlyList<TriggerOption> Triggers { get; } = new[]
    {
        new TriggerOption(TriggerMode.Unchanged, "不修改"),
        new TriggerOption(TriggerMode.Gpd, "GPD（RT 快速鼠标）"),
        new TriggerOption(TriggerMode.MouseClicks, "鼠标左右键"),
    };

    public IReadOnlyList<BackButtonTargetOption> L4Targets { get; }
    public IReadOnlyList<BackButtonTargetOption> R4Targets { get; }

    public IReadOnlyList<VibrationOption> Vibrations { get; } = new[]
    {
        new VibrationOption(VibrationMode.Off, "关闭"),
        new VibrationOption(VibrationMode.Medium, "中等"),
        new VibrationOption(VibrationMode.High, "强"),
    };

    public IReadOnlyList<RgbOption> RgbModes { get; } = new[]
    {
        new RgbOption(RgbMode.Off, "关闭"),
        new RgbOption(RgbMode.Solid, "常亮"),
        new RgbOption(RgbMode.Pulse, "呼吸"),
        new RgbOption(RgbMode.Rainbow, "彩虹"),
    };

    public BackButtonTarget L4Target => SelectedL4Target?.Value ?? BackButtonTarget.Independent;
    public BackButtonTarget R4Target => SelectedR4Target?.Value ?? BackButtonTarget.Independent;
    public string L4Summary => $"L4  →  {SelectedL4Target?.Label ?? "独立按键 F20"}";
    public string R4Summary => $"R4  →  {SelectedR4Target?.Label ?? "独立按键 F21"}";

    public WinControlsViewModel(DaemonClient client) : base(client)
    {
        L4Targets = BuildTargets(left: true);
        R4Targets = BuildTargets(left: false);
        SelectedMouseMode = MouseModes[0];
        SelectedTrigger = Triggers[0];
        SelectedL4Target = L4Targets.First(x => x.Value == BackButtonTarget.Independent);
        SelectedR4Target = R4Targets.First(x => x.Value == BackButtonTarget.Independent);
        SelectedVibration = Vibrations[1];
        SelectedRgbMode = RgbModes[0];
        Client.PadInputReceived += OnPadInput;
    }

    private static IReadOnlyList<BackButtonTargetOption> BuildTargets(bool left) => new[]
    {
        new BackButtonTargetOption(BackButtonTarget.Unchanged, "不修改"),
        new BackButtonTargetOption(BackButtonTarget.Independent, left ? "独立按键 F20" : "独立按键 F21"),
        new BackButtonTargetOption(BackButtonTarget.A, "A"),
        new BackButtonTargetOption(BackButtonTarget.B, "B"),
        new BackButtonTargetOption(BackButtonTarget.X, "X"),
        new BackButtonTargetOption(BackButtonTarget.Y, "Y"),
        new BackButtonTargetOption(BackButtonTarget.Lb, "LB（左肩键）"),
        new BackButtonTargetOption(BackButtonTarget.Rb, "RB（右肩键）"),
        new BackButtonTargetOption(BackButtonTarget.Lt, "LT（左扳机）"),
        new BackButtonTargetOption(BackButtonTarget.Rt, "RT（右扳机）"),
        new BackButtonTargetOption(BackButtonTarget.Ls, "L3（左摇杆按下）"),
        new BackButtonTargetOption(BackButtonTarget.Rs, "R3（右摇杆按下）"),
        new BackButtonTargetOption(BackButtonTarget.Select, "Back"),
        new BackButtonTargetOption(BackButtonTarget.Start, "Start"),
        new BackButtonTargetOption(BackButtonTarget.Guide, "Guide（Xbox 键）"),
        new BackButtonTargetOption(BackButtonTarget.DpadUp, "D-pad ↑"),
        new BackButtonTargetOption(BackButtonTarget.DpadDown, "D-pad ↓"),
        new BackButtonTargetOption(BackButtonTarget.DpadLeft, "D-pad ←"),
        new BackButtonTargetOption(BackButtonTarget.DpadRight, "D-pad →"),
        new BackButtonTargetOption(BackButtonTarget.SystemKeys, left ? "系统键 SysRq（兼容）" : "系统键 Pause（兼容）"),
    };

    partial void OnSelectedL4TargetChanged(BackButtonTargetOption? value)
    {
        OnPropertyChanged(nameof(L4Target));
        OnPropertyChanged(nameof(L4Summary));
    }

    partial void OnSelectedR4TargetChanged(BackButtonTargetOption? value)
    {
        OnPropertyChanged(nameof(R4Target));
        OnPropertyChanged(nameof(R4Summary));
    }

    partial void OnPadInputLiveChanged(bool value) => OnPropertyChanged(nameof(PadInputIdle));

    private void OnPadInput(PadInputState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            PressedButtons = state.Buttons;
            L4Down = state.L4Pressed;
            R4Down = state.R4Pressed;
        });
    }

    public override async Task ActivateAsync()
    {
        PressedButtons = PadButtons.None;
        L4Down = false;
        R4Down = false;
        try { await Client.SubscribePadInputAsync(true); } catch { }
    }

    public override async Task DeactivateAsync()
    {
        PressedButtons = PadButtons.None;
        L4Down = false;
        R4Down = false;
        try { await Client.SubscribePadInputAsync(false); } catch { }
    }

    public override void ApplySnapshot(Snapshot s)
    {
        if (!_loaded)
        {
            var c = s.Config.WinControls;
            SelectedMouseMode = MouseModes.FirstOrDefault(x => x.Value == c.MouseMode) ?? MouseModes[0];
            SelectedTrigger = Triggers.FirstOrDefault(x => x.Value == c.Triggers) ?? Triggers[0];
            SelectedL4Target = L4Targets.FirstOrDefault(x => x.Value == c.L4Target) ?? L4Targets[0];
            SelectedR4Target = R4Targets.FirstOrDefault(x => x.Value == c.R4Target) ?? R4Targets[0];
            SelectedVibration = Vibrations.FirstOrDefault(x => x.Value == c.Vibration) ?? Vibrations[1];
            CustomDeadzones = c.CustomDeadzones;
            LeftCenter = c.LeftCenter;
            LeftBoundary = c.LeftBoundary;
            RightCenter = c.RightCenter;
            RightBoundary = c.RightBoundary;
            SelectedRgbMode = RgbModes.FirstOrDefault(x => x.Value == c.RgbMode) ?? RgbModes[0];
            RgbHue = c.RgbHue;
            RgbBrightness = c.RgbBrightness;
            _loaded = true;
        }

        SupportsRgb = s.WinControls.SupportsRgb;
        OnPropertyChanged(nameof(RgbUnsupported));
        Firmware = s.WinControls.Firmware ?? "--";
        BackupAvailable = s.WinControls.BackupAvailable;
        PadInputLive = s.Controller.State == "running";
        if (!PadInputLive)
        {
            PressedButtons = PadButtons.None;
            L4Down = false;
            R4Down = false;
        }
        StatusText = s.WinControls.Status switch
        {
            "ready" => "就绪",
            "applied" => "已应用（控制器会短暂重连）",
            "restored" => "已恢复备份",
            "unavailable" => "不可用：未找到 WinControls",
            "error" => $"错误：{s.WinControls.LastError}",
            _ => s.WinControls.Status
        };
        LastError = s.WinControls.LastError ?? "";
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        try
        {
            var cfg = new WinControlsConfig
            {
                MouseMode = SelectedMouseMode?.Value ?? MouseMode.Unchanged,
                Triggers = SelectedTrigger?.Value ?? TriggerMode.Unchanged,
                L4Target = SelectedL4Target?.Value ?? BackButtonTarget.Independent,
                R4Target = SelectedR4Target?.Value ?? BackButtonTarget.Independent,
                L4R4 = L4R4Mode.Unchanged,
                Vibration = SelectedVibration?.Value ?? VibrationMode.Medium,
                CustomDeadzones = CustomDeadzones,
                LeftCenter = LeftCenter,
                LeftBoundary = LeftBoundary,
                RightCenter = RightCenter,
                RightBoundary = RightBoundary,
                RgbMode = SelectedRgbMode?.Value ?? RgbMode.Off,
                RgbHue = RgbHue,
                RgbBrightness = RgbBrightness
            };
            var state = await Client.SetWinControlsAsync(cfg);
            if (state is not null) StatusText = state.Status;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        try
        {
            var state = await Client.ResetWinControlsAsync();
            if (state is not null) StatusText = state.Status;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }
}
