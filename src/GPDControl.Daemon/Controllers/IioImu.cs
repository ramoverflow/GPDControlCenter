using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace GPDControl.Daemon.Controllers;

public sealed class ImuSample
{
    public double AccelX;
    public double AccelY;
    public double AccelZ;
    public double GyroX;
    public double GyroY;
    public double GyroZ;
    public long TimestampNs;
}

public sealed class IioImu : IDisposable
{
    private const string TriggerName = "gpdcc";
    private const string TriggerRoot = "/sys/kernel/config/iio/triggers/hrtimer";
    private readonly string _sensorDir;
    private readonly string _triggerDir = Path.Combine(TriggerRoot, TriggerName);
    private readonly List<ScanElement> _elements = new();
    private string? _oldTrigger;
    private int _fd = -1;
    private int _sampleSize;
    private bool _enabled;

    public bool Available { get; private set; }
    public int Fd => _fd;
    public string? Error { get; private set; }
    public int Hz { get; private set; }

    private sealed class ScanElement
    {
        public string Code = "";
        public int Index;
        public int StorageBits;
        public int SampleOffset;
        public bool Signed;
        public bool BigEndian;
        public double Scale = 1;
        public double Offset;
        public bool IsTimestamp;
    }

    private IioImu(string sensorDir) { _sensorDir = sensorDir; }

    public static IioImu? Open(int hz)
    {
        var dir = Sysfs.FindIio("bmi260") ?? Sysfs.FindIio("bmi323") ?? Sysfs.FindIio("BMI") ?? Sysfs.FindIio("accel_3d");
        if (dir is null) return null;
        var imu = new IioImu(dir);
        try
        {
            imu.Setup(hz);
            return imu;
        }
        catch (Exception ex)
        {
            imu.Error = ex.Message;
            Logger.Warn($"IMU setup failed: {ex.Message}");
            imu.Dispose();
            return null;
        }
    }

    private void Setup(int hz)
    {
        Hz = hz;
        Directory.CreateDirectory(TriggerRoot);

        // Detach any stale gpdcc trigger left behind by an ungraceful shutdown,
        // then recreate a fresh hrtimer instance. Reusing a trigger directory
        // whose backing trigger was deleted can leave the buffer with no data.
        _oldTrigger = Sysfs.Read(Path.Combine(_sensorDir, "trigger/current_trigger")) ?? "";
        if (_oldTrigger == TriggerName) _oldTrigger = "";
        WriteSys("buffer/enable", "0");
        WriteSys("trigger/current_trigger", "");
        Thread.Sleep(25);
        if (Directory.Exists(_triggerDir))
        {
            try { Directory.Delete(_triggerDir); }
            catch (Exception ex) { Logger.Warn($"IMU stale trigger cleanup failed: {ex.Message}"); }
        }
        Directory.CreateDirectory(_triggerDir);

        string? trig = null;
        for (var attempt = 0; attempt < 40 && trig is null; attempt++)
        {
            foreach (var d in Directory.EnumerateDirectories("/sys/bus/iio/devices", "trigger*"))
            {
                if (Sysfs.Read(Path.Combine(d, "name")) == TriggerName) { trig = d; break; }
            }
            if (trig is null) Thread.Sleep(25);
        }
        if (trig is null) throw new InvalidOperationException("gpdcc IIO trigger not found (iio-trig-hrtimer missing?)");
        File.WriteAllText(Path.Combine(trig, "sampling_frequency"), hz.ToString(CultureInfo.InvariantCulture));

        SetSampling("in_accel_sampling_frequency", hz);
        SetSampling("in_anglvel_sampling_frequency", hz);
        WriteSys("trigger/current_trigger", TriggerName);

        foreach (var fn in Directory.EnumerateFiles(Path.Combine(_sensorDir, "scan_elements"), "in_*_en"))
            WriteSys(Path.Combine("scan_elements", Path.GetFileName(fn)), "0");

        var wanted = new HashSet<string> { "accel_x", "accel_y", "accel_z", "anglvel_x", "anglvel_y", "anglvel_z", "timestamp" };
        var found = new List<ScanElement>();
        foreach (var fn in Directory.EnumerateFiles(Path.Combine(_sensorDir, "scan_elements"), "in_*_en"))
        {
            var file = Path.GetFileName(fn);
            if (!file.StartsWith("in_") || !file.EndsWith("_en")) continue;
            var code = file[3..^3];
            var idx = Sysfs.ReadInt(Path.Combine(_sensorDir, "scan_elements", $"in_{code}_index")) ?? -1;
            if (idx < 0) continue;
            var type = Sysfs.Read(Path.Combine(_sensorDir, "scan_elements", $"in_{code}_type"));
            if (type is null) continue;
            var se = new ScanElement { Code = code, Index = idx, IsTimestamp = code == "timestamp" };
            ParseType(type, se);
            if (se.IsTimestamp)
            {
                se.Scale = 1;
                WriteSys(Path.Combine("scan_elements", file), "1");
                found.Add(se);
            }
            else if (wanted.Contains(code))
            {
                WriteSys(Path.Combine("scan_elements", file), "1");
                found.Add(se);
            }
        }

        if (found.Count < 4) throw new InvalidOperationException("IIO scan elements not available");

        foreach (var se in found)
        {
            if (se.Code.StartsWith("accel_", StringComparison.Ordinal))
            {
                se.Scale = ReadScale("in_accel_scale");
                se.Offset = Sysfs.ReadDouble(Path.Combine(_sensorDir, "in_accel_offset")) ?? 0;
            }
            else if (se.Code.StartsWith("anglvel_", StringComparison.Ordinal))
            {
                se.Scale = ReadScale("in_anglvel_scale");
                se.Offset = Sysfs.ReadDouble(Path.Combine(_sensorDir, "in_anglvel_offset")) ?? 0;
            }
        }

        var sorted = found.OrderBy(x => x.Index).ToList();
        var bitOffset = 0;
        foreach (var se in sorted)
        {
            if (bitOffset % se.StorageBits != 0)
                bitOffset = (bitOffset / se.StorageBits + 1) * se.StorageBits;
            se.SampleOffset = bitOffset / 8;
            bitOffset += se.StorageBits;
        }
        _sampleSize = (bitOffset + 7) / 8;
        _elements.Clear();
        _elements.AddRange(sorted);

        WriteSys("buffer/enable", "1");
        var dev = "/dev/" + Path.GetFileName(_sensorDir);
        _fd = Native.open(dev, Native.O_RDONLY | Native.O_NONBLOCK | Native.O_CLOEXEC);
        if (_fd < 0) throw new InvalidOperationException($"Could not open {dev}");
        _enabled = true;
        Available = true;
        Logger.Info($"IMU ready: {_sensorDir}, {hz} Hz, {_sampleSize} bytes/sample, {_elements.Count} elements");
    }

    private void SetSampling(string attr, int hz)
    {
        var fn = Path.Combine(_sensorDir, attr);
        if (!File.Exists(fn)) return;
        try { File.WriteAllText(fn, hz.ToString(CultureInfo.InvariantCulture)); }
        catch
        {
            var avail = Sysfs.Read(fn + "_available");
            if (avail is null) return;
            foreach (var s in avail.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= hz)
                {
                    File.WriteAllText(fn, s);
                    break;
                }
            }
        }
    }

    private double ReadScale(string attr)
    {
        var v = Sysfs.ReadDouble(Path.Combine(_sensorDir, attr));
        if (v is not null) return v.Value;
        var avail = Sysfs.Read(Path.Combine(_sensorDir, attr + "_available"));
        if (avail is not null)
        {
            var first = avail.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (first is not null && double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var s))
            {
                try { File.WriteAllText(Path.Combine(_sensorDir, attr), first); } catch { }
                return s;
            }
        }
        return 1;
    }

    private static void ParseType(string type, ScanElement se)
    {
        se.BigEndian = type.StartsWith("be:", StringComparison.Ordinal);
        se.Signed = type.Contains("s", StringComparison.Ordinal);
        var colon = type.IndexOf(':');
        var slash = type.IndexOf('/');
        if (colon >= 0 && slash > colon)
        {
            var bits = type.Substring(colon + 2, slash - colon - 2);
            var storage = type[(slash + 1)..];
            var gt = storage.IndexOf('>');
            if (gt >= 0) storage = storage[..gt];
            int.TryParse(bits, NumberStyles.Integer, CultureInfo.InvariantCulture, out se.StorageBits);
            int.TryParse(storage, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sb);
            if (sb > 0) se.StorageBits = sb;
        }
        if (se.StorageBits <= 0) se.StorageBits = se.IsTimestamp ? 64 : 16;
    }

    public bool Read(out ImuSample sample)
    {
        sample = new ImuSample();
        if (_fd < 0 || _sampleSize <= 0) return false;
        var got = false;
        Span<byte> buf = stackalloc byte[256];
        while (true)
        {
            var n = Native.Read(_fd, buf[.._sampleSize]);
            if (n < _sampleSize) break;
            got = true;
            foreach (var e in _elements)
            {
                if (e.SampleOffset + (e.StorageBits / 8) > _sampleSize) continue;
                var span = buf.Slice(e.SampleOffset, e.StorageBits / 8);
                if (e.IsTimestamp)
                {
                    sample.TimestampNs = ReadSigned(span, e.BigEndian);
                }
                else
                {
                    var raw = ReadSigned(span, e.BigEndian) * e.Scale + e.Offset;
                    switch (e.Code)
                    {
                        case "accel_x": sample.AccelX = raw; break;
                        case "accel_y": sample.AccelY = raw; break;
                        case "accel_z": sample.AccelZ = raw; break;
                        case "anglvel_x": sample.GyroX = raw; break;
                        case "anglvel_y": sample.GyroY = raw; break;
                        case "anglvel_z": sample.GyroZ = raw; break;
                    }
                }
            }
        }
        return got;
    }

    private static long ReadSigned(ReadOnlySpan<byte> data, bool bigEndian)
    {
        long v = 0;
        if (bigEndian)
            for (var i = 0; i < data.Length; i++) v = (v << 8) | data[i];
        else
            for (var i = data.Length - 1; i >= 0; i--) v = (v << 8) | data[i];
        if (data.Length < 8)
        {
            var bits = data.Length * 8;
            var sign = 1L << (bits - 1);
            if ((v & sign) != 0) v -= 1L << bits;
        }
        return v;
    }

    private void WriteSys(string rel, string value)
    {
        var fn = Path.Combine(_sensorDir, rel);
        try { File.WriteAllText(fn, value); }
        catch (Exception ex) { Logger.Debug($"IMU write {rel} failed: {ex.Message}"); }
    }

    public void Dispose()
    {
        if (_fd >= 0) { Native.close(_fd); _fd = -1; }
        if (_enabled)
        {
            WriteSys("buffer/enable", "0");
            if (_oldTrigger is not null)
            {
                try { File.WriteAllText(Path.Combine(_sensorDir, "trigger/current_trigger"), _oldTrigger); } catch { }
            }
        }
        try { if (Directory.Exists(_triggerDir)) Directory.Delete(_triggerDir); } catch { }
        Available = false;
    }
}
