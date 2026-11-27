using System.Buffers.Binary;

namespace GPDControl.Daemon.Controllers;

/// <summary>
/// Native Nintendo Switch Pro Controller HID protocol over Bluetooth.
///
/// SDL's HIDAPI Switch driver talks to this device through hidraw. It sends
/// output report 0x01 (rumble + subcommand), expects input report 0x21 for
/// subcommand replies, and switches to input report 0x30 (buttons + three IMU
/// samples) when the application enables sensors. The kernel's hid-nintendo
/// driver may also bind to the same UHID device; that is harmless but the
/// pipeline unbinds it so the kernel does not expose a second gamepad.
/// </summary>
public static class SwitchPro
{
    public const ushort Vendor = 0x057E;
    public const ushort Product = 0x2009;
    public const int FullReportSize = 49;   // report ID + 48 payload bytes
    public const int ReplyReportSize = 50;  // report ID + 49 payload bytes
    public const byte ReportFull = 0x30;
    public const byte ReportReply = 0x21;

    private const double AccelScale = 4096.0 / 9.80665;
    private const double GyroScale = 14.2842 * 180.0 / Math.PI;

    /// <summary>
    /// Minimal vendor-defined descriptor. It deliberately exposes the top-level
    /// Generic Desktop/Game Pad usage (required by SDL's HIDAPI enumeration)
    /// while keeping the payload fields vendor-defined, so hid-generic does not
    /// create a second joystick input node.
    /// </summary>
    public static readonly byte[] Descriptor =
    [
        0x05, 0x01,             // Usage Page (Generic Desktop)
        0x09, 0x05,             // Usage (Game Pad)
        0xA1, 0x01,             // Collection (Application)
        0x85, 0x30,             //   Report ID 0x30
        0x09, 0x30,             //   Usage 0x30
        0x15, 0x00,             //   Logical Minimum 0
        0x26, 0xFF, 0x00,       //   Logical Maximum 255
        0x75, 0x08,             //   Report Size 8
        0x95, 0x30,             //   Report Count 48
        0x81, 0x02,             //   Input (Data,Var,Abs)
        0x85, 0x21,             //   Report ID 0x21
        0x09, 0x21,
        0x95, 0x31,             //   Report Count 49
        0x81, 0x02,
        0x85, 0x3F,             //   Report ID 0x3F
        0x09, 0x3F,
        0x95, 0x0C,             //   Report Count 12
        0x81, 0x02,
        0x85, 0x01,             //   Report ID 0x01
        0x09, 0x01,
        0x95, 0x30,             //   Report Count 48
        0x91, 0x02,             //   Output (Data,Var,Abs)
        0x85, 0x10,             //   Report ID 0x10
        0x09, 0x10,
        0x91, 0x02,
        0x85, 0x80,             //   Report ID 0x80 (USB proprietary)
        0x09, 0x80,
        0x91, 0x02,
        0xC0,
    ];

    public static byte[] BuildFullReport(ControllerState s, byte counter, bool imu)
    {
        var report = new byte[FullReportSize];
        report[0] = ReportFull;
        WriteControllerState(report.AsSpan(1), s, counter);

        if (imu)
        {
            // SDL's Switch driver sends three IMU samples per 0x30 report. The
            // same latest sample is repeated; the timestamps are derived from
            // the packet cadence, so this behaves as a zero-order hold.
            for (var i = 0; i < 3; i++)
                WriteImuSample(report.AsSpan(13 + i * 12), s);
        }

        return report;
    }

    public static byte[] BuildSubcommandReply(byte command, byte[] request, ControllerState state,
        byte counter, ReadOnlySpan<byte> mac)
    {
        var report = new byte[ReplyReportSize];
        report[0] = ReportReply;
        WriteControllerState(report.AsSpan(1), state, counter);
        report[13] = 0x80; // ACK
        report[14] = command;

        var data = report.AsSpan(15);
        switch (command)
        {
            case 0x02: // RequestDeviceInfo
                data[0] = 0x04; // firmware major
                data[1] = 0x21; // firmware minor
                data[2] = 0x03; // controller type: Pro Controller
                data[3] = 0x00;
                mac[..Math.Min(mac.Length, 6)].CopyTo(data[4..]);
                data[10] = 0x00;
                data[11] = 0x00;
                break;

            case 0x10: // SPI flash read
                if (request.Length >= 5)
                {
                    var address = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(0, 4));
                    var length = request[4];
                    BinaryPrimitives.WriteUInt32LittleEndian(data, address);
                    data[4] = length;
                    FillSpi(data[5..], address, length);
                }
                break;
        }

        return report;
    }

    /// <summary>
    /// Handles output report 0x01 (rumble + subcommand) and 0x10 (rumble only).
    /// The callback receives the subcommand ID and its request payload; the
    /// caller sends the returned reply through UHID.
    /// </summary>
    public static void ProcessOutputReport(ReadOnlySpan<byte> data,
        Action<ushort, ushort>? rumble, Action<byte, byte[]>? reply)
    {
        if (data.Length < 1) return;

        if (data[0] == 0x01 && data.Length >= 11)
        {
            var command = data[10];
            var request = data.Length > 11 ? data[11..].ToArray() : [];
            reply?.Invoke(command, request);
            DecodeRumble(data.Slice(2, Math.Min(8, data.Length - 2)), rumble);
        }
        else if (data[0] == 0x10 && data.Length >= 10)
        {
            DecodeRumble(data.Slice(2, 8), rumble);
        }
    }

    private static void WriteControllerState(Span<byte> state, ControllerState s, byte counter)
    {
        state[0] = counter;
        state[1] = 0x80; // battery full, not charging
        state[2] = 0;
        state[3] = 0;
        state[4] = 0;

        // Nintendo positional layout: GPD south/east/west/north map to
        // Switch B/A/Y/X. ZL/ZR are the analog triggers as digital buttons.
        if (s.Y) state[2] |= 0x02;
        if (s.X) state[2] |= 0x01;
        if (s.B) state[2] |= 0x08;
        if (s.A) state[2] |= 0x04;
        if (s.Rb) state[2] |= 0x40;
        if (s.Rt > 0.5f) state[2] |= 0x80;

        if (s.Select) state[3] |= 0x01;
        if (s.Start) state[3] |= 0x02;
        if (s.Rs) state[3] |= 0x04;
        if (s.Ls) state[3] |= 0x08;
        if (s.Mode) state[3] |= 0x10;
        if (s.Share) state[3] |= 0x20;

        if (s.HatY < -0.5f) state[4] |= 0x02;
        if (s.HatY > 0.5f) state[4] |= 0x01;
        if (s.HatX < -0.5f) state[4] |= 0x08;
        if (s.HatX > 0.5f) state[4] |= 0x04;
        if (s.Lb) state[4] |= 0x40;
        if (s.Lt > 0.5f) state[4] |= 0x80;

        WriteStick(state[5..8], s.LsX, s.LsY);
        WriteStick(state[8..11], s.RsX, s.RsY);
        state[11] = 0; // vibration code
    }

    private static void WriteStick(Span<byte> dest, float x, float y)
    {
        // Switch reports 12-bit axes with 2048 as neutral. Raw Y increases
        // upward; SDL inverts it internally to its down-positive convention.
        var rx = (int)Math.Round((Math.Clamp(x, -1, 1) + 1) * 0.5 * 4095);
        var ry = (int)Math.Round((1 - Math.Clamp(y, -1, 1)) * 0.5 * 4095);
        dest[0] = (byte)(rx & 0xFF);
        dest[1] = (byte)(((rx >> 8) & 0x0F) | ((ry & 0x0F) << 4));
        dest[2] = (byte)((ry >> 4) & 0xFF);
    }

    private static void WriteImuSample(Span<byte> dest, ControllerState s)
    {
        // SDL shuffles Switch IMU axes to match the PlayStation convention:
        //   outX = -rawY, outY = rawZ, outZ = -rawX.
        // Invert that mapping so SDL receives the same vector as the PS4 path.
        var ax = ToInt16(-s.AccelZ * AccelScale);
        var ay = ToInt16(-s.AccelX * AccelScale);
        var az = ToInt16(s.AccelY * AccelScale);
        var gx = ToInt16(-s.GyroZ * GyroScale);
        var gy = ToInt16(-s.GyroX * GyroScale);
        var gz = ToInt16(s.GyroY * GyroScale);

        BinaryPrimitives.WriteInt16LittleEndian(dest, ax);
        BinaryPrimitives.WriteInt16LittleEndian(dest[2..], ay);
        BinaryPrimitives.WriteInt16LittleEndian(dest[4..], az);
        BinaryPrimitives.WriteInt16LittleEndian(dest[6..], gx);
        BinaryPrimitives.WriteInt16LittleEndian(dest[8..], gy);
        BinaryPrimitives.WriteInt16LittleEndian(dest[10..], gz);
    }

    private static short ToInt16(double value) =>
        (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);

    private static void FillSpi(Span<byte> dest, uint address, int length)
    {
        var count = Math.Min(length, dest.Length);
        if (count <= 0) return;

        switch (address)
        {
            case 0x8010: // user stick calibration: 0xFF magic means "not set"
            case 0x603D: // factory stick calibration: 0xFF values use SDL defaults
                dest[..count].Fill(0xFF);
                break;
            default:
                // IMU calibration (0x6020 / 0x8026) and unknown reads: zeros.
                dest[..count].Clear();
                break;
        }
    }

    private static void DecodeRumble(ReadOnlySpan<byte> data, Action<ushort, ushort>? rumble)
    {
        if (rumble is null || data.Length < 4) return;

        // One 4-byte Switch rumble group:
        //   [0] high-frequency low byte, [1] high amplitude,
        //   [2] low-frequency + low amplitude high bit, [3] low amplitude.
        // Neutral is 00 01 40 40. SDL writes the same value to both motors.
        var high = ((data[0] & 0x01) << 8) | data[1];
        var low = ((data[2] & 0x80) << 1) | data[3];
        var highAmplitude = Math.Max(0, high - 1);
        var lowAmplitude = Math.Max(0, low - 0x40);

        var weak = (ushort)Math.Clamp(highAmplitude * 65535 / 200, 0, 65535);
        var strong = (ushort)Math.Clamp(lowAmplitude * 65535 / 0x72, 0, 65535);
        rumble(strong, weak);
    }
}
