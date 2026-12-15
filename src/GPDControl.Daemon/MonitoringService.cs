using System.Globalization;
using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class MonitoringService
{
    private readonly StateHub _hub;
    private readonly CancellationToken _ct;
    private long _lastCpuTotal = -1;
    private long _lastCpuIdle = -1;
    private long _lastEnergy = -1;
    private long _lastEnergyTs = -1;
    private long _lastRaplMax = -1;
    private readonly object _gate = new();

    public MonitoringService(StateHub hub, CancellationToken ct)
    {
        _hub = hub;
        _ct = ct;
    }

    public void Run()
    {
        Logger.Info("Monitoring service started.");
        while (!_ct.IsCancellationRequested)
        {
            if (_hub.HasMonitoringSubscribers)
            {
                try
                {
                    var m = Sample();
                    _hub.SetMetrics(m);
                }
                catch (Exception ex)
                {
                    Logger.Debug($"Monitoring sample failed: {ex.Message}");
                }
            }
            else
            {
                // No UI is connected; skip all sysfs sampling and reset the
                // rate baselines so the first sample after reconnect is fresh.
                _lastCpuTotal = -1;
                _lastCpuIdle = -1;
                _lastEnergy = -1;
                _lastEnergyTs = -1;
                _lastRaplMax = -1;
            }
            _ct.WaitHandle.WaitOne(1000);
        }
    }

    private Metrics Sample()
    {
        var m = new Metrics { TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };

        ReadCpu(m);
        ReadGpu(m);
        ReadBattery(m);
        ReadMemory(m);

        var fanHw = Sysfs.FindHwmon("gpdfan");
        if (fanHw is not null)
        {
            m.FanRpm = Sysfs.ReadInt(Path.Combine(fanHw, "fan1_input"));
            m.FanPwm = Sysfs.ReadInt(Path.Combine(fanHw, "pwm1"));
        }

        return m;
    }

    private void ReadCpu(Metrics m)
    {
        var stat = Sysfs.ReadTextFile("/proc/stat");
        if (stat is not null)
        {
            var line = stat.Split('\n').FirstOrDefault(x => x.StartsWith("cpu ", StringComparison.Ordinal));
            if (line is not null)
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 8)
                {
                    long total = 0;
                    for (var i = 1; i < p.Length && i <= 8; i++)
                        if (long.TryParse(p[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) total += v;
                    long idle = 0;
                    long.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out idle);
                    long.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var iowait);
                    idle += iowait;
                    if (_lastCpuTotal >= 0 && total > _lastCpuTotal)
                    {
                        var dt = total - _lastCpuTotal;
                        var di = idle - _lastCpuIdle;
                        if (dt > 0) m.CpuUsagePercent = Math.Clamp((dt - di) * 100.0 / dt, 0, 100);
                    }
                    _lastCpuTotal = total;
                    _lastCpuIdle = idle;
                }
            }
        }

        var k10 = Sysfs.FindHwmon("k10temp");
        if (k10 is not null)
            m.CpuTempC = Sysfs.ReadDouble(Path.Combine(k10, "temp1_input")) is { } t ? t / 1000.0 : null;

        var freqs = new List<double>();
        try
        {
            foreach (var d in Directory.EnumerateDirectories("/sys/devices/system/cpu"))
            {
                var n = Path.GetFileName(d);
                if (n.Length <= 3 || !n.StartsWith("cpu", StringComparison.Ordinal) || !int.TryParse(n[3..], out _)) continue;
                var f = Sysfs.ReadDouble(Path.Combine(d, "cpufreq", "scaling_cur_freq"));
                if (f is > 0) freqs.Add(f.Value / 1000.0);
            }
        }
        catch { }
        if (freqs.Count > 0) m.CpuFreqMhz = freqs.Average();

        var energy = Sysfs.ReadLong("/sys/class/powercap/intel-rapl:0/energy_uj");
        var maxRange = Sysfs.ReadLong("/sys/class/powercap/intel-rapl:0/max_energy_range_uj");
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (energy is not null)
        {
            if (_lastEnergy >= 0 && _lastEnergyTs >= 0 && now > _lastEnergyTs)
            {
                var delta = energy.Value - _lastEnergy;
                if (delta < 0 && maxRange is > 0) delta += maxRange.Value;
                if (delta >= 0)
                    m.CpuPowerW = delta / 1_000_000.0 / ((now - _lastEnergyTs) / 1000.0);
            }
            _lastEnergy = energy.Value;
            _lastEnergyTs = now;
            _lastRaplMax = maxRange ?? -1;
        }
    }

    private void ReadGpu(Metrics m)
    {
        string? drm = null;
        try
        {
            foreach (var d in Directory.EnumerateDirectories("/sys/class/drm"))
            {
                var n = Path.GetFileName(d);
                if (n.Length <= 4 || !n.StartsWith("card", StringComparison.Ordinal) || !int.TryParse(n[4..], out _)) continue;
                if (File.Exists(Path.Combine(d, "device", "gpu_busy_percent")))
                {
                    drm = Path.Combine(d, "device");
                    break;
                }
            }
        }
        catch { }

        if (drm is not null)
        {
            m.GpuUsagePercent = Sysfs.ReadDouble(Path.Combine(drm, "gpu_busy_percent"));
            var used = Sysfs.ReadDouble(Path.Combine(drm, "mem_info_vram_used"));
            var total = Sysfs.ReadDouble(Path.Combine(drm, "mem_info_vram_total"));
            if (used is not null) m.VramUsedGb = used.Value / 1024.0 / 1024.0 / 1024.0;
            if (total is not null) m.VramTotalGb = total.Value / 1024.0 / 1024.0 / 1024.0;
        }

        var amd = Sysfs.FindHwmon("amdgpu");
        if (amd is not null)
        {
            m.GpuTempC = Sysfs.ReadDouble(Path.Combine(amd, "temp1_input")) is { } t ? t / 1000.0 : null;
            m.GpuPowerW = Sysfs.ReadDouble(Path.Combine(amd, "power1_average")) is { } p ? p / 1_000_000.0 : null;
            m.GpuFreqMhz = Sysfs.ReadDouble(Path.Combine(amd, "freq1_input")) is { } f ? f / 1_000_000.0 : null;
        }
        if (m.GpuFreqMhz is null && drm is not null)
        {
            var sclk = Sysfs.ReadTextFile(Path.Combine(drm, "pp_dpm_sclk"));
            if (sclk is not null)
            {
                foreach (var line in sclk.Split('\n'))
                {
                    if (line.Contains('*'))
                    {
                        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2 && double.TryParse(parts[1].Replace("Mhz", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz))
                            m.GpuFreqMhz = mhz;
                        break;
                    }
                }
            }
        }
    }

    private void ReadBattery(Metrics m)
    {
        string? bat = null;
        string? ac = null;
        try
        {
            var batteries = new List<string>();
            foreach (var d in Directory.EnumerateDirectories("/sys/class/power_supply"))
            {
                var type = Sysfs.Read(Path.Combine(d, "type"));
                if (type == "Battery") batteries.Add(d);
                if (type == "Mains" && ac is null) ac = d;
            }
            bat = batteries.FirstOrDefault(x => Path.GetFileName(x).StartsWith("BAT", StringComparison.Ordinal))
                  ?? batteries.FirstOrDefault(x => Sysfs.Read(Path.Combine(x, "scope")) == "System")
                  ?? batteries.FirstOrDefault();
        }
        catch { }

        if (bat is not null)
        {
            m.BatteryPercent = Sysfs.ReadDouble(Path.Combine(bat, "capacity"));
            m.BatteryStatus = Sysfs.Read(Path.Combine(bat, "status"));
            var p = Sysfs.ReadDouble(Path.Combine(bat, "power_now"));
            if (p is not null) m.BatteryPowerW = p.Value / 1_000_000.0;
            else
            {
                var current = Sysfs.ReadDouble(Path.Combine(bat, "current_now"));
                var voltage = Sysfs.ReadDouble(Path.Combine(bat, "voltage_now"));
                if (current is not null && voltage is not null) m.BatteryPowerW = current.Value / 1_000_000.0 * voltage.Value / 1_000_000.0;
            }
        }

        if (ac is not null) m.AcOnline = Sysfs.Read(Path.Combine(ac, "online")) == "1";
    }

    private void ReadMemory(Metrics m)
    {
        var mem = Sysfs.ReadTextFile("/proc/meminfo");
        if (mem is null) return;
        long? total = null, available = null;
        foreach (var line in mem.Split('\n'))
        {
            if (line.StartsWith("MemTotal:", StringComparison.Ordinal)) total = ParseKb(line);
            else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal)) available = ParseKb(line);
        }
        if (total is not null) m.MemoryTotalGb = total.Value / 1024.0 / 1024.0;
        if (total is not null && available is not null) m.MemoryUsedGb = (total.Value - available.Value) / 1024.0 / 1024.0;
    }

    private static long? ParseKb(string line)
    {
        var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return p.Length >= 2 && long.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
