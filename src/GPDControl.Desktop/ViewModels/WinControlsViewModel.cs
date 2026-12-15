using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public sealed class MouseModeOption : LocalizedOption<MouseMode>
{
    public MouseModeOption(MouseMode value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public sealed class TriggerOption : LocalizedOption<TriggerMode>
{
    public TriggerOption(TriggerMode value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public sealed class BackButtonTargetOption : LocalizedOption<BackButtonTarget>
{
    public BackButtonTargetOption(BackButtonTarget value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public sealed class RgbOption : LocalizedOption<RgbMode>
{
    public RgbOption(RgbMode value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public partial class WinControlsViewModel : PageViewModel
{
    public override string Title => "WinControls";
    public override string Subtitle => Strings.WinControlsSubtitle;

    private bool _loaded;

    [ObservableProperty] private MouseModeOption? _selectedMouseMode;
    [ObservableProperty] private TriggerOption? _selectedTrigger;
    [ObservableProperty] private BackButtonTargetOption? _selectedL4Target;
    [ObservableProperty] private BackButtonTargetOption? _selectedR4Target;
    [ObservableProperty] private int _vibrationStrength = 50;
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
    public string FirmwareText => Strings.FirmwareLabel(Firmware);
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _backupAvailable;
    [ObservableProperty] private string _lastError = "";

    [ObservableProperty] private PadButtons _pressedButtons;
    [ObservableProperty] private bool _l4Down;
    [ObservableProperty] private bool _r4Down;
    [ObservableProperty] private bool _padInputLive;
    public bool PadInputIdle => !PadInputLive;
    [ObservableProperty] private Quaternion _orientation = Quaternion.Identity;
    [ObservableProperty] private double _leftStickX;
    [ObservableProperty] private double _leftStickY;
    [ObservableProperty] private double _rightStickX;
    [ObservableProperty] private double _rightStickY;

    public IReadOnlyList<MouseModeOption> MouseModes { get; } = new[]
    {
        new MouseModeOption(MouseMode.Unchanged, s => s.MouseUnchanged),
        new MouseModeOption(MouseMode.Mouse, s => s.MouseGpd),
        new MouseModeOption(MouseMode.Wasd, s => s.MouseWasd),
    };

    public IReadOnlyList<TriggerOption> Triggers { get; } = new[]
    {
        new TriggerOption(TriggerMode.Unchanged, s => s.TriggerUnchanged),
        new TriggerOption(TriggerMode.Gpd, s => s.TriggerGpd),
        new TriggerOption(TriggerMode.MouseClicks, s => s.TriggerMouseClicks),
    };

    public IReadOnlyList<BackButtonTargetOption> L4Targets { get; }
    public IReadOnlyList<BackButtonTargetOption> R4Targets { get; }

    public IReadOnlyList<RgbOption> RgbModes { get; } = new[]
    {
        new RgbOption(RgbMode.Off, s => s.RgbOff),
        new RgbOption(RgbMode.Solid, s => s.RgbSolid),
        new RgbOption(RgbMode.Pulse, s => s.RgbPulse),
        new RgbOption(RgbMode.Rainbow, s => s.RgbRainbow),
    };

    public BackButtonTarget L4Target => SelectedL4Target?.Value ?? BackButtonTarget.Independent;
    public BackButtonTarget R4Target => SelectedR4Target?.Value ?? BackButtonTarget.Independent;
    public string L4Summary => Strings.BackButtonSummary("L4", SelectedL4Target?.Label ?? Strings.IndependentF20);
    public string R4Summary => Strings.BackButtonSummary("R4", SelectedR4Target?.Label ?? Strings.IndependentF21);

    private string? _wcState;
    private string? _wcLastError;
    private CancellationTokenSource? _previewCts;

    public WinControlsViewModel(DaemonClient client) : base(client)
    {
        L4Targets = BuildTargets(left: true);
        R4Targets = BuildTargets(left: false);
        SelectedMouseMode = MouseModes[0];
        SelectedTrigger = Triggers[0];
        SelectedL4Target = L4Targets.First(x => x.Value == BackButtonTarget.Independent);
        SelectedR4Target = R4Targets.First(x => x.Value == BackButtonTarget.Independent);
        SelectedRgbMode = RgbModes[0];
        StatusText = Strings.WaitingConnection;
        Client.PadInputReceived += OnPadInput;
        Client.GyroReceived += OnGyro;
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        OnPropertyChanged(nameof(FirmwareText));
        OnPropertyChanged(nameof(L4Summary));
        OnPropertyChanged(nameof(R4Summary));
        RefreshStatus();
    }

    private static IReadOnlyList<BackButtonTargetOption> BuildTargets(bool left) => new[]
    {
        new BackButtonTargetOption(BackButtonTarget.Unchanged, s => s.MouseUnchanged),
        new BackButtonTargetOption(BackButtonTarget.Independent, s => left ? s.IndependentF20 : s.IndependentF21),
        new BackButtonTargetOption(BackButtonTarget.A, s => "A"),
        new BackButtonTargetOption(BackButtonTarget.B, s => "B"),
        new BackButtonTargetOption(BackButtonTarget.X, s => "X"),
        new BackButtonTargetOption(BackButtonTarget.Y, s => "Y"),
        new BackButtonTargetOption(BackButtonTarget.Lb, s => s.LbTarget),
        new BackButtonTargetOption(BackButtonTarget.Rb, s => s.RbTarget),
        new BackButtonTargetOption(BackButtonTarget.Lt, s => s.LtTarget),
        new BackButtonTargetOption(BackButtonTarget.Rt, s => s.RtTarget),
        new BackButtonTargetOption(BackButtonTarget.Ls, s => s.LsTarget),
        new BackButtonTargetOption(BackButtonTarget.Rs, s => s.RsTarget),
        new BackButtonTargetOption(BackButtonTarget.Select, s => "Back"),
        new BackButtonTargetOption(BackButtonTarget.Start, s => "Start"),
        new BackButtonTargetOption(BackButtonTarget.Guide, s => s.GuideTarget),
        new BackButtonTargetOption(BackButtonTarget.DpadUp, s => "D-pad ↑"),
        new BackButtonTargetOption(BackButtonTarget.DpadDown, s => "D-pad ↓"),
        new BackButtonTargetOption(BackButtonTarget.DpadLeft, s => "D-pad ←"),
        new BackButtonTargetOption(BackButtonTarget.DpadRight, s => "D-pad →"),
        new BackButtonTargetOption(BackButtonTarget.SystemKeys, s => left ? s.SysRqTarget : s.PauseTarget),
    };

    private void RefreshStatus()
    {
        StatusText = _wcState switch
        {
            null => Strings.WaitingConnection,
            "ready" => Strings.WcReady,
            "applied" => Strings.WcApplied,
            "restored" => Strings.WcRestored,
            "unavailable" => Strings.WcUnavailable,
            "error" => Strings.ErrorPrefix + _wcLastError,
            _ => _wcState
        };
    }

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

    partial void OnFirmwareChanged(string value) => OnPropertyChanged(nameof(FirmwareText));
    partial void OnPadInputLiveChanged(bool value) => OnPropertyChanged(nameof(PadInputIdle));

    partial void OnVibrationStrengthChanged(int value)
    {
        // Only preview user-driven slider changes, not snapshot loading.
        if (_loaded) ScheduleVibrationPreview(value);
    }

    private void ScheduleVibrationPreview(int strength)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        _ = PreviewVibrationDelayedAsync(strength, cts.Token);
    }

    private async Task PreviewVibrationDelayedAsync(int strength, CancellationToken ct)
    {
        try { await Task.Delay(180, ct); }
        catch (OperationCanceledException) { return; }
        try { await Client.PreviewVibrationAsync(Math.Clamp(strength, 0, 100), 350, ct); }
        catch { }
    }

    private void OnPadInput(PadInputState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            PressedButtons = state.Buttons;
            L4Down = state.L4Pressed;
            R4Down = state.R4Pressed;
            LeftStickX = state.LeftStickX;
            LeftStickY = state.LeftStickY;
            RightStickX = state.RightStickX;
            RightStickY = state.RightStickY;
        });
    }

    private void OnGyro(GyroPreview g)
    {
        var q = new Quaternion((float)g.X, (float)g.Y, (float)g.Z, (float)g.W);
        Dispatcher.UIThread.Post(() => Orientation = q);
    }

    private void ResetPadState()
    {
        PressedButtons = PadButtons.None;
        L4Down = false;
        R4Down = false;
        LeftStickX = LeftStickY = RightStickX = RightStickY = 0;
    }

    public override async Task ActivateAsync()
    {
        ResetPadState();
        Orientation = Quaternion.Identity;
        try { await Client.SubscribeGyroAsync(true); } catch { }
        try { await Client.SubscribePadInputAsync(true); } catch { }
    }

    public override async Task DeactivateAsync()
    {
        ResetPadState();
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = null;
        try { await Client.PreviewVibrationAsync(0, 50); } catch { }
        try { await Client.SubscribeGyroAsync(false); } catch { }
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
            VibrationStrength = Math.Clamp(c.VibrationStrength, 0, 100);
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
        if (!PadInputLive) ResetPadState();
        _wcState = s.WinControls.Status;
        _wcLastError = s.WinControls.LastError;
        RefreshStatus();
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
                VibrationStrength = Math.Clamp(VibrationStrength, 0, 100),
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
            if (state is not null)
            {
                _wcState = state.Status;
                _wcLastError = state.LastError;
                RefreshStatus();
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    [RelayCommand]
    private async Task TestVibrationAsync()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = null;
        try { await Client.PreviewVibrationAsync(Math.Clamp(VibrationStrength, 0, 100), 400); }
        catch (Exception ex) { LastError = ex.Message; }
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        try
        {
            var state = await Client.ResetWinControlsAsync();
            if (state is not null)
            {
                _wcState = state.Status;
                _wcLastError = state.LastError;
                RefreshStatus();
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }
}
