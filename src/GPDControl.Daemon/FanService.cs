using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class FanService
{
    private readonly StateHub _hub;
    private readonly ConfigStore _config;
    private readonly CancellationToken _ct;
    private readonly object _gate = new();

    private string? _hw;
    private string? _pwm;
    private string? _enable;
    private string? _rpm;
    private string? _edge;
    private string? _tctl;

    private FanMode _lastMode = (FanMode)(-1);
    private double _current;
    private double _velocity;
    private int _lastWritten = -1;

    public FanService(StateHub hub, ConfigStore config, CancellationToken ct)
    {
        _hub = hub;
        _config = config;
        _ct = ct;
    }

    public void Run()
    {
        Discover();
        if (_hw is null)
        {
            SetState(new FanState { Available = false, Status = "unavailable", LastError = "gpdfan hwmon not found" });
            Logger.Warn("Fan service: gpdfan hwmon not found.");
            return;
        }

        Logger.Info($"Fan service started: {_hw}");
        SetAuto();
        while (!_ct.IsCancellationRequested)
        {
            try
            {
                var cfg = _config.Snapshot().Fan;
                // Firmware auto needs no software loop except while a UI is
                // watching fan telemetry. Manual/Full curves always keep
                // running, including after the window is hidden.
                if (_hub.HasMonitoringSubscribers || cfg.Mode != FanMode.Auto || _lastMode != FanMode.Auto)
                    Tick();
            }
            catch (Exception ex) { Logger.Debug($"Fan tick failed: {ex.Message}"); }
            _ct.WaitHandle.WaitOne(200);
        }
        SetAuto();
        Logger.Info("Fan service stopped, fan restored to auto.");
    }

    private void Discover()
    {
        _hw = Sysfs.FindHwmon("gpdfan");
        if (_hw is null) return;
        _pwm = Path.Combine(_hw, "pwm1");
        _enable = Path.Combine(_hw, "pwm1_enable");
        _rpm = Path.Combine(_hw, "fan1_input");
        var amd = Sysfs.FindHwmon("amdgpu");
        if (amd is not null) _edge = Path.Combine(amd, "temp1_input");
        var k10 = Sysfs.FindHwmon("k10temp");
        if (k10 is not null) _tctl = Path.Combine(k10, "temp1_input");
    }

    private void Tick()
    {
        if (_hw is null || _pwm is null || _enable is null) return;
        var cfg = _config.Snapshot().Fan;

        if (cfg.Mode != _lastMode)
        {
            _lastMode = cfg.Mode;
            if (cfg.Mode == FanMode.Auto) SetAuto();
            else SetManual();
            _current = -1;
            _velocity = 0;
            _lastWritten = -1;
        }

        var edge = _edge is not null ? Sysfs.ReadDouble(_edge) : null;
        var tctl = _tctl is not null ? Sysfs.ReadDouble(_tctl) : null;
        if (edge is not null) edge /= 1000.0;
        if (tctl is not null) tctl /= 1000.0;

        var temp = cfg.Sensor == FanSensor.Tctl ? tctl : edge;
        var state = new FanState
        {
            Available = true,
            Mode = cfg.Mode,
            Sensor = cfg.Sensor,
            EdgeTempC = edge,
            TctlTempC = tctl,
            SensorTempC = temp,
            Rpm = _rpm is not null ? Sysfs.ReadInt(_rpm) : null,
            Pwm = Sysfs.ReadInt(_pwm),
            Status = cfg.Mode == FanMode.Auto ? "auto" : "manual"
        };

        if (cfg.Mode == FanMode.Auto)
        {
            SetState(state);
            return;
        }

        var target = cfg.Mode == FanMode.Full ? 1.0 : MapCurve(cfg.Curve, temp ?? 50);
        if (tctl is >= 95) target = 1.0;
        else if (tctl is >= 88) target = Math.Max(target, 0.85);

        target = Math.Clamp(target, 0, 1);
        if (_current < 0)
        {
            _current = target;
            _velocity = 0;
        }
        else
        {
            const double dt = 0.2;
            var desiredVel = Math.Clamp((target - _current) * 3.0, -0.30, 0.30);
            var dv = Math.Clamp(desiredVel - _velocity, -0.80 * dt, 0.80 * dt);
            _velocity += dv;
            _current = Math.Clamp(_current + _velocity * dt, 0, 1);
            if (Math.Abs(target - _current) < 0.006 && Math.Abs(_velocity) < 0.01)
            {
                _current = target;
                _velocity = 0;
            }
        }

        var pwm = (int)Math.Round(_current * 255);
        pwm = Math.Clamp(pwm, 0, 255);
        if (Math.Abs(pwm - _lastWritten) >= 1)
        {
            if (Sysfs.Write(_pwm, pwm.ToString()))
                _lastWritten = pwm;
        }

        state.CurrentPercent = _current * 100;
        state.TargetPercent = target * 100;
        state.Pwm = pwm;
        SetState(state);
    }

    private static double MapCurve(List<FanPoint> curve, double temp)
    {
        if (curve.Count == 0) return 0.5;
        if (temp <= curve[0].TempC) return curve[0].Percent / 100.0;
        for (var i = 1; i < curve.Count; i++)
        {
            var a = curve[i - 1];
            var b = curve[i];
            if (temp <= b.TempC)
            {
                var span = b.TempC - a.TempC;
                if (span <= 0) return b.Percent / 100.0;
                var f = (temp - a.TempC) / span;
                return (a.Percent + (b.Percent - a.Percent) * f) / 100.0;
            }
        }
        return curve[^1].Percent / 100.0;
    }

    private void SetAuto()
    {
        if (_enable is not null) Sysfs.Write(_enable, "2");
        _lastWritten = -1;
    }

    private void SetManual()
    {
        if (_enable is not null) Sysfs.Write(_enable, "1");
        _lastWritten = -1;
    }

    private void SetState(FanState s)
    {
        lock (_gate) _hub.SetFan(s);
    }

    public static void ResetToAuto()
    {
        var hw = Sysfs.FindHwmon("gpdfan");
        if (hw is null) return;
        Sysfs.Write(Path.Combine(hw, "pwm1_enable"), "2");
        Logger.Info("Fan reset to auto.");
    }
}
