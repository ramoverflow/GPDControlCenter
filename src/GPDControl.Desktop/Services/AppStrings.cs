using CommunityToolkit.Mvvm.ComponentModel;

namespace GPDControl.Desktop.Services;

public enum LanguageMode
{
    Auto = 0,
    Chinese = 1,
    English = 2,
}

/// <summary>
/// Language-aware UI strings. "Auto" samples the host locale once at startup:
/// any locale starting with "zh" selects Chinese, everything else selects
/// English (so a non-Chinese environment shows English only). The user can
/// override this from the Settings page; the choice is persisted and every
/// binding updates immediately.
/// </summary>
/// <remarks>
/// Deliberately plain C# string selection: no ResourceManager, no CultureInfo,
/// no reflection and no satellite assemblies. This keeps the NativeAOT / trim
/// analyzers and InvariantGlobalization=true happy.
/// </remarks>
public sealed class AppStrings : ObservableObject
{
    public static AppStrings Current { get; } = Create();

    private bool _isChinese;
    private LanguageMode _mode;

    private static AppStrings Create()
    {
        var instance = new AppStrings();
        instance.Apply(ParseMode(UiPreferences.LoadLanguage()));
        return instance;
    }

    private AppStrings() { }

    /// <summary>Raised whenever the active language changes.</summary>
    public event Action? LanguageChanged;

    public LanguageMode Mode => _mode;
    public bool IsChinese => _isChinese;

    public void SetMode(LanguageMode mode)
    {
        if (_mode == mode) return;
        Apply(mode);
        UiPreferences.SaveLanguage(ToSetting(mode));
        LanguageChanged?.Invoke();
    }

    /// <summary>
    /// Re-reads the language preference without writing it back. Used by the
    /// tray host process so its menu follows changes made by the UI process.
    /// </summary>
    public void RefreshFromPreferences()
    {
        Apply(ParseMode(UiPreferences.LoadLanguage()));
    }

    private void Apply(LanguageMode mode)
    {
        _mode = mode;
        _isChinese = mode switch
        {
            LanguageMode.Chinese => true,
            LanguageMode.English => false,
            _ => DetectChinese(),
        };
        NotifyAll();
    }

    private static LanguageMode ParseMode(string? value) => value switch
    {
        "zh" => LanguageMode.Chinese,
        "en" => LanguageMode.English,
        _ => LanguageMode.Auto,
    };

    private static string ToSetting(LanguageMode mode) => mode switch
    {
        LanguageMode.Chinese => "zh",
        LanguageMode.English => "en",
        _ => "auto",
    };

    private static bool DetectChinese()
    {
        // LANG is the normal desktop language setting. LC_ALL / LC_MESSAGES are
        // checked as well; "C" / "POSIX" / empty simply do not match "zh", so a
        // generic override cannot accidentally hide a Chinese LANG.
        return IsZh(Environment.GetEnvironmentVariable("LANG"))
            || IsZh(Environment.GetEnvironmentVariable("LC_ALL"))
            || IsZh(Environment.GetEnvironmentVariable("LC_MESSAGES"));
    }

    private static bool IsZh(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.AsSpan().Trim().StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    private string T(string zh, string en) => _isChinese ? zh : en;

    private void NotifyAll()
    {
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsChinese));

        // Shell / navigation
        OnPropertyChanged(nameof(RefreshButton));
        OnPropertyChanged(nameof(RestartServiceButton));
        OnPropertyChanged(nameof(ControlPanel));
        OnPropertyChanged(nameof(ConnectingText));
        OnPropertyChanged(nameof(ConnectedText));
        OnPropertyChanged(nameof(DisconnectedText));
        OnPropertyChanged(nameof(RestartFailed));
        OnPropertyChanged(nameof(HoursUnit));
        OnPropertyChanged(nameof(MinutesUnit));
        OnPropertyChanged(nameof(SecondsUnit));
        OnPropertyChanged(nameof(DashboardNav));
        OnPropertyChanged(nameof(TdpNav));
        OnPropertyChanged(nameof(ControllerNav));
        OnPropertyChanged(nameof(SettingsNav));

        // Dashboard
        OnPropertyChanged(nameof(DashboardTitle));
        OnPropertyChanged(nameof(DashboardSubtitle));
        OnPropertyChanged(nameof(Temperature));
        OnPropertyChanged(nameof(Usage));
        OnPropertyChanged(nameof(Frequency));
        OnPropertyChanged(nameof(Power));
        OnPropertyChanged(nameof(CoolingAndPower));
        OnPropertyChanged(nameof(Fan));
        OnPropertyChanged(nameof(Battery));
        OnPropertyChanged(nameof(BatteryPower));
        OnPropertyChanged(nameof(SystemStatus));
        OnPropertyChanged(nameof(FanModeLabel));
        OnPropertyChanged(nameof(ControllerLabel));
        OnPropertyChanged(nameof(PowerSource));
        OnPropertyChanged(nameof(AcOrBattery));
        OnPropertyChanged(nameof(Memory));
        OnPropertyChanged(nameof(SystemMemory));
        OnPropertyChanged(nameof(Vram));

        // TDP and fan
        OnPropertyChanged(nameof(TdpTitle));
        OnPropertyChanged(nameof(TdpSubtitle));
        OnPropertyChanged(nameof(ModeLabel));
        OnPropertyChanged(nameof(TdpLimit));
        OnPropertyChanged(nameof(TdpLimitHint));
        OnPropertyChanged(nameof(TempTarget));
        OnPropertyChanged(nameof(BoostOption));
        OnPropertyChanged(nameof(EnforceLimits));
        OnPropertyChanged(nameof(UnlockAdvanced));
        OnPropertyChanged(nameof(ApplyTdp));
        OnPropertyChanged(nameof(QuietPreset));
        OnPropertyChanged(nameof(BalancedPreset));
        OnPropertyChanged(nameof(PerformancePreset));
        OnPropertyChanged(nameof(FanTitle));
        OnPropertyChanged(nameof(TempSensor));
        OnPropertyChanged(nameof(ManualCurve));
        OnPropertyChanged(nameof(CurrentPwmLabel));
        OnPropertyChanged(nameof(ApplyFan));
        OnPropertyChanged(nameof(ResetFanCurve));
        OnPropertyChanged(nameof(ManualCurveHint));
        OnPropertyChanged(nameof(TdpQuiet));
        OnPropertyChanged(nameof(TdpBalanced));
        OnPropertyChanged(nameof(TdpPerformance));
        OnPropertyChanged(nameof(TdpCustom));
        OnPropertyChanged(nameof(FanAutoFirmware));
        OnPropertyChanged(nameof(FanManualCurve));
        OnPropertyChanged(nameof(FanFullSpeed));
        OnPropertyChanged(nameof(FanSensorEdge));
        OnPropertyChanged(nameof(FanSensorTctl));
        OnPropertyChanged(nameof(WaitingConnection));
        OnPropertyChanged(nameof(TdpUnavailable));
        OnPropertyChanged(nameof(ErrorPrefix));
        OnPropertyChanged(nameof(FanFirmwareAuto));
        OnPropertyChanged(nameof(FanManualRunning));
        OnPropertyChanged(nameof(FanUnavailable));

        // Controller
        OnPropertyChanged(nameof(ControllerTitle));
        OnPropertyChanged(nameof(ControllerSubtitle));
        OnPropertyChanged(nameof(OutputAndGyro));
        OnPropertyChanged(nameof(Emulation));
        OnPropertyChanged(nameof(Ps4Explanation));
        OnPropertyChanged(nameof(HidePadExplanation));
        OnPropertyChanged(nameof(EnableGyro));
        OnPropertyChanged(nameof(ImuRate));
        OnPropertyChanged(nameof(GyroAxisMapping));
        OnPropertyChanged(nameof(Invert));
        OnPropertyChanged(nameof(ResetGyroAxes));
        OnPropertyChanged(nameof(DefaultAxisHint));
        OnPropertyChanged(nameof(Touchpad));
        OnPropertyChanged(nameof(TouchpadHint));
        OnPropertyChanged(nameof(PaddleBehavior));
        OnPropertyChanged(nameof(NintendoAb));
        OnPropertyChanged(nameof(StickDeadzone));
        OnPropertyChanged(nameof(ApplyController));
        OnPropertyChanged(nameof(RestartController));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(EmulatedDevice));
        OnPropertyChanged(nameof(GyroPreview));
        OnPropertyChanged(nameof(AxisLegend));
        OnPropertyChanged(nameof(Tips));
        OnPropertyChanged(nameof(TipWaitingHardware));
        OnPropertyChanged(nameof(TipReconnect));
        OnPropertyChanged(nameof(Ps4Mode));
        OnPropertyChanged(nameof(XboxMode));
        OnPropertyChanged(nameof(SwitchProMode));
        OnPropertyChanged(nameof(DisabledMode));
        OnPropertyChanged(nameof(TouchpadDesktop));
        OnPropertyChanged(nameof(TouchpadPs4));
        OnPropertyChanged(nameof(TouchpadDisabled));
        OnPropertyChanged(nameof(PaddleSteam));
        OnPropertyChanged(nameof(PaddleKeyboard));
        OnPropertyChanged(nameof(PaddleDisabled));
        OnPropertyChanged(nameof(ControllerRunning));
        OnPropertyChanged(nameof(ControllerWaitingHardware));
        OnPropertyChanged(nameof(ControllerDisabled));
        OnPropertyChanged(nameof(ControllerError));
        OnPropertyChanged(nameof(ImuUnavailable));
        OnPropertyChanged(nameof(GyroNotStarted));
        OnPropertyChanged(nameof(TouchpadDetected));
        OnPropertyChanged(nameof(TouchpadNotDetected));
        OnPropertyChanged(nameof(BackButtonsDetected));
        OnPropertyChanged(nameof(BackButtonsNotDetected));
        OnPropertyChanged(nameof(GyroDisabled));

        // WinControls
        OnPropertyChanged(nameof(WinControlsSubtitle));
        OnPropertyChanged(nameof(HardwareConfig));
        OnPropertyChanged(nameof(MouseMapping));
        OnPropertyChanged(nameof(TriggerMapping));
        OnPropertyChanged(nameof(BackButtonMapping));
        OnPropertyChanged(nameof(BackButtonHint));
        OnPropertyChanged(nameof(VibrationStrength));
        OnPropertyChanged(nameof(CustomDeadzones));
        OnPropertyChanged(nameof(LeftCenter));
        OnPropertyChanged(nameof(LeftBoundary));
        OnPropertyChanged(nameof(RightCenter));
        OnPropertyChanged(nameof(RightBoundary));
        OnPropertyChanged(nameof(ApplyWinControls));
        OnPropertyChanged(nameof(RestoreBackup));
        OnPropertyChanged(nameof(ApplyRestartHint));
        OnPropertyChanged(nameof(Xbox360Mapping));
        OnPropertyChanged(nameof(Live));
        OnPropertyChanged(nameof(PadNotRunning));
        OnPropertyChanged(nameof(HighlightHint));
        OnPropertyChanged(nameof(FirmwareLabel));
        OnPropertyChanged(nameof(Backup));
        OnPropertyChanged(nameof(Available));
        OnPropertyChanged(nameof(RgbTitle));
        OnPropertyChanged(nameof(Hue));
        OnPropertyChanged(nameof(Brightness));
        OnPropertyChanged(nameof(MouseUnchanged));
        OnPropertyChanged(nameof(MouseGpd));
        OnPropertyChanged(nameof(MouseWasd));
        OnPropertyChanged(nameof(TriggerUnchanged));
        OnPropertyChanged(nameof(TriggerGpd));
        OnPropertyChanged(nameof(TriggerMouseClicks));
        OnPropertyChanged(nameof(TestVibration));
        OnPropertyChanged(nameof(VibrationPreviewHint));
        OnPropertyChanged(nameof(RgbOff));
        OnPropertyChanged(nameof(RgbSolid));
        OnPropertyChanged(nameof(RgbPulse));
        OnPropertyChanged(nameof(RgbRainbow));
        OnPropertyChanged(nameof(IndependentF20));
        OnPropertyChanged(nameof(IndependentF21));
        OnPropertyChanged(nameof(LbTarget));
        OnPropertyChanged(nameof(RbTarget));
        OnPropertyChanged(nameof(LtTarget));
        OnPropertyChanged(nameof(RtTarget));
        OnPropertyChanged(nameof(LsTarget));
        OnPropertyChanged(nameof(RsTarget));
        OnPropertyChanged(nameof(GuideTarget));
        OnPropertyChanged(nameof(SysRqTarget));
        OnPropertyChanged(nameof(PauseTarget));
        OnPropertyChanged(nameof(WcReady));
        OnPropertyChanged(nameof(WcApplied));
        OnPropertyChanged(nameof(WcRestored));
        OnPropertyChanged(nameof(WcUnavailable));

        // Settings page
        OnPropertyChanged(nameof(SettingsTitle));
        OnPropertyChanged(nameof(SettingsSubtitle));
        OnPropertyChanged(nameof(SystemTuning));
        OnPropertyChanged(nameof(ScreenBrightness));
        OnPropertyChanged(nameof(MuteTooltip));
        OnPropertyChanged(nameof(OutputVolume));
        OnPropertyChanged(nameof(MutedText));
        OnPropertyChanged(nameof(DiagnosticsTitle));
        OnPropertyChanged(nameof(RunDiagnostics));
        OnPropertyChanged(nameof(LoadLogs));
        OnPropertyChanged(nameof(ConfigFolder));
        OnPropertyChanged(nameof(LogsTitle));
        OnPropertyChanged(nameof(AboutTitle));
        OnPropertyChanged(nameof(DiagnosticsNotRun));
        OnPropertyChanged(nameof(DiagnosticsAllOk));
        OnPropertyChanged(nameof(LanguageTitle));
        OnPropertyChanged(nameof(LanguageLabel));
        OnPropertyChanged(nameof(LanguageHint));
        OnPropertyChanged(nameof(AutoOptionLabel));
        OnPropertyChanged(nameof(ChineseOptionLabel));
        OnPropertyChanged(nameof(EnglishOptionLabel));
        OnPropertyChanged(nameof(WindowStartupTitle));
        OnPropertyChanged(nameof(CloseToTrayOption));
        OnPropertyChanged(nameof(CloseToTrayHint));
        OnPropertyChanged(nameof(AutoStartOption));
        OnPropertyChanged(nameof(AutoStartHint));
        OnPropertyChanged(nameof(TrayShowWindow));
        OnPropertyChanged(nameof(TrayHideWindow));
        OnPropertyChanged(nameof(TrayExit));
        OnPropertyChanged(nameof(TrayTooltip));
    }

    // Shell / navigation
    public string RefreshButton => T("刷新", "Refresh");
    public string RestartServiceButton => T("重启服务", "Restart service");
    public string ControlPanel => T("控制面板", "Control panel");
    public string ConnectingText => T("正在连接守护进程…", "Connecting to daemon…");
    public string ConnectedText => T("已连接", "Connected");
    public string DisconnectedText => T("未连接", "Disconnected");
    public string HoursUnit => T("小时", "h");
    public string MinutesUnit => T("分", "min");
    public string SecondsUnit => T("秒", "s");
    public string DashboardNav => T("概览", "Overview");
    public string DashboardTitle => T("概览", "Overview");
    public string DashboardSubtitle => T("CPU / GPU / 风扇 / 电池实时状态", "Live CPU / GPU / fan / battery status");
    public string TdpNav => T("TDP 与风扇", "TDP & fan");
    public string ControllerNav => T("控制器", "Controller");
    public string SettingsNav => T("设置", "Settings");

    // Dashboard
    public string Temperature => T("温度", "Temperature");
    public string Usage => T("占用", "Usage");
    public string Frequency => T("频率", "Frequency");
    public string Power => T("功耗", "Power");
    public string CoolingAndPower => T("散热与电源", "Cooling & power");
    public string Fan => T("风扇", "Fan");
    public string Battery => T("电池", "Battery");
    public string BatteryPower => T("电池功耗", "Battery power");
    public string SystemStatus => T("系统状态", "System status");
    public string FanModeLabel => T("风扇模式", "Fan mode");
    public string ControllerLabel => T("控制器", "Controller");
    public string PowerSource => T("电源", "Power");
    public string AcOrBattery => T("AC / 电池", "AC / battery");
    public string Memory => T("内存", "Memory");
    public string SystemMemory => T("系统内存", "System memory");
    public string Vram => T("显存", "VRAM");
    public string ControllerRunning => T("运行中", "Running");
    public string ControllerWaiting => T("等待手柄", "Waiting for controller");
    public string ControllerDisabled => T("已禁用", "Disabled");
    public string ControllerErrorState => T("错误", "Error");
    public string FanAuto => T("自动", "Auto");
    public string FanManual => T("手动曲线", "Manual curve");
    public string FanFull => T("全速", "Full speed");

    // TDP and fan
    public string TdpTitle => T("TDP 与风扇", "TDP & fan");
    public string TdpSubtitle => T("功耗、温度目标与风扇曲线", "Power limit, temperature target and fan curve");
    public string ModeLabel => T("模式", "Mode");
    public string TdpLimit => T("TDP 上限", "TDP limit");
    public string TdpLimitHint => T("4–28 W；解锁后最高 32 W，注意散热。", "4–28 W; up to 32 W when unlocked. Mind the thermals.");
    public string TempTarget => T("温度目标", "Temperature target");
    public string BoostOption => T("允许 TDP Boost（短时提高 fast/slow 限制）", "Allow TDP Boost (short-term fast/slow limit raise)");
    public string EnforceLimits => T("强制设备安全范围", "Enforce safe device limits");
    public string UnlockAdvanced => T("解锁高级范围（最高 32 W）", "Unlock advanced range (up to 32 W)");
    public string ApplyTdp => T("应用 TDP", "Apply TDP");
    public string QuietPreset => T("静音 8W", "Quiet 8W");
    public string BalancedPreset => T("均衡 15W", "Balanced 15W");
    public string PerformancePreset => T("性能 25W", "Performance 25W");
    public string FanTitle => T("风扇", "Fan");
    public string TempSensor => T("温度传感器", "Temperature sensor");
    public string ManualCurve => T("手动曲线", "Manual curve");
    public string ApplyFan => T("应用风扇", "Apply fan");
    public string ResetFanCurve => T("恢复默认曲线", "Restore default curve");
    public string ManualCurveHint => T("手动曲线退出后自动回到固件控制。", "Leaving the manual curve returns control to firmware.");
    public string TdpQuiet => T("静音", "Quiet");
    public string TdpBalanced => T("均衡", "Balanced");
    public string TdpPerformance => T("性能", "Performance");
    public string TdpCustom => T("自定义", "Custom");
    public string FanAutoFirmware => T("自动（固件）", "Auto (firmware)");
    public string FanManualCurve => T("手动曲线", "Manual curve");
    public string FanFullSpeed => T("全速", "Full speed");
    public string FanSensorEdge => T("Edge（GPU 边缘）", "Edge (GPU edge)");
    public string FanSensorTctl => T("Tctl（CPU 结温）", "Tctl (CPU junction)");
    public string WaitingConnection => T("等待连接", "Waiting for connection");
    public string TdpUnavailable => T("不可用：acpi_call 未加载", "Unavailable: acpi_call not loaded");
    public string ErrorPrefix => T("错误：", "Error: ");
    public string RestartFailed(string message) => IsChinese ? $"重启失败: {message}" : $"Restart failed: {message}";
    public string NotConnectedWithError(string message) => IsChinese ? $"未连接: {message}" : $"Not connected: {message}";
    public string DisconnectedWithError(string message) => IsChinese ? $"已断开: {message}" : $"Disconnected: {message}";
    public string ProtocolMismatch(int uiVersion, int daemonVersion)
        => IsChinese
            ? $"协议不匹配: UI {uiVersion}, daemon {daemonVersion}"
            : $"Protocol mismatch: UI {uiVersion}, daemon {daemonVersion}";
    public string FanFirmwareAuto => T("固件自动控制", "Firmware controlled");
    public string FanManualRunning => T("手动曲线运行中", "Manual curve active");
    public string FanUnavailable => T("不可用：未找到 gpdfan", "Unavailable: gpdfan not found");
    public string TdpApplied(int watts, bool boost)
        => IsChinese
            ? $"已应用 {watts} W{(boost ? " · Boost" : "")}"
            : $"Applied {watts} W{(boost ? " · Boost" : "")}";
    public string CurrentPwmLabel(string pwm) => IsChinese ? $"当前 PWM {pwm}" : $"Current PWM {pwm}";

    // Controller
    public string ControllerTitle => T("控制器", "Controller");
    public string ControllerSubtitle => T("PS4（蓝牙/体感）/ Xbox 360 / Switch Pro（蓝牙/体感）", "PS4 (BT/gyro) / Xbox 360 / Switch Pro (BT/gyro)");
    public string OutputAndGyro => T("输出与体感", "Output & motion");
    public string Emulation => T("控制器模拟", "Controller emulation");
    public string Ps4Explanation => T("PS4 使用蓝牙 DualShock 4 模拟，支持体感和触摸板；Switch Pro 使用原生蓝牙 HID，支持体感（无触摸板）；Xbox 360 不支持体感。", "PS4 uses Bluetooth DualShock 4 emulation with gyro and touchpad; Switch Pro uses native Bluetooth HID with gyro (no touchpad); Xbox 360 has no gyro.");
    public string HidePadExplanation => T("使用模拟手柄时，本机 Xbox 360 手柄会自动隐藏，Eden 只会看到一个模拟手柄；切回禁用或停止服务后自动恢复。切换模式后请重启 Eden 或重新打开输入设置。", "While an emulated controller is active, the built-in Xbox 360 pad is hidden and Eden sees only the virtual pad. It returns when you switch to Disabled or stop the service. Restart Eden or reopen input settings after switching modes.");
    public string EnableGyro => T("启用体感（IMU）", "Enable motion (IMU)");
    public string ImuRate => T("IMU 采样率", "IMU sample rate");
    public string GyroAxisMapping => T("体感轴映射（陀螺仪）", "Gyro axis mapping");
    public string Invert => T("翻转", "Invert");
    public string ResetGyroAxes => T("恢复默认轴映射", "Reset axis mapping");
    public string DefaultAxisHint => T("默认 X→X、Y→Y、Z→Z，本机默认翻转 Y。若某轴方向仍相反，调整对应来源或勾选“翻转”后应用。应用后转动设备，3D 预览会按映射后的轴旋转；此设置同时影响 PS4 输出和 3D 预览。", "Default X→X, Y→Y, Z→Z with Y inverted on this unit. If an axis still feels reversed, change its source or check Invert and apply. Rotate the device afterwards to see the 3D preview follow the mapped axes; this also affects PS4 output.");
    public string Touchpad => T("触摸板", "Touchpad");
    public string TouchpadHint => T("桌面直通不会拦截触摸板；选择 PS4 后桌面触摸板会暂时不可用。", "Desktop passthrough does not intercept the touchpad; selecting PS4 makes the desktop touchpad temporarily unavailable.");
    public string PaddleBehavior => T("背键行为", "Rear buttons");
    public string NintendoAb => T("A/B、X/Y 交换（Nintendo 模式）", "Swap A/B and X/Y (Nintendo mode)");
    public string StickDeadzone => T("摇杆死区", "Stick deadzone");
    public string ApplyController => T("应用控制器设置", "Apply controller settings");
    public string RestartController => T("重启控制器", "Restart controller");
    public string Status => T("状态", "Status");
    public string EmulatedDevice => T("模拟设备", "Emulated device");
    public string GyroPreview => T("体感预览", "Motion preview");
    public string AxisLegend => T("X 红 · Y 绿 · Z 蓝", "X red · Y green · Z blue");
    public string Tips => T("提示", "Tips");
    public string TipWaitingHardware => T("如果状态一直显示“等待物理手柄”，请确认机身侧面的 Gamepad / Mouse 开关在 Gamepad 模式。", "If the status stays at \"Waiting for controller\", check that the side Gamepad / Mouse switch is set to Gamepad.");
    public string TipReconnect => T("修改控制器模式或触摸板设置会让虚拟手柄短暂断开，这是正常现象。", "Changing the controller mode or touchpad setting briefly disconnects the virtual pad; this is normal.");
    public string Ps4Mode => T("PS4（蓝牙/体感）", "PS4 (Bluetooth/gyro)");
    public string XboxMode => T("Xbox 360（无体感）", "Xbox 360 (no gyro)");
    public string SwitchProMode => T("Switch Pro（蓝牙/体感）", "Switch Pro (Bluetooth/gyro)");
    public string DisabledMode => T("禁用", "Disabled");
    public string TouchpadDesktop => T("桌面直通（推荐）", "Desktop passthrough (recommended)");
    public string TouchpadPs4 => T("模拟 PS4 触摸板", "Emulated PS4 touchpad");
    public string TouchpadDisabled => T("禁用", "Disabled");
    public string PaddleSteam => T("Steam Input 背键", "Steam Input paddles");
    public string PaddleKeyboard => T("键盘按键", "Keyboard keys");
    public string PaddleDisabled => T("禁用", "Disabled");
    public string ControllerWaitingHardware => T("等待物理手柄（请切到 Gamepad 模式）", "Waiting for physical pad (switch to Gamepad mode)");
    public string ControllerError => T("错误：", "Error: ");
    public string ImuUnavailable => T("不可用", "Unavailable");
    public string GyroNotStarted => T("体感未启动", "Motion not started");
    public string GyroDisabled => T("体感未启用", "Motion disabled");
    public string TouchpadDetected => T("已检测到", "Detected");
    public string TouchpadNotDetected => T("未检测到 / 未启用", "Not detected / disabled");
    public string BackButtonsDetected => T("已检测到", "Detected");
    public string BackButtonsNotDetected => T("未检测到", "Not detected");
    public string GyroMapSummary(string x, string y, string z)
        => IsChinese ? $"当前映射：X←{x}  Y←{y}  Z←{z}" : $"Mapping: X←{x}  Y←{y}  Z←{z}";
    public string ImuAvailable(int hz) => IsChinese ? $"可用 · {hz} Hz" : $"Available · {hz} Hz";

    // WinControls
    public string WinControlsSubtitle => T("GPD 硬件：背键映射、鼠标模式、震动、RGB", "GPD hardware: rear buttons, mouse mode, vibration, RGB");
    public string HardwareConfig => T("硬件配置", "Hardware config");
    public string FirmwareLabel(string firmware) => IsChinese ? $"固件 {firmware}" : $"Firmware {firmware}";
    public string MouseMapping => T("鼠标模式映射", "Mouse mode mapping");
    public string TriggerMapping => T("扳机映射", "Trigger mapping");
    public string BackButtonMapping => T("L4 / R4 背键映射", "L4 / R4 rear button mapping");
    public string BackButtonHint => T("支持映射为 A/B/X/Y、肩键、扳机、L3/R3、Back/Start/Guide 和方向键。映射由守护进程合成，使用内部触发键并独占厂商键盘接口，不会向桌面发送按键；按住背键时目标按键保持按下。应用后控制器会重启约 1–2 秒。", "Can be mapped to A/B/X/Y, shoulders, triggers, L3/R3, Back/Start/Guide and the D-pad. The daemon synthesizes the target using an internal trigger and an exclusive grab of the vendor keyboard interface, so no keys reach the desktop; the target stays held while the rear button is held. The controller restarts for about 1–2 seconds after applying.");
    public string VibrationStrength => T("震动强度", "Vibration strength");
    public string TestVibration => T("测试震动", "Test vibration");
    public string VibrationPreviewHint => T("拖动滑块会短震预览当前强度；点击按钮可重复测试。", "Dragging the slider briefly vibrates at the selected strength; click the button to test again.");
    public string CustomDeadzones => T("设置自定义摇杆死区", "Set custom stick deadzones");
    public string LeftCenter => T("左中心", "Left center");
    public string LeftBoundary => T("左边界", "Left boundary");
    public string RightCenter => T("右中心", "Right center");
    public string RightBoundary => T("右边界", "Right boundary");
    public string ApplyWinControls => T("应用 WinControls", "Apply WinControls");
    public string RestoreBackup => T("恢复备份", "Restore backup");
    public string ApplyRestartHint => T("应用后控制器会重启约 1–2 秒；请勿在游戏中操作。", "The controller restarts for about 1–2 seconds after applying; do not do this in-game.");
    public string Xbox360Mapping => T("Xbox 360 按键映射", "Xbox 360 button mapping");
    public string Live => T("实时", "Live");
    public string PadNotRunning => T("控制器未运行", "Controller not running");
    public string HighlightHint => T("摇动手柄时示意图会跟随体感姿态转动；左右摇杆会跟随当前摇杆位置移动；按下 L4/R4 后，对应映射的 Xbox 按键和背键标记会在图中高亮，并显示手柄的实时按键状态。", "The diagram tilts with controller motion and the sticks follow live stick positions; pressing L4/R4 highlights the mapped Xbox button and rear-button marker, and live pad input is shown.");
    public string Firmware => T("固件", "Firmware");
    public string Backup => T("备份", "Backup");
    public string Available => T("可用", "Available");
    public string RgbTitle => T("RGB（仅部分固件）", "RGB (some firmware only)");
    public string Hue => T("色相", "Hue");
    public string Brightness => T("亮度", "Brightness");
    public string MouseUnchanged => T("不修改", "Unchanged");
    public string MouseGpd => T("GPD 鼠标模式", "GPD mouse mode");
    public string MouseWasd => T("游戏 WASD", "Game WASD");
    public string TriggerUnchanged => T("不修改", "Unchanged");
    public string TriggerGpd => T("GPD（RT 快速鼠标）", "GPD (RT fast mouse)");
    public string TriggerMouseClicks => T("鼠标左右键", "Mouse buttons");
    public string RgbOff => T("关闭", "Off");
    public string RgbSolid => T("常亮", "Solid");
    public string RgbPulse => T("呼吸", "Pulse");
    public string RgbRainbow => T("彩虹", "Rainbow");
    public string IndependentF20 => T("独立按键 F20", "Independent key F20");
    public string IndependentF21 => T("独立按键 F21", "Independent key F21");
    public string LbTarget => T("LB（左肩键）", "LB (left shoulder)");
    public string RbTarget => T("RB（右肩键）", "RB (right shoulder)");
    public string LtTarget => T("LT（左扳机）", "LT (left trigger)");
    public string RtTarget => T("RT（右扳机）", "RT (right trigger)");
    public string LsTarget => T("L3（左摇杆按下）", "L3 (left stick press)");
    public string RsTarget => T("R3（右摇杆按下）", "R3 (right stick press)");
    public string GuideTarget => T("Guide（Xbox 键）", "Guide (Xbox button)");
    public string SysRqTarget => T("系统键 SysRq（兼容）", "System key SysRq (compat)");
    public string PauseTarget => T("系统键 Pause（兼容）", "System key Pause (compat)");
    public string WcReady => T("就绪", "Ready");
    public string WcApplied => T("已应用（控制器会短暂重连）", "Applied (controller briefly reconnects)");
    public string WcRestored => T("已恢复备份", "Backup restored");
    public string WcUnavailable => T("不可用：未找到 WinControls", "Unavailable: WinControls not found");
    public string BackButtonSummary(string side, string label) => $"{side}  →  {label}";

    // Settings page
    public string SettingsTitle => T("设置", "Settings");
    public string SettingsSubtitle => T("语言、窗口与启动、亮度、音量、诊断、日志与关于", "Language, window & startup, brightness, volume, diagnostics, logs and about");
    public string SystemTuning => T("系统调节", "System controls");
    public string ScreenBrightness => T("屏幕亮度", "Screen brightness");
    public string MuteTooltip => T("静音 / 取消静音", "Mute / unmute");
    public string OutputVolume => T("输出音量", "Output volume");
    public string MutedText => T("已静音", "Muted");
    public string DiagnosticsTitle => T("诊断", "Diagnostics");
    public string RunDiagnostics => T("运行诊断", "Run diagnostics");
    public string LoadLogs => T("加载日志", "Load logs");
    public string ConfigFolder => T("配置目录", "Config folder");
    public string LogsTitle => T("日志", "Logs");
    public string AboutTitle => T("关于", "About");
    public string LanguageTitle => T("语言", "Language");
    public string LanguageLabel => T("界面语言", "UI language");
    public string LanguageHint => T("默认跟随系统语言；非中文环境显示英文。切换后立即预览并保存。", "Follows the system language by default; non-Chinese locales show English. Changes apply and are saved immediately.");
    public string AutoOptionLabel => T("跟随系统", "Follow system");
    public string ChineseOptionLabel => T("中文", "Chinese");
    public string EnglishOptionLabel => T("English", "English");
    public string WindowStartupTitle => T("窗口与启动", "Window & startup");
    public string CloseToTrayOption => T("关闭窗口时最小化到系统托盘", "Minimize to system tray when closing the window");
    public string CloseToTrayHint => T("启用后关闭窗口会释放窗口占用的内存和显存并驻留轻量系统托盘；双击托盘图标显示或隐藏窗口，右键托盘可显示菜单或退出。关闭此选项后，关闭窗口将直接退出程序。", "When enabled, closing the window releases its memory and VRAM and keeps only a lightweight system tray process; double-click the tray icon to show or hide the window, or right-click it for the menu and quit. When disabled, closing the window exits the app.");
    public string AutoStartOption => T("开机自动启动", "Start automatically at login");
    public string AutoStartHint => T("在 ~/.config/autostart 中创建用户启动项，登录后在系统托盘中静默启动。", "Creates a user autostart entry in ~/.config/autostart and starts hidden in the system tray at login.");
    public string TrayShowWindow => T("显示窗口", "Show window");
    public string TrayHideWindow => T("隐藏到系统托盘", "Hide to tray");
    public string TrayExit => T("退出", "Quit");
    public string TrayTooltip => "GPD Control Center";
    public string DiagnosticsNotRun => T("尚未运行", "Not run yet");
    public string DiagnosticsAllOk => T("全部通过", "All passed");
    public string DiagnosticsFailed(int count) => IsChinese ? $"{count} 项失败" : $"{count} failed";
}
