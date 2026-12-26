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
    public bool Disconnected { get; private set; }

    private EvdevDevice(string path) { Path = path; }

    public static EvdevDevice? Open(string path, bool grab = false, bool writable = false)
    {
        var d = new EvdevDevice(path);
        var access = writable ? Native.O_RDWR : Native.O_RDONLY;
        d._fd = Native.open(path, access | Native.O_NONBLOCK | Native.O_CLOEXEC);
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
                if (n < 0)
                {
                    var err = Native.LastError;
                    // Non-blocking evdev returns EAGAIN when the queue is
                    // empty and EINTR for a signal; anything else means the
                    // device was removed/re-enumerated or the fd is invalid.
                    if (err is Native.EAGAIN or Native.EINTR) break;
                    Disconnected = true;
                    break;
                }
                if (n == 0) break;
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
        if (_fd < 0 || Disconnected) return false;
        if (strong == 0 && weak == 0)
        {
            StopRumble();
            return true;
        }
        unsafe
        {
            // struct ff_effect (48 bytes on x86_64): the effect-specific
            // union starts at offset 16, and ff_rumble_effect has
            // strong_magnitude at +0 and weak_magnitude at +2.
            var buf = stackalloc byte[48];
            for (var i = 0; i < 48; i++) buf[i] = 0;
            *(ushort*)(buf + 0) = 0x50; // FF_RUMBLE
            *(short*)(buf + 2) = (short)(_effectId >= 0 ? _effectId : -1);
            *(ushort*)(buf + 10) = 10000; // replay length ms
            *(ushort*)(buf + 16) = strong;
            *(ushort*)(buf + 18) = weak;
            var r = Native.ioctl(_fd, Native.EVIOCSFF, buf);
            if (r < 0 && _effectId >= 0)
            {
                // Some drivers do not allow updating an existing effect in
                // place; erase it and allocate a fresh one.
                StopRumble();
                *(short*)(buf + 2) = -1;
                r = Native.ioctl(_fd, Native.EVIOCSFF, buf);
            }
            if (r < 0) return false;
            _effectId = *(short*)(buf + 2);

            var ie = stackalloc byte[24];
            for (var i = 0; i < 24; i++) ie[i] = 0;
            *(ushort*)(ie + 16) = 0x15; // EV_FF
            *(ushort*)(ie + 18) = (ushort)_effectId; // playback event code = effect id
            *(int*)(ie + 20) = 1;
            var written = Native.Write(_fd, new ReadOnlySpan<byte>(ie, 24));
            if (written != 24)
            {
                var err = Native.LastError;
                if (err is not (Native.EAGAIN or Native.EINTR))
                    Disconnected = true;
                return false;
            }
            return true;
        }
    }

    public void StopRumble()
    {
        if (_fd < 0 || _effectId < 0) return;
        unsafe
        {
            var id = _effectId;
            var ie = stackalloc byte[24];
            for (var i = 0; i < 24; i++) ie[i] = 0;
            *(ushort*)(ie + 16) = 0x15; // EV_FF
            *(ushort*)(ie + 18) = (ushort)id;
            *(int*)(ie + 20) = 0;
            Native.Write(_fd, new ReadOnlySpan<byte>(ie, 24));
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
