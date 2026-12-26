using System.Diagnostics;
using System.Numerics;
using GPDControl.Protocol;

namespace GPDControl.Daemon.Controllers;

public sealed class ControllerPipeline : IDisposable
{
    private readonly StateHub _hub;
    private readonly ConfigStore _config;
    private readonly ControllerConfig _cfg;
    private readonly WinControlsConfig _winControls;
    private readonly CancellationToken _ct;
    private readonly GyroState _gyro;
    private Quaternion _orientation = Quaternion.Identity;
    private bool _orientationInitialized;
    private long _tiltInvalidSinceNs;
    private long _lastImuNs;
    private long _lastGyroPublishTicks;

    private EvdevDevice? _gamepad;
    private EvdevDevice? _back;
    private EvdevDevice? _touch;
    private IioImu? _imu;
    private UhidDevice? _uhid;
    private byte[]? _switchMac;
    private readonly ControllerState _state = new();
    private readonly List<Native.PollFd> _fds = new();
    private int _sequence;
    private long _lastReportTicks;
    private PadButtons _lastPadButtons;
    private bool _lastL4Pressed;
    private bool _lastR4Pressed;
    private float _lastLeftX;
    private float _lastLeftY;
    private float _lastRightX;
    private float _lastRightY;
    private bool _padInputPublished;
    private long _backLLastEventTicks;
    private long _backRLastEventTicks;
    private bool _backLKeyDown;
    private bool _backRKeyDown;

    // The EC macro engine pulses F20/F21 down/up while a rear button is held.
    // Latch the trigger for a short window so the synthesized gamepad button
    // stays pressed instead of flickering at the macro pulse rate.
    private static readonly long BackButtonHoldTicks = Stopwatch.Frequency * 120 / 1000;

    public bool HasTouchpad => _touch is not null;
    public bool HasImu => _imu is not null;

    public ControllerPipeline(StateHub hub, ConfigStore config, ControllerConfig cfg, CancellationToken ct, GyroState gyro)
    {
        _hub = hub;
        _config = config;
        _cfg = cfg;
        _winControls = config.Snapshot().WinControls ?? new WinControlsConfig();
        _ct = ct;
        _gyro = gyro;
    }

    public void Run()
    {
        if (_cfg.Mode == ControllerMode.Xbox)
        {
            RunXbox();
            return;
        }
        if (_cfg.Mode == ControllerMode.SwitchPro)
        {
            RunSwitchPro();
            return;
        }
        RunPs4();
    }

    private void RunPs4()
    {
        var gamepadPath = FindGamepad();
        if (gamepadPath is null) throw new InvalidOperationException("Xbox 360 pad not found (device may be in Mouse mode)");
        _gamepad = EvdevDevice.Open(gamepadPath, grab: true, writable: true) ?? throw new InvalidOperationException("Could not open physical gamepad");
        Logger.Info($"Controller: physical gamepad {gamepadPath} ({_gamepad.Name})");

        OpenBackButtons();

        if (_cfg.Touchpad == TouchpadMode.DualSense)
        {
            var touchPath = FindTouchpad();
            if (touchPath is not null)
            {
                _touch = EvdevDevice.Open(touchPath, grab: true);
                if (_touch is not null) Logger.Info($"Controller: touchpad {touchPath}");
            }
            else Logger.Warn("Controller: touchpad requested but not found.");
        }

        if (_cfg.GyroEnabled)
        {
            _imu = IioImu.Open(_cfg.ImuHz);
            if (_imu is null) Logger.Warn("Controller: IMU unavailable, gyro disabled.");
        }

        var uniq = ReadMacAddress();
        _uhid = UhidDevice.Create(
            "Wireless Controller",
            "gpdcc/main", uniq,
            Ds4.Descriptor, Ds4.Vendor, Ds4.Product,
            0x0100, 0x05, Ds4.GetFeatureReport);
        if (_uhid is null) throw new InvalidOperationException("Could not create UHID DualShock 4 device");
        PhysicalPadHider.Hide();

        _state.NintendoAb = _cfg.NintendoAb;
        _lastImuNs = 0;
        _orientation = Quaternion.Identity;
        _orientationInitialized = false;
        _tiltInvalidSinceNs = 0;
        _gyro.Set(null);
        BuildPollList();
        var reportHz = _imu is not null ? Math.Clamp(_cfg.ImuHz, 100, 800) : 125;
        var reportIntervalTicks = Stopwatch.Frequency / reportHz;
        SetStatus(new ControllerStatus
        {
            State = "running",
            Mode = _cfg.Mode,
            Running = true,
            GamepadPresent = true,
            ImuPresent = _imu is not null,
            TouchpadPresent = _touch is not null,
            BackButtonsPresent = _back is not null,
            ReportHz = reportHz,
            EmulatedName = "DualShock 4 (Bluetooth)",
            LastError = null
        });
        Logger.Info($"Controller: DualShock 4 emulation running at {reportHz} Hz.");

        var poll = _fds.ToArray();
        var lastConfig = _cfg;
        while (!_ct.IsCancellationRequested)
        {
            if (!ReferenceEquals(_config.Snapshot().Controller, lastConfig))
                break;

            var timeout = (int)Math.Clamp((reportIntervalTicks - (Stopwatch.GetTimestamp() - _lastReportTicks)) * 1000 / Stopwatch.Frequency, 1, 20);
            Native.poll(poll, (nuint)poll.Length, timeout);
            // All descriptors are non-blocking. Drain unconditionally: some
            // IIO character devices do not report POLLIN reliably through this
            // poll wrapper, and reading is cheap when no data is pending.
            _gamepad?.ReadEvents(ProcessGamepad);
            _back?.ReadEvents(ProcessBackButton);
            _touch?.ReadEvents(ProcessTouchpad);
            EnsureInputDevicesAlive();
            _uhid?.ReadEvents(ProcessOutputReport);
            if (_imu is not null) ProcessImu();
            UpdateBackButtonLatch();
            var effective = EffectiveState();
            if (_hub.HasInputSubscribers) PublishPadInput(effective);

            var now = Stopwatch.GetTimestamp();
            if (now - _lastReportTicks >= reportIntervalTicks)
            {
                _lastReportTicks = now;
                _uhid?.SendInput(Ds4.BuildReport(effective, _sequence++));
            }
        }
    }

    private void RunXbox()
    {
        var gamepadPath = FindGamepad();
        if (gamepadPath is null) throw new InvalidOperationException("Xbox 360 pad not found (device may be in Mouse mode)");
        _gamepad = EvdevDevice.Open(gamepadPath, grab: true, writable: true) ?? throw new InvalidOperationException("Could not open physical gamepad");
        OpenBackButtons();
        using var output = UinputGamepad.Create(GamepadProfile.Xbox360) ?? throw new InvalidOperationException("Could not create uinput Xbox device");
        PhysicalPadHider.Hide();
        _state.NintendoAb = _cfg.NintendoAb;
        SetStatus(new ControllerStatus
        {
            State = "running",
            Mode = _cfg.Mode,
            Running = true,
            GamepadPresent = true,
            ImuPresent = false,
            TouchpadPresent = false,
            BackButtonsPresent = _back is not null,
            ReportHz = 125,
            EmulatedName = "Xbox 360"
        });
        Logger.Info("Controller: Xbox 360 uinput emulation running.");
        var fds = new List<Native.PollFd>
        {
            new() { Fd = _gamepad.Fd, Events = Native.POLLIN }
        };
        if (_back is not null) fds.Add(new() { Fd = _back.Fd, Events = Native.POLLIN });
        var poll = fds.ToArray();
        var lastConfig = _cfg;
        var lastUpdate = 0L;
        var interval = Stopwatch.Frequency / 125;
        while (!_ct.IsCancellationRequested)
        {
            if (!ReferenceEquals(_config.Snapshot().Controller, lastConfig)) break;
            Native.poll(poll, (nuint)poll.Length, 4);
            _gamepad.ReadEvents(ProcessGamepad);
            _back?.ReadEvents(ProcessBackButton);
            EnsureInputDevicesAlive();
            UpdateBackButtonLatch();
            var effective = EffectiveState();
            if (_hub.HasInputSubscribers) PublishPadInput(effective);
            var now = Stopwatch.GetTimestamp();
            if (now - lastUpdate >= interval)
            {
                lastUpdate = now;
                output.Update(effective);
            }
        }
    }

    private void RunSwitchPro()
    {
        var gamepadPath = FindGamepad();
        if (gamepadPath is null) throw new InvalidOperationException("Xbox 360 pad not found (device may be in Mouse mode)");
        _gamepad = EvdevDevice.Open(gamepadPath, grab: true, writable: true) ?? throw new InvalidOperationException("Could not open physical gamepad");
        Logger.Info($"Controller: physical gamepad {gamepadPath} ({_gamepad.Name})");

        OpenBackButtons();

        if (_cfg.GyroEnabled)
        {
            _imu = IioImu.Open(_cfg.ImuHz);
            if (_imu is null) Logger.Warn("Controller: IMU unavailable, gyro disabled.");
        }

        var macText = ReadMacAddress();
        _switchMac = Convert.FromHexString(macText.Replace(":", ""));
        _uhid = UhidDevice.Create(
            "Pro Controller",
            "gpdcc/main", macText,
            SwitchPro.Descriptor, SwitchPro.Vendor, SwitchPro.Product,
            0x0100, 0x05, null);
        if (_uhid is null) throw new InvalidOperationException("Could not create UHID Switch Pro device");
        PhysicalPadHider.Hide();

        _state.NintendoAb = _cfg.NintendoAb;
        _lastImuNs = 0;
        _orientation = Quaternion.Identity;
        _orientationInitialized = false;
        _tiltInvalidSinceNs = 0;
        _lastReportTicks = 0;
        _gyro.Set(null);
        BuildPollList();
        SetStatus(new ControllerStatus
        {
            State = "running",
            Mode = _cfg.Mode,
            Running = true,
            GamepadPresent = true,
            ImuPresent = _imu is not null,
            TouchpadPresent = false,
            BackButtonsPresent = _back is not null,
            ReportHz = 100,
            EmulatedName = "Nintendo Switch Pro Controller",
            LastError = null
        });
        Logger.Info($"Controller: Switch Pro HID emulation running at 100 Hz (IMU {(_imu is not null ? "on" : "off")}).");

        var poll = _fds.ToArray();
        var lastConfig = _cfg;
        var interval = Stopwatch.Frequency / 100;
        while (!_ct.IsCancellationRequested)
        {
            if (!ReferenceEquals(_config.Snapshot().Controller, lastConfig)) break;
            Native.poll(poll, (nuint)poll.Length, 5);
            _gamepad?.ReadEvents(ProcessGamepad);
            _back?.ReadEvents(ProcessBackButton);
            EnsureInputDevicesAlive();
            _uhid?.ReadEvents(ProcessSwitchOutput);
            if (_imu is not null) ProcessImu();
            UpdateBackButtonLatch();
            var effective = EffectiveState();
            if (_hub.HasInputSubscribers) PublishPadInput(effective);

            var now = Stopwatch.GetTimestamp();
            if (now - _lastReportTicks >= interval)
            {
                _lastReportTicks = now;
                _uhid?.SendInput(SwitchPro.BuildFullReport(effective, (byte)_sequence++, _imu is not null));
            }
        }
    }

    private void EnsureInputDevicesAlive()
    {
        if (_gamepad?.Disconnected == true)
            throw new InvalidOperationException("Physical gamepad disconnected (device re-enumerated)");
        if (_back?.Disconnected == true)
            throw new InvalidOperationException("Back-button interface disconnected (device re-enumerated)");
        if (_touch?.Disconnected == true)
            throw new InvalidOperationException("Touchpad disconnected (device re-enumerated)");
    }

    private void BuildPollList()
    {
        _fds.Clear();
        if (_gamepad is not null) _fds.Add(new Native.PollFd { Fd = _gamepad.Fd, Events = Native.POLLIN });
        if (_back is not null) _fds.Add(new Native.PollFd { Fd = _back.Fd, Events = Native.POLLIN });
        if (_touch is not null) _fds.Add(new Native.PollFd { Fd = _touch.Fd, Events = Native.POLLIN });
        if (_uhid is not null) _fds.Add(new Native.PollFd { Fd = _uhid.Fd, Events = Native.POLLIN });
        if (_imu is not null) _fds.Add(new Native.PollFd { Fd = _imu.Fd, Events = Native.POLLIN });
    }

    private void ProcessGamepad(Native.InputEvent e)
    {
        const ushort EV_KEY = 1;
        const ushort EV_ABS = 3;
        if (e.Type == EV_KEY)
        {
            var pressed = e.Value != 0;
            switch (e.Code)
            {
                case 0x130: _state.A = pressed; break; // BTN_A
                case 0x131: _state.B = pressed; break;
                case 0x133: _state.X = pressed; break;
                case 0x134: _state.Y = pressed; break;
                case 0x136: _state.Lb = pressed; break;
                case 0x137: _state.Rb = pressed; break;
                case 0x13A: _state.Select = pressed; break;
                case 0x13B: _state.Start = pressed; break;
                case 0x13C: _state.Mode = pressed; break;
                case 0x13D: _state.Ls = pressed; break;
                case 0x13E: _state.Rs = pressed; break;
                case 0x220: _state.HatY = pressed ? -1f : 0f; break;
                case 0x221: _state.HatY = pressed ? 1f : 0f; break;
                case 0x222: _state.HatX = pressed ? -1f : 0f; break;
                case 0x223: _state.HatX = pressed ? 1f : 0f; break;
            }
        }
        else if (e.Type == EV_ABS)
        {
            switch (e.Code)
            {
                case 0x00: _state.LsX = NormalizeStick(e.Code, e.Value); break;
                case 0x01: _state.LsY = NormalizeStick(e.Code, e.Value); break;
                case 0x03: _state.RsX = NormalizeStick(e.Code, e.Value); break;
                case 0x04: _state.RsY = NormalizeStick(e.Code, e.Value); break;
                case 0x02: _state.Lt = NormalizeTrigger(e.Code, e.Value); break; // ABS_Z
                case 0x05: _state.Rt = NormalizeTrigger(e.Code, e.Value); break; // ABS_RZ
                case 0x10: _state.HatX = Math.Clamp(e.Value, -1, 1); break;
                case 0x11: _state.HatY = Math.Clamp(e.Value, -1, 1); break;
            }
        }
    }

    /// <summary>
    /// The EC emits repeated down/up events for a held rear button. Keep the
    /// logical button down while events keep arriving, then release after a
    /// short quiet period.
    /// </summary>
    private void UpdateBackButtonLatch()
    {
        var now = Stopwatch.GetTimestamp();
        _state.ExtraL1 = _backLKeyDown ||
            (_backLLastEventTicks != 0 && now - _backLLastEventTicks < BackButtonHoldTicks);
        _state.ExtraR1 = _backRKeyDown ||
            (_backRLastEventTicks != 0 && now - _backRLastEventTicks < BackButtonHoldTicks);
    }

    /// <summary>
    /// Apply the configured L4/R4 gamepad targets on top of the physical pad
    /// state. The EC only supplies stable trigger keys; holding and releasing
    /// the synthesized button is handled here, so it never flickers.
    /// </summary>
    private ControllerState EffectiveState()
    {
        var state = _state.Clone();
        ApplyBackTarget(state, _state.ExtraL1, _winControls.L4Target);
        ApplyBackTarget(state, _state.ExtraR1, _winControls.R4Target);
        return state;
    }

    private static void ApplyBackTarget(ControllerState s, bool pressed, BackButtonTarget target)
    {
        if (!pressed) return;
        switch (target)
        {
            case BackButtonTarget.A: s.A = true; break;
            case BackButtonTarget.B: s.B = true; break;
            case BackButtonTarget.X: s.X = true; break;
            case BackButtonTarget.Y: s.Y = true; break;
            case BackButtonTarget.Lb: s.Lb = true; break;
            case BackButtonTarget.Rb: s.Rb = true; break;
            case BackButtonTarget.Lt: s.Lt = 1f; break;
            case BackButtonTarget.Rt: s.Rt = 1f; break;
            case BackButtonTarget.Ls: s.Ls = true; break;
            case BackButtonTarget.Rs: s.Rs = true; break;
            case BackButtonTarget.Select: s.Select = true; break;
            case BackButtonTarget.Start: s.Start = true; break;
            case BackButtonTarget.Guide: s.Mode = true; break;
            case BackButtonTarget.DpadUp: s.HatY = -1f; break;
            case BackButtonTarget.DpadDown: s.HatY = 1f; break;
            case BackButtonTarget.DpadLeft: s.HatX = -1f; break;
            case BackButtonTarget.DpadRight: s.HatX = 1f; break;
        }
    }

    /// <summary>
    /// Publish the virtual pad's button state for the WinControls diagram.
    /// </summary>
    private void PublishPadInput(ControllerState state)
    {
        var buttons = PadButtons.None;
        if (state.A) buttons |= PadButtons.A;
        if (state.B) buttons |= PadButtons.B;
        if (state.X) buttons |= PadButtons.X;
        if (state.Y) buttons |= PadButtons.Y;
        if (state.Lb) buttons |= PadButtons.Lb;
        if (state.Rb) buttons |= PadButtons.Rb;
        if (state.Lt > 0.5f) buttons |= PadButtons.Lt;
        if (state.Rt > 0.5f) buttons |= PadButtons.Rt;
        if (state.Ls) buttons |= PadButtons.Ls;
        if (state.Rs) buttons |= PadButtons.Rs;
        if (state.Select) buttons |= PadButtons.Select;
        if (state.Start) buttons |= PadButtons.Start;
        if (state.Mode) buttons |= PadButtons.Guide;
        if (state.HatY < -0.5f) buttons |= PadButtons.DpadUp;
        if (state.HatY > 0.5f) buttons |= PadButtons.DpadDown;
        if (state.HatX < -0.5f) buttons |= PadButtons.DpadLeft;
        if (state.HatX > 0.5f) buttons |= PadButtons.DpadRight;

        var leftX = MathF.Round(Math.Clamp(state.LsX, -1f, 1f), 3);
        var leftY = MathF.Round(Math.Clamp(state.LsY, -1f, 1f), 3);
        var rightX = MathF.Round(Math.Clamp(state.RsX, -1f, 1f), 3);
        var rightY = MathF.Round(Math.Clamp(state.RsY, -1f, 1f), 3);

        if (_padInputPublished && buttons == _lastPadButtons &&
            state.ExtraL1 == _lastL4Pressed && state.ExtraR1 == _lastR4Pressed &&
            leftX == _lastLeftX && leftY == _lastLeftY &&
            rightX == _lastRightX && rightY == _lastRightY)
            return;
        _padInputPublished = true;
        _lastPadButtons = buttons;
        _lastL4Pressed = state.ExtraL1;
        _lastR4Pressed = state.ExtraR1;
        _lastLeftX = leftX;
        _lastLeftY = leftY;
        _lastRightX = rightX;
        _lastRightY = rightY;
        _hub.SetPadInput(new PadInputState
        {
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Buttons = buttons,
            L4Pressed = state.ExtraL1,
            R4Pressed = state.ExtraR1,
            LeftStickX = leftX,
            LeftStickY = leftY,
            RightStickX = rightX,
            RightStickY = rightY
        });
    }

    private void ProcessBackButton(Native.InputEvent e)
    {
        if (e.Type != 1) return;
        // Both press and release refresh the latch; the EC pulses rapidly.
        var now = Stopwatch.GetTimestamp();
        switch (e.Code)
        {
            case 99: // KEY_SYSRQ
            case 183: // KEY_F13
            case 184: // KEY_F14
            case 190: // KEY_F20
            case 97: // KEY_RIGHTCTRL (internal trigger)
            case 38: // KEY_L
                _backLLastEventTicks = now;
                _backLKeyDown = e.Value != 0;
                break;
            case 119: // KEY_PAUSE
            case 185: // KEY_F15
            case 191: // KEY_F21
            case 54: // KEY_RIGHTSHIFT (internal trigger)
            case 39: // KEY_R
                _backRLastEventTicks = now;
                _backRKeyDown = e.Value != 0;
                break;
        }
    }

    private void ProcessTouchpad(Native.InputEvent e)
    {
        if (e.Type == 1)
        {
            var pressed = e.Value != 0;
            switch (e.Code)
            {
                case 0x145: // BTN_TOOL_FINGER
                case 0x14A: // BTN_TOUCH
                    _state.TouchActive = pressed;
                    break;
                case 0x110: // BTN_MOUSE
                    _state.TouchpadClick = pressed;
                    break;
                case 0x111: // BTN_RIGHT
                    break;
            }
        }
        else if (e.Type == 3)
        {
            if (e.Code == 0x00) _state.TouchX = NormalizeTouch(0x00, e.Value);
            else if (e.Code == 0x01) _state.TouchY = NormalizeTouch(0x01, e.Value);
        }
    }

    private void ProcessOutputReport(byte[] data)
    {
        if (_gamepad is null) return;
        Ds4.ProcessOutputReport(data, HandleRumble);
    }

    private void ProcessSwitchOutput(byte[] data)
    {
        if (_uhid is null || _switchMac is null) return;
        SwitchPro.ProcessOutputReport(data,
            HandleRumble,
            (command, request) =>
            {
                _uhid.SendInput(SwitchPro.BuildSubcommandReply(
                    command, request, _state, (byte)_sequence++, _switchMac));
            });
    }

    /// <summary>
    /// The EC vibration gain is kept at maximum; the WinControls slider scales
    /// the physical gamepad rumble amplitude in software. This is used for
    /// both game rumble passthrough and slider previews.
    /// </summary>
    private void HandleRumble(ushort strong, ushort weak)
    {
        if (_gamepad is null) return;
        var strength = Math.Clamp(_winControls.VibrationStrength, 0, 100);
        if (strength == 0 || (strong == 0 && weak == 0))
        {
            _gamepad.StopRumble();
            return;
        }
        var scale = strength / 100.0;
        var scaledStrong = (ushort)Math.Clamp((int)Math.Round(strong * scale), 0, ushort.MaxValue);
        var scaledWeak = (ushort)Math.Clamp((int)Math.Round(weak * scale), 0, ushort.MaxValue);
        _gamepad.UploadRumble(scaledStrong, scaledWeak);
    }

    private void ProcessImu()
    {
        if (_imu is null) return;
        var orientationWanted = _hub.HasGyroSubscribers;
        if (!orientationWanted && _orientationInitialized)
        {
            // No preview subscriber: keep only the raw report state and stop
            // quaternion integration until a client asks for the preview again.
            _orientationInitialized = false;
            _lastImuNs = 0;
            _lastGyroPublishTicks = 0;
        }
        while (_imu.Read(out var raw))
        {
            var gx = (float)(-raw.GyroY);
            var gy = (float)(-raw.GyroZ);
            var gz = (float)(-raw.GyroX);
            var mapping = _cfg.GyroAxes;
            _state.GyroX = SelectAxis(mapping.XSource, mapping.XInvert, gx, gy, gz);
            _state.GyroY = SelectAxis(mapping.YSource, mapping.YInvert, gx, gy, gz);
            _state.GyroZ = SelectAxis(mapping.ZSource, mapping.ZInvert, gx, gy, gz);
            _state.AccelX = (float)(-raw.AccelY);
            _state.AccelY = (float)(-raw.AccelZ);
            _state.AccelZ = (float)(-raw.AccelX);
            _state.ImuTimestampNs = raw.TimestampNs;
            if (orientationWanted) UpdateOrientation(raw.TimestampNs);
        }
    }

    private void UpdateOrientation(long timestampNs)
    {
        var dt = _lastImuNs > 0 ? (timestampNs - _lastImuNs) / 1_000_000_000.0 : 1.0 / 400.0;
        _lastImuNs = timestampNs;
        if (dt <= 0 || dt > 0.1) dt = 1.0 / 400.0;
        dt = Math.Clamp(dt, 1.0 / 2000.0, 0.05);

        var omega = new Vector3(_state.GyroX, _state.GyroY, _state.GyroZ);
        var accel = new Vector3(_state.AccelX, _state.AccelY, _state.AccelZ);

        // Establish the initial body -> world rotation from gravity. The world
        // frame uses +Y as up, matching the DualSense/controller convention.
        if (!_orientationInitialized && accel.LengthSquared() > 0.25f)
        {
            _orientation = FromToRotation(accel, Vector3.UnitY);
            _orientationInitialized = true;
            _tiltInvalidSinceNs = 0;
        }

        // Integrate the mapped body rates (rad/s). Right-multiplying applies the
        // delta in the body frame, so every mapped axis drives the preview.
        var rate = omega.Length();
        if (rate > 0.0001f)
        {
            var delta = Quaternion.CreateFromAxisAngle(omega / rate, rate * (float)dt);
            _orientation = Quaternion.Normalize(_orientation * delta);
        }

        // Gravity correction removes drift without touching yaw: the correction
        // axis is horizontal. Recover from a rare 180-degree up-vector ambiguity
        // by re-seeding the tilt if the disagreement persists.
        if (accel.LengthSquared() > 0.25f)
        {
            var measuredUp = Vector3.Normalize(accel);
            var predictedUp = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(_orientation));
            var alignment = Vector3.Dot(predictedUp, measuredUp);
            if (alignment < -0.5f)
            {
                if (_tiltInvalidSinceNs == 0) _tiltInvalidSinceNs = timestampNs;
                else if ((timestampNs - _tiltInvalidSinceNs) / 1_000_000_000.0 > 0.3)
                {
                    Logger.Debug($"Gyro preview: re-seeding tilt (alignment {alignment:F2})");
                    _orientation = FromToRotation(measuredUp, Vector3.UnitY);
                    _tiltInvalidSinceNs = 0;
                }
            }
            else
            {
                _tiltInvalidSinceNs = 0;
                var error = Vector3.Cross(predictedUp, measuredUp);
                var errorLength = error.Length();
                if (errorLength > 1e-5f)
                {
                    const float gain = 2.5f;
                    var angle = MathF.Min(errorLength * gain * (float)dt, 0.35f);
                    // Body-frame correction: right-multiplying by the inverse
                    // rotation moves the predicted up toward the measured up.
                    var correction = Quaternion.CreateFromAxisAngle(error / errorLength, -angle);
                    _orientation = Quaternion.Normalize(_orientation * correction);
                }
            }
        }

        var now = Stopwatch.GetTimestamp();
        if (now - _lastGyroPublishTicks < Stopwatch.Frequency / 60) return;
        _lastGyroPublishTicks = now;

        var q = _orientation;
        // System.Numerics uses Y-up with CreateFromYawPitchRoll(yaw, pitch, roll).
        var roll = Math.Atan2(2 * (q.X * q.Y + q.W * q.Z), 1 - 2 * (q.X * q.X + q.Z * q.Z)) * 180 / Math.PI;
        var sinPitch = Math.Clamp(2 * (q.W * q.X - q.Y * q.Z), -1, 1);
        var pitch = Math.Asin(sinPitch) * 180 / Math.PI;
        var yaw = Math.Atan2(2 * (q.X * q.Z + q.W * q.Y), 1 - 2 * (q.X * q.X + q.Y * q.Y)) * 180 / Math.PI;
        _gyro.Set(new GyroPreview
        {
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            W = q.W,
            X = q.X,
            Y = q.Y,
            Z = q.Z,
            RollDeg = roll,
            PitchDeg = pitch,
            YawDeg = yaw,
            GyroX = _state.GyroX * 180 / Math.PI,
            GyroY = _state.GyroY * 180 / Math.PI,
            GyroZ = _state.GyroZ * 180 / Math.PI,
            AccelX = _state.AccelX,
            AccelY = _state.AccelY,
            AccelZ = _state.AccelZ
        });
    }

    private static float SelectAxis(int source, bool invert, float x, float y, float z)
    {
        var value = source switch
        {
            1 => y,
            2 => z,
            _ => x
        };
        return invert ? -value : value;
    }

    private static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (dot > 0.99999f) return Quaternion.Identity;
        if (dot < -0.99999f)
        {
            var axis = Vector3.Normalize(Vector3.Cross(from,
                MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY));
            return Quaternion.CreateFromAxisAngle(axis, MathF.PI);
        }
        var normal = Vector3.Normalize(Vector3.Cross(from, to));
        return Quaternion.CreateFromAxisAngle(normal, MathF.Acos(dot));
    }

    private float NormalizeStick(int code, int value)
    {
        if (_gamepad is null) return 0;
        var info = _gamepad.GetAbsInfo(code);
        if (info is null) return 0;
        var min = info.Value.Minimum;
        var max = info.Value.Maximum;
        var center = (min + max) / 2.0;
        var scale = value >= center ? Math.Max(1, max - center) : Math.Max(1, center - min);
        var v = (float)((value - center) / scale);
        var dz = _cfg.StickDeadzonePercent / 100f;
        if (Math.Abs(v) < dz) return 0;
        v = Math.Sign(v) * (Math.Abs(v) - dz) / (1 - dz);
        return Math.Clamp(v, -1f, 1f);
    }

    private float NormalizeTrigger(int code, int value)
    {
        if (_gamepad is null) return 0;
        var info = _gamepad.GetAbsInfo(code);
        if (info is null) return 0;
        var min = info.Value.Minimum;
        var max = info.Value.Maximum;
        if (max <= min) return 0;
        return Math.Clamp((value - min) / (float)(max - min), 0, 1);
    }

    private float NormalizeTouch(int code, int value)
    {
        if (_touch is null) return 0;
        var info = _touch.GetAbsInfo(code);
        if (info is null) return 0;
        var min = info.Value.Minimum;
        var max = info.Value.Maximum;
        if (max <= min) return 0;
        return Math.Clamp((value - min) / (float)(max - min), 0, 1);
    }

    internal static string? FindGamepad()
    {
        foreach (var d in Sysfs.InputDevices())
            if (d.Vendor == 0x045E && d.Product == 0x028E) return d.Event;
        return null;
    }

    private void OpenBackButtons()
    {
        var path = FindBackButtons();
        if (path is null) return;

        var grab = ShouldGrabBackButtons(_winControls);
        _back = EvdevDevice.Open(path, grab);
        if (_back is null) return;
        Logger.Info($"Controller: back buttons {path}{(grab ? " (grabbed)" : "")}");
        if (grab && !_back.IsGrabbed)
            Logger.Warn("Controller: could not grab back-button interface; trigger keys may leak.");
    }

    internal static bool ShouldGrabBackButtons(WinControlsConfig wc)
    {
        // RightCtrl/RightShift are internal trigger keys and must not reach
        // the desktop. If WinControls custom keyboard mappings are enabled,
        // keep event5 available to the system instead.
        if (wc.MouseMode != MouseMode.Unchanged || wc.Triggers != TriggerMode.Unchanged)
            return false;
        return IsGamepadTarget(wc.L4Target) || IsGamepadTarget(wc.R4Target);
    }

    private static bool IsGamepadTarget(BackButtonTarget target) =>
        target is not (BackButtonTarget.Unchanged or
                       BackButtonTarget.Independent or
                       BackButtonTarget.SystemKeys);

    internal static string? FindBackButtons()
    {
        foreach (var d in Sysfs.InputDevices())
        {
            if (d.Vendor != 0x2F24 || d.Product != 0x0135) continue;
            if (Sysfs.InputHasKey(d.Event, 99) || Sysfs.InputHasKey(d.Event, 119) ||
                Sysfs.InputHasKey(d.Event, 190) || Sysfs.InputHasKey(d.Event, 191) ||
                Sysfs.InputHasKey(d.Event, 54) || Sysfs.InputHasKey(d.Event, 97))
                return d.Event;
        }
        return null;
    }

    private static string? FindTouchpad()
    {
        foreach (var d in Sysfs.InputDevices())
        {
            if (d.Vendor != 0x0911 || d.Product != 0x5288) continue;
            var dev = EvdevDevice.Open(d.Event);
            if (dev is null) continue;
            var ok = dev.GetAbsInfo(0x00) is not null && dev.GetAbsInfo(0x01) is not null;
            dev.Dispose();
            if (ok) return d.Event;
        }
        return null;
    }

    private static string ReadMachineId()
    {
        try
        {
            var id = File.ReadAllText("/etc/machine-id").Trim();
            return "gpdcc-" + (id.Length > 12 ? id[..12] : id);
        }
        catch { return "gpdcc-000000000000"; }
    }

    private static string ReadMacAddress()
    {
        var id = ReadMachineId();
        uint hash = 2166136261;
        foreach (var c in id)
        {
            hash ^= c;
            hash *= 16777619;
        }
        // Locally administered, unicast MAC for the Bluetooth HID identity.
        Span<byte> mac = stackalloc byte[6];
        mac[0] = 0x02;
        mac[1] = (byte)(hash >> 24);
        mac[2] = (byte)(hash >> 16);
        mac[3] = (byte)(hash >> 8);
        mac[4] = (byte)hash;
        mac[5] = (byte)(hash >> 4);
        return $"{mac[0]:x2}:{mac[1]:x2}:{mac[2]:x2}:{mac[3]:x2}:{mac[4]:x2}:{mac[5]:x2}";
    }

    private void SetStatus(ControllerStatus status) => _hub.SetController(status);

    public void Dispose()
    {
        if (_padInputPublished)
        {
            _padInputPublished = false;
            _lastPadButtons = PadButtons.None;
            _lastL4Pressed = false;
            _lastR4Pressed = false;
            _lastLeftX = _lastLeftY = _lastRightX = _lastRightY = 0;
            _backLKeyDown = false;
            _backRKeyDown = false;
            _hub.SetPadInput(new PadInputState());
        }
        try { _uhid?.Dispose(); } catch { }
        try { _imu?.Dispose(); } catch { }
        try { _touch?.Dispose(); } catch { }
        try { _back?.Dispose(); } catch { }
        try { _gamepad?.Dispose(); } catch { }
        _gyro.Set(null);
        _uhid = null;
        _imu = null;
        _touch = null;
        _back = null;
        _gamepad = null;
        _switchMac = null;
        PhysicalPadHider.Restore();
    }
}
