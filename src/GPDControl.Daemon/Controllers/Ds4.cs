using System.Buffers.Binary;

namespace GPDControl.Daemon.Controllers;

/// <summary>
/// DualShock 4 (PS4) Bluetooth HID protocol. The report layout follows the
/// public DS4 protocol; the descriptor is intentionally minimal because the
/// Linux hid-playstation driver parses the raw report ID/length itself.
/// </summary>
public static class Ds4
{
    public const ushort Vendor = 0x054C;
    public const ushort Product = 0x05C4;
    public const int ReportSize = 78;
    public const byte ReportId = 0x11;
    public const int TouchWidth = 1920;
    public const int TouchHeight = 942;

    // Input report 0x11 = 77 payload bytes (78 with the report ID).
    // Output report 0x11 = 77 payload bytes (78 with the report ID).
    // Feature report sizes include the report ID.
    public static readonly byte[] Descriptor =
    [
        0x05, 0x01,             // Usage Page (Generic Desktop)
        0x09, 0x05,             // Usage (Game Pad)
        0xA1, 0x01,             // Collection (Application)
        0x06, 0x00, 0xFF,       //   Usage Page (Vendor Defined 0xFF00)
        0x09, 0x01,             //   Usage (0x01)
        0x85, 0x11,             //   Report ID (0x11)
        0x09, 0x02,             //   Usage (0x02)
        0x15, 0x00,             //   Logical Minimum (0)
        0x26, 0xFF, 0x00,       //   Logical Maximum (255)
        0x75, 0x08,             //   Report Size (8)
        0x95, 0x4D,             //   Report Count (77)
        0x81, 0x02,             //   Input (Data,Var,Abs)
        0x09, 0x03,             //   Usage (0x03)
        0x95, 0x4D,             //   Report Count (77)
        0x91, 0x02,             //   Output (Data,Var,Abs)
        0x85, 0x05,             //   Report ID (0x05)
        0x09, 0x04,             //   Usage (0x04)
        0x95, 0x28,             //   Report Count (40)
        0xB1, 0x02,             //   Feature (Data,Var,Abs)
        0x85, 0x02,             //   Report ID (0x02)
        0x09, 0x05,             //   Usage (0x05)
        0x95, 0x24,             //   Report Count (36)
        0xB1, 0x02,             //   Feature (Data,Var,Abs)
        0x85, 0x12,             //   Report ID (0x12)
        0x09, 0x06,             //   Usage (0x06)
        0x95, 0x0F,             //   Report Count (15)
        0xB1, 0x02,             //   Feature (Data,Var,Abs)
        0x85, 0xA3,             //   Report ID (0xA3)
        0x09, 0x07,             //   Usage (0x07)
        0x95, 0x30,             //   Report Count (48)
        0xB1, 0x02,             //   Feature (Data,Var,Abs)
        0xC0
    ];

    private static readonly uint[] CrcTable = BuildCrcTable();
    private static readonly Dictionary<byte, byte[]> StockReports = BuildStockReports();

    public static byte[]? GetFeatureReport(byte reportNumber)
        => StockReports.TryGetValue(reportNumber, out var report) ? report : null;

    public static byte[] BuildReport(ControllerState s, int sequence)
    {
        var r = new byte[ReportSize];
        r[0] = ReportId;
        // Real Bluetooth DS4 reports set the "HID data present" bit. SDL's
        // HIDAPI driver rejects packets where this bit is clear.
        r[1] = 0x80;

        r[3] = EncodeStick(s.LsX);
        r[4] = EncodeStick(s.LsY);
        r[5] = EncodeStick(s.RsX);
        r[6] = EncodeStick(s.RsY);
        r[10] = EncodeTrigger(s.Lt);
        r[11] = EncodeTrigger(s.Rt);

        var hat = Dpad(s.HatX, s.HatY) & 0x0F;
        var b0 = (byte)hat;
        var y = s.Y;
        var b = s.B;
        var a = s.A;
        var x = s.X;
        if (s.NintendoAb)
        {
            (a, b) = (b, a);
            (x, y) = (y, x);
        }
        if (x) b0 |= 0x10; // Square (west)
        if (a) b0 |= 0x20; // Cross (south)
        if (b) b0 |= 0x40; // Circle (east)
        if (y) b0 |= 0x80; // Triangle (north)
        r[7] = b0;

        var b1 = (byte)0;
        if (s.Lb) b1 |= 0x01;
        if (s.Rb) b1 |= 0x02;
        if (s.Lt > 0.02f) b1 |= 0x04;
        if (s.Rt > 0.02f) b1 |= 0x08;
        if (s.Select) b1 |= 0x10;
        if (s.Start) b1 |= 0x20;
        if (s.Ls) b1 |= 0x40;
        if (s.Rs) b1 |= 0x80;
        r[8] = b1;

        var b2 = (byte)0;
        if (s.Mode) b2 |= 0x01;
        if (s.TouchpadClick) b2 |= 0x02;
        r[9] = b2;

        // Sensor timestamp is a 16-bit counter in 5.33 us units.
        var sensorTs = (ushort)((s.ImuTimestampNs > 0 ? s.ImuTimestampNs / 5333 : sequence * 5333 / 400) & 0xFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(12, 2), sensorTs);
        r[14] = 0; // temperature

        WriteGyro(r, 15, s.GyroX);
        WriteGyro(r, 17, s.GyroY);
        WriteGyro(r, 19, s.GyroZ);
        WriteAccel(r, 21, s.AccelX);
        WriteAccel(r, 23, s.AccelY);
        WriteAccel(r, 25, s.AccelZ);

        // Battery level 11/10 (full) so SDL/Steam do not show an empty pack.
        r[32] = 0x0B;

        // One touch report with two points; the second point is inactive.
        r[35] = 1;
        var touch = 36;
        r[touch] = (byte)(sequence & 0xFF);
        var p0 = touch + 1;
        if (s.TouchActive)
        {
            var tx = (int)Math.Clamp(s.TouchX * TouchWidth, 0, TouchWidth - 1);
            var ty = (int)Math.Clamp(s.TouchY * TouchHeight, 0, TouchHeight - 1);
            r[p0] = 0;
            r[p0 + 1] = (byte)(tx & 0xFF);
            r[p0 + 2] = (byte)(((tx >> 8) & 0x0F) | ((ty & 0x0F) << 4));
            r[p0 + 3] = (byte)((ty >> 4) & 0xFF);
        }
        else
        {
            r[p0] = 0x80;
        }
        // Second point inactive.
        r[p0 + 4] = 0x80;

        SignInputCrc(r);
        return r;
    }

    public static void ProcessOutputReport(byte[] data, Action<ushort, ushort> rumble)
    {
        // Bluetooth output report: ID 0x11, hw_control, audio_control, then
        // valid flags, motor_right, motor_left.
        if (data.Length < 8 || data[0] != ReportId) return;
        var flags = data[3];
        if ((flags & 0x01) == 0) return;
        var right = data[6];
        var left = data[7];
        rumble((ushort)(left * 257), (ushort)(right * 257));
    }

    private static byte EncodeStick(float v)
        => (byte)Math.Clamp((int)Math.Round((Math.Clamp(v, -1f, 1f) + 1f) * 127.5f), 0, 255);

    private static byte EncodeTrigger(float v)
        => (byte)Math.Clamp((int)Math.Round(Math.Clamp(v, 0f, 1f) * 255f), 0, 255);

    private static int Dpad(float x, float y)
    {
        var up = y < -0.5f;
        var down = y > 0.5f;
        var left = x < -0.5f;
        var right = x > 0.5f;
        if (up && left) return 7;
        if (up && right) return 1;
        if (down && left) return 5;
        if (down && right) return 3;
        if (up) return 0;
        if (down) return 4;
        if (left) return 6;
        if (right) return 2;
        return 8;
    }

    private static void WriteGyro(byte[] r, int offset, float radiansPerSecond)
    {
        var raw = Math.Clamp((int)Math.Round(radiansPerSecond * 180.0 / Math.PI * 16.0), short.MinValue, short.MaxValue);
        BinaryPrimitives.WriteInt16LittleEndian(r.AsSpan(offset, 2), (short)raw);
    }

    private static void WriteAccel(byte[] r, int offset, float metersPerSecondSquared)
    {
        var raw = Math.Clamp((int)Math.Round(metersPerSecondSquared / 9.80665 * 8192.0), short.MinValue, short.MaxValue);
        BinaryPrimitives.WriteInt16LittleEndian(r.AsSpan(offset, 2), (short)raw);
    }

    private static Dictionary<byte, byte[]> BuildStockReports()
    {
        var calibration = new byte[41];
        calibration[0] = 0x05;
        // Gyro bias = 0. Raw gyro is 16 LSB/deg/s; the calibration ratio
        // converts it to the kernel's 1024 LSB/deg/s normalized units.
        WriteInt16(calibration, 7, 16);
        WriteInt16(calibration, 9, 16);
        WriteInt16(calibration, 11, 16);
        WriteInt16(calibration, 13, -16);
        WriteInt16(calibration, 15, -16);
        WriteInt16(calibration, 17, -16);
        WriteInt16(calibration, 19, 1);
        WriteInt16(calibration, 21, 1);
        // Accelerometer range +/-8192 LSB/g.
        WriteInt16(calibration, 23, 8192);
        WriteInt16(calibration, 25, -8192);
        WriteInt16(calibration, 27, 8192);
        WriteInt16(calibration, 29, -8192);
        WriteInt16(calibration, 31, 8192);
        WriteInt16(calibration, 33, -8192);
        SignFeatureCrc(calibration);

        var firmware = new byte[49];
        firmware[0] = 0xA3;
        WriteInt16(firmware, 35, 0x0100);
        WriteInt16(firmware, 41, 0x0100);

        var pairing = new byte[16];
        pairing[0] = 0x12;

        // USB calibration report (not used over Bluetooth, but SDL probes it
        // first and retries while the report is all zero).
        var usbCalibration = new byte[37];
        usbCalibration[0] = 0x02;
        WriteInt16(usbCalibration, 7, 16);
        WriteInt16(usbCalibration, 9, -16);
        WriteInt16(usbCalibration, 11, 16);
        WriteInt16(usbCalibration, 13, -16);
        WriteInt16(usbCalibration, 15, 16);
        WriteInt16(usbCalibration, 17, -16);
        WriteInt16(usbCalibration, 19, 1);
        WriteInt16(usbCalibration, 21, 1);
        WriteInt16(usbCalibration, 23, 8192);
        WriteInt16(usbCalibration, 25, -8192);
        WriteInt16(usbCalibration, 27, 8192);
        WriteInt16(usbCalibration, 29, -8192);
        WriteInt16(usbCalibration, 31, 8192);
        WriteInt16(usbCalibration, 33, -8192);

        return new Dictionary<byte, byte[]>
        {
            [0x05] = calibration,
            [0x02] = usbCalibration,
            [0x12] = pairing,
            [0xA3] = firmware
        };
    }

    private static void WriteInt16(byte[] data, int offset, int value)
        => BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(offset, 2), (short)value);

    private static void SignFeatureCrc(byte[] report)
    {
        var crc = Crc32(0xA3, report.AsSpan(0, report.Length - 4));
        BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(report.Length - 4, 4), crc);
    }

    private static void SignInputCrc(byte[] report)
    {
        var crc = Crc32(0xA1, report.AsSpan(0, report.Length - 4));
        BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(report.Length - 4, 4), crc);
    }

    private static uint Crc32(byte seed, ReadOnlySpan<byte> data)
    {
        Span<byte> seedData = stackalloc byte[1];
        seedData[0] = seed;
        var crc = UpdateCrc(0, seedData);
        return UpdateCrc(crc, data);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        var c = ~crc;
        foreach (var b in data)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var j = 0; j < 8; j++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }
}
