using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public sealed record MouseModeOption(MouseMode Value, string Label);
public sealed record TriggerOption(TriggerMode Value, string Label);
public sealed record L4R4Option(L4R4Mode Value, string Label);
public sealed record VibrationOption(VibrationMode Value, string Label);
public sealed record RgbOption(RgbMode Value, string Label);

public partial class WinControlsViewModel : PageViewModel
{
    public override string Title => "WinControls";
    public override string Subtitle => "GPD 硬件：背键、鼠标模式、震动、RGB";

    private bool _loaded;

    [ObservableProperty] private MouseModeOption? _selectedMouseMode;
    [ObservableProperty] private TriggerOption? _selectedTrigger;
    [ObservableProperty] private L4R4Option? _selectedL4R4;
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

    public IReadOnlyList<L4R4Option> L4R4Modes { get; } = new[]
    {
        new L4R4Option(L4R4Mode.Hhd, "HHD（F20/F21）"),
        new L4R4Option(L4R4Mode.Default, "默认（Pause/PrintScreen）"),
        new L4R4Option(L4R4Mode.Unchanged, "不修改"),
    };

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

    public WinControlsViewModel(DaemonClient client) : base(client)
    {
        SelectedMouseMode = MouseModes[0];
        SelectedTrigger = Triggers[0];
        SelectedL4R4 = L4R4Modes[0];
        SelectedVibration = Vibrations[1];
        SelectedRgbMode = RgbModes[0];
    }

    public override void ApplySnapshot(Snapshot s)
    {
        if (!_loaded)
        {
            var c = s.Config.WinControls;
            SelectedMouseMode = MouseModes.FirstOrDefault(x => x.Value == c.MouseMode) ?? MouseModes[0];
            SelectedTrigger = Triggers.FirstOrDefault(x => x.Value == c.Triggers) ?? Triggers[0];
            SelectedL4R4 = L4R4Modes.FirstOrDefault(x => x.Value == c.L4R4) ?? L4R4Modes[0];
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
                L4R4 = SelectedL4R4?.Value ?? L4R4Mode.Hhd,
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
