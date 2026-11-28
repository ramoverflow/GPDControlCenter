using System.Runtime.InteropServices;

namespace GPDControl.Daemon.Controllers;

public sealed class EvdevDevice : IDisposable
{
    private readonly Dictionary<int, Native.InputAbsInfo> _abs = new();
    private int _fd = -1;
    private bool _grabbed;
    private int _effectId = -1;

    public string Path { get; }
    public string Name { get; private set; } = "";
    public ushort Vendor { get; private set; }
    public ushort Product { get; private set; }
    public int Fd => _fd;
    public bool IsGrabbed => _grabbed;

    private EvdevDevice(string path) { Path = path; }

    public static EvdevDevice? Open(string path, bool grab = false)
    {
        var d = new EvdevDevice(path);
        d._fd = Native.open(path, Native.O_RDONLY | Native.O_NONBLOCK | Native.O_CLOEXEC);
        if (d._fd < 0) return null;
        try
        {
            unsafe
            {
                var id = new Native.InputId();
                if (Native.ioctl(d._fd, Native.EVIOCGID, &id) >= 0)
                {
                    d.Vendor = id.Vendor;
                    d.Product = id.Product;
                }
                var name = stackalloc byte[128];
                if (Native.ioctl(d._fd, Native.EVIOCGNAME(128), name) >= 0)
                    d.Name = Marshal.PtrToStringUTF8((nint)name) ?? "";
            }
            if (grab) d.Grab(true);
            return d;
        }
        catch
        {
            d.Dispose();
            return null;
        }
    }

    public Native.InputAbsInfo? GetAbsInfo(int code)
    {
        if (_abs.TryGetValue(code, out var a)) return a;
        unsafe
        {
            var info = new Native.InputAbsInfo();
            if (Native.ioctl(_fd, Native.EVIOCGABS(code), &info) >= 0)
            {
                _abs[code] = info;
                return info;
            }
        }
        return null;
    }

    public void Grab(bool grab)
    {
        if (_fd < 0 || _grabbed == grab) return;
        unsafe
        {
            var value = grab ? 1 : 0;
            if (Native.ioctl(_fd, Native.EVIOCGRAB, &value) >= 0)
                _grabbed = grab;
        }
    }

    public int ReadEvents(Action<Native.InputEvent> handler)
    {
        if (_fd < 0) return 0;
        var count = 0;
        unsafe
        {
            var buf = stackalloc byte[24 * 32];
            while (true)
            {
                var n = Native.Read(_fd, new Span<byte>(buf, 24 * 32));
                if (n <= 0) break;
                var events = n / 24;
                for (var i = 0; i < events; i++)
                {
                    var ev = *(Native.InputEvent*)(buf + i * 24);
                    handler(ev);
                    count++;
                }
                if (n < 24 * 32) break;
            }
        }
        return count;
    }

    public bool UploadRumble(ushort strong, ushort weak)
    {
        if (_fd < 0) return false;
        unsafe
        {
            var buf = stackalloc byte[48];
            for (var i = 0; i < 48; i++) buf[i] = 0;
            *(ushort*)(buf + 0) = 0x50; // FF_RUMBLE
            *(short*)(buf + 2) = -1;
            *(ushort*)(buf + 4) = 0;
            *(ushort*)(buf + 6) = 0;
            *(ushort*)(buf + 8) = 0;
            *(ushort*)(buf + 10) = 10000; // replay length ms
            *(ushort*)(buf + 12) = 0;
            *(ushort*)(buf + 14) = strong;
            *(ushort*)(buf + 16) = weak;
            var r = Native.ioctl(_fd, Native.EVIOCSFF, buf);
            if (r < 0) return false;
            _effectId = *(short*)(buf + 2);
            var play = _effectId;
            var ie = stackalloc byte[24];
            for (var i = 0; i < 24; i++) ie[i] = 0;
            *(ushort*)(ie + 16) = 0x15; // EV_FF
            *(ushort*)(ie + 18) = 0x00; // FF_RUMBLE
            *(int*)(ie + 20) = 1;
            Native.Write(_fd, new ReadOnlySpan<byte>(ie, 24));
            return true;
        }
    }

    public void StopRumble()
    {
        if (_fd < 0 || _effectId < 0) return;
        unsafe
        {
            var id = _effectId;
            Native.ioctl(_fd, Native.EVIOCRMFF, &id);
            _effectId = -1;
        }
    }

    public void Dispose()
    {
        try { StopRumble(); } catch { }
        try { Grab(false); } catch { }
        if (_fd >= 0)
        {
            Native.close(_fd);
            _fd = -1;
        }
    }
}
