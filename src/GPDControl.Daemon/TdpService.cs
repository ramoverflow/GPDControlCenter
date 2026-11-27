using System.Diagnostics;
using System.Globalization;
using System.Text;
using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class AcpiAlib
{
    public bool Available { get; private set; }

    public bool Initialize()
    {
        Available = CanWrite();
        if (!Available)
        {
            Logger.Info("acpi_call is not writable, trying modprobe acpi_call.");
            try
            {
                using var p = Process.Start(new ProcessStartInfo("/usr/sbin/modprobe", "acpi_call")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                });
                p?.WaitForExit(3000);
            }
            catch (Exception ex)
            {
                Logger.Warn($"modprobe acpi_call failed: {ex.Message}");
            }
            Thread.Sleep(400);
            Available = CanWrite();
        }
        if (Available) Logger.Info("acpi_call is available.");
        else Logger.Warn("acpi_call is not available; TDP controls will be disabled.");
        return Available;
    }

    private static bool CanWrite()
    {
        try
        {
            using var f = new FileStream("/proc/acpi/call", FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            return f.CanWrite;
        }
        catch { return false; }
    }

    public bool Apply(TdpConfig cfg)
    {
        if (!Available) return false;
        cfg.TdpWatts = Math.Clamp(cfg.TdpWatts, 4, cfg.Unlocked ? 32 : 28);
        var tdp = cfg.TdpWatts;
        var maxFast = cfg.Unlocked ? 37 : 32;
        var fast = cfg.Boost ? Math.Clamp((int)Math.Round(tdp * 32.0 / 28.0), tdp, maxFast) : tdp;
        var slow = cfg.Boost ? Math.Min(tdp + 2, fast) : tdp;

        var values = new (byte Cmd, uint Value, int Scale)[]
        {
            (0x05, (uint)(tdp * 1000), 1), // stapm_limit
            (0x2E, (uint)(tdp * 1000), 1), // skin_limit
            (0x07, (uint)(slow * 1000), 1), // slow_limit
            (0x06, (uint)(fast * 1000), 1), // fast_limit
            (0x08, 10, 1), // slow_time seconds
            (0x01, 100, 1), // stapm_time seconds
            (0x03, (uint)Math.Clamp(cfg.TempTargetC, 60, 100), 1), // temp_target
        };

        var data = new List<byte>(2 + values.Length * 5);
        var length = 2 + values.Length * 5;
        data.Add((byte)(length & 0xFF));
        data.Add((byte)(length >> 8));
        foreach (var (cmd, value, _) in values)
        {
            data.Add(cmd);
            data.Add((byte)(value & 0xFF));
            data.Add((byte)((value >> 8) & 0xFF));
            data.Add((byte)((value >> 16) & 0xFF));
            data.Add((byte)((value >> 24) & 0xFF));
        }

        var cmdText = "\\_SB.ALIB 0x0c b" + Convert.ToHexString(data.ToArray()).ToLowerInvariant();
        try
        {
            using var f = new FileStream("/proc/acpi/call", FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            var bytes = Encoding.ASCII.GetBytes(cmdText);
            f.Write(bytes);
            Logger.Info($"TDP applied: {tdp}W (fast {fast}W, slow {slow}W, temp {cfg.TempTargetC}C)");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"ALIB call failed: {ex.Message}");
            return false;
        }
    }
}

public sealed class TdpService
{
    private readonly StateHub _hub;
    private readonly ConfigStore _config;
    private readonly AcpiAlib _alib = new();
    private readonly CancellationToken _ct;
    private readonly object _gate = new();
    private TdpState _state = new();
    private int? _lastAc;
    private int? _pendingAc;
    private DateTimeOffset _lastLoop = DateTimeOffset.UtcNow;

    public TdpService(StateHub hub, ConfigStore config, CancellationToken ct)
    {
        _hub = hub;
        _config = config;
        _ct = ct;
    }

    public void Run()
    {
        var available = _alib.Initialize();
        lock (_gate)
        {
            _state = new TdpState
            {
                AcpiCallAvailable = available,
                Status = available ? "starting" : "unavailable",
                LastError = available ? null : "acpi_call is not available"
            };
            _hub.SetTdp(_state);
        }

        if (!available)
        {
            Logger.Warn("TDP service running without acpi_call; controls are unavailable.");
            return;
        }

        _lastAc = ReadAc();
        _lastLoop = DateTimeOffset.UtcNow;
        _ct.WaitHandle.WaitOne(6000);
        if (_ct.IsCancellationRequested) return;
        Apply(_config.Snapshot().Tdp);

        while (!_ct.IsCancellationRequested)
        {
            var ac = ReadAc();
            var now = DateTimeOffset.UtcNow;
            var elapsed = now - _lastLoop;
            _lastLoop = now;
            var changed = false;

            // A wall-clock gap means the machine was suspended (some GPD firmware
            // also produces a noisy wakeup_count, so that counter is not used).
            if (elapsed > TimeSpan.FromSeconds(8)) changed = true;

            // Require two identical AC readings before acting.
            if (ac is not null && _lastAc is not null && ac != _lastAc)
            {
                if (_pendingAc == ac) { _lastAc = ac; _pendingAc = null; changed = true; }
                else _pendingAc = ac;
            }
            else _pendingAc = null;

            if (changed)
            {
                Logger.Info($"AC change or resume detected (ac={ac}, gap={elapsed.TotalSeconds:0.0}s); reapplying TDP.");
                _ct.WaitHandle.WaitOne(4000);
                if (_ct.IsCancellationRequested) break;
                Apply(_config.Snapshot().Tdp);
            }

            _ct.WaitHandle.WaitOne(2000);
        }
    }

    public TdpState Apply(TdpConfig cfg)
    {
        lock (_gate)
        {
            var ok = _alib.Apply(cfg);
            _state = new TdpState
            {
                AppliedWatts = cfg.TdpWatts,
                Boost = cfg.Boost,
                TempTargetC = cfg.TempTargetC,
                AcpiCallAvailable = _alib.Available,
                Status = ok ? "applied" : "error",
                LastError = ok ? null : "ALIB call failed",
                LastApplyMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            _hub.SetTdp(_state);
            return _state;
        }
    }

    private static int? ReadAc()
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories("/sys/class/power_supply", "*"))
            {
                if (Sysfs.Read(Path.Combine(d, "type")) != "Mains") continue;
                var v = Sysfs.ReadInt(Path.Combine(d, "online"));
                if (v is not null) return v;
            }
        }
        catch { }
        return null;
    }


}
