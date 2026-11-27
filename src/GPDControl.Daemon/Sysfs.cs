using System.Globalization;
using System.Text;

namespace GPDControl.Daemon;

public static class Sysfs
{
    public static string? Read(string path)
    {
        try { return File.ReadAllText(path).Trim(); }
        catch { return null; }
    }

    public static bool Write(string path, string value)
    {
        try { File.WriteAllText(path, value); return true; }
        catch { return false; }
    }

    public static double? ReadDouble(string path)
    {
        var s = Read(path);
        if (s is null) return null;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static int? ReadInt(string path)
    {
        var s = Read(path);
        if (s is null) return null;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static long? ReadLong(string path)
    {
        var s = Read(path);
        if (s is null) return null;
        return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static IEnumerable<string> Hwmons()
    {
        try { return Directory.EnumerateDirectories("/sys/class/hwmon", "hwmon*"); }
        catch { return []; }
    }

    public static string? FindHwmon(string name)
    {
        foreach (var d in Hwmons())
        {
            if (Read(Path.Combine(d, "name")) == name) return d;
        }
        return null;
    }

    public static string? FindIio(string contains)
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories("/sys/bus/iio/devices", "iio:device*"))
            {
                var n = Read(Path.Combine(d, "name"));
                if (n is not null && n.Contains(contains, StringComparison.OrdinalIgnoreCase)) return d;
            }
        }
        catch { }
        return null;
    }

    public static string? FindHidraw(ushort vid, ushort pid, string? physSuffix = null)
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories("/sys/class/hidraw", "hidraw*"))
            {
                var uevent = Read(Path.Combine(d, "device", "uevent"));
                if (uevent is null) continue;
                var idLine = uevent.Split('\n').FirstOrDefault(x => x.StartsWith("HID_ID=", StringComparison.Ordinal));
                if (idLine is null) continue;
                var parts = idLine[7..].Split(':');
                if (parts.Length != 3) continue;
                if (!ushort.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) continue;
                if (!ushort.TryParse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var p)) continue;
                if (v != vid || p != pid) continue;
                if (physSuffix is not null)
                {
                    var phys = uevent.Split('\n').FirstOrDefault(x => x.StartsWith("HID_PHYS=", StringComparison.Ordinal));
                    if (phys is null || !phys.EndsWith(physSuffix, StringComparison.Ordinal)) continue;
                }
                return "/dev/" + Path.GetFileName(d);
            }
        }
        catch { }
        return null;
    }

    public static IEnumerable<(string Event, string Name, ushort Vendor, ushort Product)> InputDevices()
    {
        string[] events;
        try { events = Directory.GetFiles("/dev/input", "event*"); }
        catch { yield break; }

        foreach (var ev in events.OrderBy(x => x, StringComparer.Ordinal))
        {
            var baseDir = "/sys/class/input/" + Path.GetFileName(ev) + "/device";
            var name = Read(Path.Combine(baseDir, "name")) ?? "";
            ushort v = 0, p = 0;
            var vs = Read(Path.Combine(baseDir, "id", "vendor"));
            var ps = Read(Path.Combine(baseDir, "id", "product"));
            if (vs is not null) ushort.TryParse(vs, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
            if (ps is not null) ushort.TryParse(ps, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out p);
            yield return (ev, name, v, p);
        }
    }

    public static string? ReadInputCapability(string eventPath, string capability)
    {
        var fn = "/sys/class/input/" + Path.GetFileName(eventPath) + "/device/capabilities/" + capability;
        return Read(fn);
    }

    public static bool InputHasKey(string eventPath, int keyCode)
    {
        var hex = ReadInputCapability(eventPath, "key");
        if (hex is null) return false;
        var words = hex.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var w = keyCode / 64;
        if (w >= words.Length) return false;
        if (!ulong.TryParse(words[w], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits)) return false;
        return ((bits >> (keyCode % 64)) & 1) != 0;
    }

    public static string? ReadTextFile(string path)
    {
        try { return File.ReadAllText(path); }
        catch { return null; }
    }

    public static string? ReadFirstLine(string path)
    {
        var s = ReadTextFile(path);
        return s?.Split('\n').FirstOrDefault()?.Trim();
    }

    public static string Kernel => ReadFirstLine("/proc/sys/kernel/osrelease") ?? "unknown";

    public static string OsPretty
    {
        get
        {
            var s = ReadTextFile("/etc/os-release");
            if (s is null) return "Linux";
            foreach (var line in s.Split('\n'))
                if (line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
                    return line[12..].Trim('"');
            return "Linux";
        }
    }
}

public static class Logger
{
    private static readonly object Gate = new();
    private static readonly Queue<GPDControl.Protocol.LogEntry> Ring = new();
    private const int MaxEntries = 1000;

    public static string Level { get; set; } = "info";

    public static void Info(string msg) => Write("info", msg);
    public static void Warn(string msg) => Write("warn", msg);
    public static void Error(string msg) => Write("error", msg);
    public static void Debug(string msg)
    {
        if (Level is "debug" or "trace") Write("debug", msg);
    }

    private static void Write(string level, string msg)
    {
        var entry = new GPDControl.Protocol.LogEntry
        {
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Level = level,
            Message = msg
        };
        lock (Gate)
        {
            Ring.Enqueue(entry);
            while (Ring.Count > MaxEntries) Ring.Dequeue();
            var ts = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            Console.WriteLine($"{ts} {level.ToUpperInvariant(),-5} {msg}");
        }
    }

    public static List<GPDControl.Protocol.LogEntry> Snapshot(int limit)
    {
        lock (Gate)
        {
            return Ring.Skip(Math.Max(0, Ring.Count - Math.Clamp(limit, 1, MaxEntries))).ToList();
        }
    }
}
