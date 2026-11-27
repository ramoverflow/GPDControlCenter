using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class BrightnessService
{
    private readonly StateHub _hub;
    private readonly object _gate = new();
    private string? _dir;
    private int _max;

    public BrightnessService(StateHub hub)
    {
        _hub = hub;
        Discover();
        Refresh();
    }

    private void Discover()
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories("/sys/class/backlight", "*"))
            {
                var max = Sysfs.ReadInt(Path.Combine(d, "max_brightness"));
                var cur = Sysfs.ReadInt(Path.Combine(d, "brightness"));
                if (max is > 0 && cur is not null)
                {
                    _dir = d;
                    _max = max.Value;
                    if (Path.GetFileName(d).Contains("amdgpu", StringComparison.OrdinalIgnoreCase)) break;
                }
            }
        }
        catch { }
        if (_dir is not null) Logger.Info($"Backlight: {_dir} (max {_max})");
        else Logger.Warn("No controllable backlight found.");
    }

    public BrightnessState Refresh()
    {
        lock (_gate)
        {
            if (_dir is null)
            {
                var s = new BrightnessState { Available = false, LastError = "No backlight device" };
                _hub.SetBrightness(s);
                return s;
            }

            var raw = Sysfs.ReadInt(Path.Combine(_dir, "brightness"))
                      ?? Sysfs.ReadInt(Path.Combine(_dir, "actual_brightness")) ?? 0;
            var percent = _max > 0 ? (int)Math.Round(raw * 100.0 / _max) : 0;
            var state = new BrightnessState
            {
                Available = true,
                Percent = Math.Clamp(percent, 0, 100),
                Raw = raw,
                Max = _max
            };
            _hub.SetBrightness(state);
            return state;
        }
    }

    public BrightnessState SetPercent(int percent)
    {
        lock (_gate)
        {
            if (_dir is null)
            {
                var s = new BrightnessState { Available = false, LastError = "No backlight device" };
                _hub.SetBrightness(s);
                return s;
            }

            percent = Math.Clamp(percent, 0, 100);
            var raw = (int)Math.Round(_max * percent / 100.0);
            if (!Sysfs.Write(Path.Combine(_dir, "brightness"), raw.ToString()))
            {
                var s = new BrightnessState { Available = true, Percent = percent, Raw = raw, Max = _max, LastError = "Write failed" };
                _hub.SetBrightness(s);
                return s;
            }
            return Refresh();
        }
    }
}
