using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GPDControl.Desktop.Services;
using GPDControl.Protocol;

namespace GPDControl.Desktop.ViewModels;

public sealed class ControllerModeOption : LocalizedOption<ControllerMode>
{
    public ControllerModeOption(ControllerMode value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public sealed class TouchpadOption : LocalizedOption<TouchpadMode>
{
    public TouchpadOption(TouchpadMode value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public sealed class PaddleOption : LocalizedOption<PaddleMode>
{
    public PaddleOption(PaddleMode value, Func<AppStrings, string> labelFactory) : base(value, labelFactory) { }
}

public sealed record GyroAxisOption(int Value, string Label);

public partial class ControllerViewModel : PageViewModel
{
    public override string Title => Strings.ControllerTitle;
    public override string Subtitle => Strings.ControllerSubtitle;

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

    [ObservableProperty] private string _stateText = "";
    [ObservableProperty] private string _emulatedName = "--";
    [ObservableProperty] private string _imuText = "--";
    [ObservableProperty] private string _touchpadText = "--";
    [ObservableProperty] private string _backButtonsText = "--";
    [ObservableProperty] private string _lastError = "";
    [ObservableProperty] private Quaternion _orientation = Quaternion.Identity;
    [ObservableProperty] private bool _gyroLive;
    [ObservableProperty] private bool _isPlayStation = true;
    [ObservableProperty] private string _gyroAngles = "";
    [ObservableProperty] private string _gyroRates = "";

    private string? _controllerState;
    private string? _controllerLastError;
    private bool _imuPresent;
    private int _reportHz;
    private bool? _touchpadPresent;
    private bool? _backButtonsPresent;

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
            return Strings.GyroMapSummary(
                Axis(GyroXSource, GyroXInvert),
                Axis(GyroYSource, GyroYInvert),
                Axis(GyroZSource, GyroZInvert));
        }
    }

    public IReadOnlyList<ControllerModeOption> Modes { get; } = new[]
    {
        new ControllerModeOption(ControllerMode.Ps4, s => s.Ps4Mode),
        new ControllerModeOption(ControllerMode.Xbox, s => s.XboxMode),
        new ControllerModeOption(ControllerMode.SwitchPro, s => s.SwitchProMode),
        new ControllerModeOption(ControllerMode.Disabled, s => s.DisabledMode),
    };

    public IReadOnlyList<TouchpadOption> Touchpads { get; } = new[]
    {
        new TouchpadOption(TouchpadMode.Desktop, s => s.TouchpadDesktop),
        new TouchpadOption(TouchpadMode.DualSense, s => s.TouchpadPs4),
        new TouchpadOption(TouchpadMode.Disabled, s => s.TouchpadDisabled),
    };

    public IReadOnlyList<PaddleOption> PaddleModes { get; } = new[]
    {
        new PaddleOption(PaddleMode.SteamInput, s => s.PaddleSteam),
        new PaddleOption(PaddleMode.Keyboard, s => s.PaddleKeyboard),
        new PaddleOption(PaddleMode.Disabled, s => s.PaddleDisabled),
    };

    public IReadOnlyList<int> ImuRates { get; } = new[] { 100, 200, 400, 800 };
    public IReadOnlyList<GyroAxisOption> GyroAxes { get; } = new[]
    {
        new GyroAxisOption(0, "X"),
        new GyroAxisOption(1, "Y"),
        new GyroAxisOption(2, "Z"),
    };

    public ControllerViewModel(DaemonClient client) : base(client)
    {
        SelectedMode = Modes[0];
        SelectedTouchpad = Touchpads[0];
        SelectedPaddles = PaddleModes[0];
        GyroXSource = GyroAxes[0];
        GyroYSource = GyroAxes[1];
        GyroZSource = GyroAxes[2];
        GyroAngles = Strings.GyroNotStarted;
        StateText = Strings.WaitingConnection;
        Client.GyroReceived += OnGyro;
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        OnPropertyChanged(nameof(GyroMapSummary));
        RefreshStatus();
        if (!GyroLive) GyroAngles = Strings.GyroNotStarted;
    }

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

    private void RefreshStatus()
    {
        StateText = _controllerState switch
        {
            null => Strings.WaitingConnection,
            "running" => Strings.ControllerRunning,
            "waiting" => Strings.ControllerWaitingHardware,
            "disabled" => Strings.ControllerDisabled,
            "error" => Strings.ControllerError + _controllerLastError,
            _ => _controllerState
        };
        ImuText = _imuPresent ? Strings.ImuAvailable(_reportHz) : Strings.ImuUnavailable;
        TouchpadText = _touchpadPresent switch
        {
            true => Strings.TouchpadDetected,
            false => Strings.TouchpadNotDetected,
            null => "--",
        };
        BackButtonsText = _backButtonsPresent switch
        {
            true => Strings.BackButtonsDetected,
            false => Strings.BackButtonsNotDetected,
            null => "--",
        };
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

        _controllerState = s.Controller.State;
        _controllerLastError = s.Controller.LastError;
        EmulatedName = s.Controller.EmulatedName ?? "--";
        _imuPresent = s.Controller.ImuPresent;
        _reportHz = s.Controller.ReportHz;
        if (!s.Controller.ImuPresent || s.Controller.State != "running")
        {
            GyroLive = false;
            GyroAngles = Strings.GyroNotStarted;
        }
        _touchpadPresent = s.Controller.TouchpadPresent;
        _backButtonsPresent = s.Controller.BackButtonsPresent;
        RefreshStatus();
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
            if (state is not null)
            {
                _controllerState = state.State;
                _controllerLastError = state.LastError;
                RefreshStatus();
            }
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
            if (state is not null)
            {
                _controllerState = state.State;
                _controllerLastError = state.LastError;
                RefreshStatus();
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }
}
