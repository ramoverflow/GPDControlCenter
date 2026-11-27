using System.Buffers.Binary;
using System.Text;

namespace GPDControl.Daemon.Controllers;

public sealed class UhidDevice : IDisposable
{
    private const uint UhidDestroy = 1;
    private const uint UhidStart = 2;
    private const uint UhidStop = 3;
    private const uint UhidOpen = 4;
    private const uint UhidClose = 5;
    private const uint UhidOutput = 6;
    private const uint UhidGetReport = 9;
    private const uint UhidGetReportReply = 10;
    private const uint UhidCreate2 = 11;
    private const uint UhidInput2 = 12;
    private const uint UhidSetReport = 13;
    private const uint UhidSetReportReply = 14;

    private int _fd = -1;
    private readonly byte[] _readBuf = new byte[4103];
    private readonly Func<byte, byte[]?>? _featureReports;

    public bool Available { get; private set; }
    public int Fd => _fd;
    public string Name { get; }

    private UhidDevice(int fd, string name, Func<byte, byte[]?>? featureReports)
    {
        _fd = fd;
        Name = name;
        _featureReports = featureReports;
    }

    public static UhidDevice? Create(string name, string phys, string uniq, byte[] descriptor,
        ushort vendor, ushort product, ushort version = 256, ushort bus = 0x03,
        Func<byte, byte[]?>? featureReports = null)
    {
        var fd = Native.open("/dev/uhid", Native.O_RDWR | Native.O_NONBLOCK | Native.O_CLOEXEC);
        if (fd < 0) return null;
        var dev = new UhidDevice(fd, name, featureReports);
        try
        {
            var buf = new byte[280 + descriptor.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), UhidCreate2);
            WriteCString(buf.AsSpan(4, 128), name);
            WriteCString(buf.AsSpan(132, 64), phys);
            WriteCString(buf.AsSpan(196, 64), uniq);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(260, 2), (ushort)descriptor.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(262, 2), bus);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(264, 4), vendor);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(268, 4), product);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(272, 4), version);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(276, 4), 0);
            descriptor.CopyTo(buf, 280);
            if (Native.Write(fd, buf) < 0) throw new InvalidOperationException("UHID_CREATE2 write failed");
            return dev;
        }
        catch (Exception ex)
        {
            Logger.Error($"UHID create failed: {ex.Message}");
            dev.Dispose();
            return null;
        }
    }

    private static void WriteCString(Span<byte> dest, string value)
    {
        dest.Clear();
        var bytes = Encoding.UTF8.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, dest.Length - 1)).CopyTo(dest);
    }

    public void SendInput(ReadOnlySpan<byte> report)
    {
        if (_fd < 0) return;
        Span<byte> buf = stackalloc byte[6 + 256];
        if (report.Length > 256) return;
        BinaryPrimitives.WriteUInt32LittleEndian(buf[..4], UhidInput2);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(4, 2), (ushort)report.Length);
        report.CopyTo(buf[6..]);
        Native.Write(_fd, buf[..(6 + report.Length)]);
    }

    public void ReadEvents(Action<byte[]>? output = null)
    {
        if (_fd < 0) return;
        for (var iteration = 0; iteration < 32; iteration++)
        {
        var n = Native.Read(_fd, _readBuf);
        if (n < 4) return;
        var type = BinaryPrimitives.ReadUInt32LittleEndian(_readBuf.AsSpan(0, 4));
        switch (type)
        {
            case UhidStart:
            case UhidOpen:
                Available = true;
                break;
            case UhidStop:
            case UhidClose:
                Available = false;
                break;
            case UhidGetReport:
            {
                var id = BinaryPrimitives.ReadUInt32LittleEndian(_readBuf.AsSpan(4, 4));
                var rnum = _readBuf[8];
                var report = _featureReports?.Invoke(rnum);
                if (report is not null)
                    SendGetReportReply(id, 0, report);
                else
                    SendGetReportReply(id, 1, []);
                break;
            }
            case UhidSetReport:
            {
                var id = BinaryPrimitives.ReadUInt32LittleEndian(_readBuf.AsSpan(4, 4));
                SendSetReportReply(id, 0);
                break;
            }
            case UhidOutput:
            {
                if (n >= 7)
                {
                    var size = BinaryPrimitives.ReadUInt16LittleEndian(_readBuf.AsSpan(n - 3, 2));
                    if (size > 0 && size <= 256)
                    {
                        var data = new byte[size];
                        Array.Copy(_readBuf, 4, data, 0, size);
                        output?.Invoke(data);
                    }
                }
                break;
            }
        }
        }
    }

    private void SendGetReportReply(uint id, ushort err, byte[] data)
    {
        var buf = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), UhidGetReportReply);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), id);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(8, 2), err);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(10, 2), (ushort)data.Length);
        data.CopyTo(buf, 12);
        Native.Write(_fd, buf);
    }

    private void SendSetReportReply(uint id, ushort err)
    {
        Span<byte> buf = stackalloc byte[10];
        BinaryPrimitives.WriteUInt32LittleEndian(buf[..4], UhidSetReportReply);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(4, 4), id);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(8, 2), err);
        Native.Write(_fd, buf);
    }

    public void Dispose()
    {
        if (_fd < 0) return;
        Span<byte> destroy = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(destroy, UhidDestroy);
        try { Native.Write(_fd, destroy); } catch { }
        Native.close(_fd);
        _fd = -1;
        Available = false;
    }
}
