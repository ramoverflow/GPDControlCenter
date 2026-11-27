using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace GPDControl.Daemon.Controllers;

public enum GamepadProfile { Xbox360, SwitchPro }

public sealed class UinputGamepad : IDisposable
{
    private const nuint UI_DEV_CREATE = 0x5501;
    private const nuint UI_DEV_DESTROY = 0x5502;
    private const nuint UI_DEV_SETUP = 0x405C5503;
    private const nuint UI_ABS_SETUP = 0x401C5504;
    private const nuint UI_SET_EVBIT = 0x40045564;
    private const nuint UI_SET_KEYBIT = 0x40045565;
    private const nuint UI_SET_ABSBIT = 0x40045567;

    private int _fd = -1;
    private GamepadProfile _profile;
    private readonly GamepadLast _last = new();

    private sealed class GamepadLast
    {
        public int Lx, Ly, Rx, Ry, Lt, Rt, HatX, HatY;
        public bool A, B, X, Y, Lb, Rb, Start, Select, Mode, Ls, Rs, Up, Down, Left, Right;
    }

    public bool Available => _fd >= 0;

    public static UinputGamepad? Create(GamepadProfile profile)
    {
        var dev = new UinputGamepad { _profile = profile };
        if (!dev.Setup()) { dev.Dispose(); return null; }
        return dev;
    }

    private bool Setup()
    {
        _fd = Native.open("/dev/uinput", Native.O_RDWR | Native.O_NONBLOCK | Native.O_CLOEXEC);
        if (_fd < 0) return false;
        try
        {
            Io(UI_SET_EVBIT, 1); // EV_KEY
            Io(UI_SET_EVBIT, 3); // EV_ABS
            Io(UI_SET_EVBIT, 0); // EV_SYN

            foreach (var code in new ushort[] { 0x130, 0x131, 0x133, 0x134, 0x136, 0x137, 0x13A, 0x13B, 0x13C, 0x13D, 0x13E, 0x220, 0x221, 0x222, 0x223 })
                Io(UI_SET_KEYBIT, code);

            foreach (var (code, min, max) in new (ushort, int, int)[]
                     {
                         (0x00, -32768, 32767), (0x01, -32768, 32767),
                         (0x03, -32768, 32767), (0x04, -32768, 32767),
                         (0x02, 0, 255), (0x05, 0, 255),
                         (0x10, -1, 1), (0x11, -1, 1)
                     })
            {
                Io(UI_SET_ABSBIT, code);
                unsafe
                {
                    var setup = new UinputAbsSetup { Code = code, AbsInfo = new Native.InputAbsInfo { Minimum = min, Maximum = max } };
                    Native.ioctl(_fd, UI_ABS_SETUP, &setup);
                }
            }

            unsafe
            {
                var setup = new UinputSetup();
                var isSwitch = _profile == GamepadProfile.SwitchPro;
                setup.Id = new Native.InputId
                {
                    BusType = isSwitch ? (ushort)0x05 : (ushort)0x03,
                    Vendor = isSwitch ? (ushort)0x057E : (ushort)0x045E,
                    Product = isSwitch ? (ushort)0x2009 : (ushort)0x028E,
                    Version = isSwitch ? (ushort)0x0001 : (ushort)0x0114
                };
                var name = Encoding.UTF8.GetBytes(isSwitch ? "Nintendo Switch Pro Controller" : "Microsoft X-Box 360 pad");
                for (var i = 0; i < Math.Min(name.Length, 79); i++) setup.Name[i] = name[i];
                if (Native.ioctl(_fd, UI_DEV_SETUP, &setup) < 0) return false;
            }
            if (Native.ioctl(_fd, UI_DEV_CREATE, nint.Zero) < 0) return false;
            Logger.Info($"Controller: {(_profile == GamepadProfile.SwitchPro ? "Switch Pro" : "Xbox 360")} uinput device created.");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warn($"Uinput Xbox failed: {ex.Message}");
            return false;
        }
    }

    private void Io(nuint request, int value) => Native.ioctl(_fd, request, value);

    public void Update(ControllerState s)
    {
        if (_fd < 0) return;
        var changed = false;
        var lx = (int)Math.Round(Math.Clamp(s.LsX, -1, 1) * 32767);
        var ly = (int)Math.Round(Math.Clamp(s.LsY, -1, 1) * 32767);
        var rx = (int)Math.Round(Math.Clamp(s.RsX, -1, 1) * 32767);
        var ry = (int)Math.Round(Math.Clamp(s.RsY, -1, 1) * 32767);
        var lt = (int)Math.Round(Math.Clamp(s.Lt, 0, 1) * 255);
        var rt = (int)Math.Round(Math.Clamp(s.Rt, 0, 1) * 255);
        var hx = (int)Math.Round(Math.Clamp(s.HatX, -1, 1));
        var hy = (int)Math.Round(Math.Clamp(s.HatY, -1, 1));
        changed |= Abs(0x00, lx, ref _last.Lx);
        changed |= Abs(0x01, ly, ref _last.Ly);
        changed |= Abs(0x03, rx, ref _last.Rx);
        changed |= Abs(0x04, ry, ref _last.Ry);
        changed |= Abs(0x02, lt, ref _last.Lt);
        changed |= Abs(0x05, rt, ref _last.Rt);
        changed |= Abs(0x10, hx, ref _last.HatX);
        changed |= Abs(0x11, hy, ref _last.HatY);

        var a = s.A; var b = s.B; var x = s.X; var y = s.Y;
        if (_profile == GamepadProfile.SwitchPro)
        {
            // Nintendo layout: physical A(south)->Switch B, B(east)->Switch A,
            // X(west)->Switch Y, Y(north)->Switch X.
            (a, b) = (b, a);
            (x, y) = (y, x);
        }
        else if (s.NintendoAb)
        {
            (a, b) = (b, a);
            (x, y) = (y, x);
        }
        changed |= Key(0x130, a, ref _last.A);
        changed |= Key(0x131, b, ref _last.B);
        changed |= Key(0x133, x, ref _last.X);
        changed |= Key(0x134, y, ref _last.Y);
        changed |= Key(0x136, s.Lb, ref _last.Lb);
        changed |= Key(0x137, s.Rb, ref _last.Rb);
        changed |= Key(0x13A, s.Select, ref _last.Select);
        changed |= Key(0x13B, s.Start, ref _last.Start);
        changed |= Key(0x13C, s.Mode, ref _last.Mode);
        changed |= Key(0x13D, s.Ls, ref _last.Ls);
        changed |= Key(0x13E, s.Rs, ref _last.Rs);
        changed |= Key(0x220, s.HatY < -0.5f, ref _last.Up);
        changed |= Key(0x221, s.HatY > 0.5f, ref _last.Down);
        changed |= Key(0x222, s.HatX < -0.5f, ref _last.Left);
        changed |= Key(0x223, s.HatX > 0.5f, ref _last.Right);
        if (changed) Sync();
    }

    private bool Abs(ushort code, int value, ref int last)
    {
        if (last == value) return false;
        last = value;
        Emit(3, code, value);
        return true;
    }

    private bool Key(ushort code, bool value, ref bool last)
    {
        if (last == value) return false;
        last = value;
        Emit(1, code, value ? 1 : 0);
        return true;
    }

    private void Emit(ushort type, ushort code, int value)
    {
        Span<byte> buf = stackalloc byte[24];
        buf.Clear();
        BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(16, 2), type);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(18, 2), code);
        BinaryPrimitives.WriteInt32LittleEndian(buf.Slice(20, 4), value);
        Native.Write(_fd, buf);
    }

    private void Sync()
    {
        Emit(0, 0, 0);
    }

    public void Dispose()
    {
        if (_fd < 0) return;
        try { Native.ioctl(_fd, UI_DEV_DESTROY, nint.Zero); } catch { }
        Native.close(_fd);
        _fd = -1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UinputAbsSetup
    {
        public ushort Code;
        public ushort Pad;
        public Native.InputAbsInfo AbsInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct UinputSetup
    {
        public Native.InputId Id;
        public fixed byte Name[80];
        public uint FfEffectsMax;
    }
}
