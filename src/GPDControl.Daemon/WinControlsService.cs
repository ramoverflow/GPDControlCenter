using System.Globalization;
using System.Runtime.InteropServices;
using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class WinControlsService
{
    private const int VendorId = 0x2F24;
    private const int ProductId = 0x0135;
    private const nuint HidIocGetFeature64 = 0xC0404807;
    private const nuint HidIocSetFeature33 = 0xC0214806;
    private const int OReadWrite = 2;
    private const int OCloexec = 0x80000;

    private static readonly Dictionary<string, ushort> ActionMap = new()
    {
        ["none"] = 0x00,
        ["a"] = 0x04, ["b"] = 0x05, ["c"] = 0x06, ["d"] = 0x07, ["e"] = 0x08, ["f"] = 0x09,
        ["g"] = 0x0A, ["h"] = 0x0B, ["i"] = 0x0C, ["j"] = 0x0D, ["k"] = 0x0E, ["l"] = 0x0F,
        ["m"] = 0x10, ["n"] = 0x11, ["o"] = 0x12, ["p"] = 0x13, ["q"] = 0x14, ["r"] = 0x15,
        ["s"] = 0x16, ["t"] = 0x17, ["u"] = 0x18, ["v"] = 0x19, ["w"] = 0x1A, ["x"] = 0x1B,
        ["y"] = 0x1C, ["z"] = 0x1D,
        ["1"] = 0x1E, ["2"] = 0x1F, ["3"] = 0x20, ["4"] = 0x21, ["5"] = 0x22,
        ["6"] = 0x23, ["7"] = 0x24, ["8"] = 0x25, ["9"] = 0x26, ["0"] = 0x27,
        ["enter"] = 0x28, ["escape"] = 0x29, ["backspace"] = 0x2A, ["tab"] = 0x2B,
        ["space"] = 0x2C, ["minus"] = 0x2D, ["equal"] = 0x2E, ["semicolon"] = 0x33,
        ["apostrophe"] = 0x34, ["grave"] = 0x35, ["comma"] = 0x36, ["dot"] = 0x37,
        ["slash"] = 0x38, ["capslock"] = 0x39,
        ["f1"] = 0x3A, ["f2"] = 0x3B, ["f3"] = 0x3C, ["f4"] = 0x3D, ["f5"] = 0x3E,
        ["f6"] = 0x3F, ["f7"] = 0x40, ["f8"] = 0x41, ["f9"] = 0x42, ["f10"] = 0x43,
        ["f11"] = 0x44, ["f12"] = 0x45, ["sysrq"] = 0x46, ["scrolllock"] = 0x47,
        ["pause"] = 0x48, ["insert"] = 0x49, ["home"] = 0x4A, ["pageup"] = 0x4B,
        ["delete"] = 0x4C, ["end"] = 0x4D, ["pagedown"] = 0x4E, ["right"] = 0x4F,
        ["left"] = 0x50, ["down"] = 0x51, ["up"] = 0x52, ["numlock"] = 0x53,
        ["leftctrl"] = 0xE0, ["leftshift"] = 0xE1, ["leftalt"] = 0xE2, ["leftmeta"] = 0xE3,
        ["rightctrl"] = 0xE4, ["rightshift"] = 0xE5, ["rightalt"] = 0xE6, ["rightmeta"] = 0xE7,
        ["mouse_wheelup"] = 0xE8, ["mouse_wheeldown"] = 0xE9, ["mouse_left"] = 0xEA,
        ["mouse_right"] = 0xEB, ["mouse_middle"] = 0xEC, ["mouse_fast"] = 0xED,
        ["f13"] = 0x68, ["f14"] = 0x69, ["f15"] = 0x6A, ["f16"] = 0x6B, ["f17"] = 0x6C,
        ["f18"] = 0x6D, ["f19"] = 0x6E, ["f20"] = 0x6F, ["f21"] = 0x70, ["f22"] = 0x71,
    };

    private static readonly Dictionary<string, int> ButtonOffsets = new()
    {
        ["dpad_up"] = 0, ["dpad_down"] = 2, ["dpad_left"] = 4, ["dpad_right"] = 6,
        ["a"] = 8, ["b"] = 10, ["x"] = 12, ["y"] = 14,
        ["ls_up"] = 16, ["ls_down"] = 18, ["ls_left"] = 20, ["ls_right"] = 22,
        ["ls"] = 24, ["rs"] = 26, ["start"] = 28, ["select"] = 30, ["menu"] = 32,
        ["lb"] = 34, ["rb"] = 36, ["lt"] = 38, ["rt"] = 40,
        ["extra_l1"] = 50, ["extra_l2"] = 52, ["extra_l3"] = 54, ["extra_l4"] = 56,
        ["extra_r1"] = 58, ["extra_r2"] = 60, ["extra_r3"] = 62, ["extra_r4"] = 64,
    };

    private static readonly Dictionary<string, int> DelayOffsets = new()
    {
        ["extra_l1"] = 80, ["extra_l2"] = 82, ["extra_l3"] = 84, ["extra_l4"] = 86,
        ["extra_r1"] = 88, ["extra_r2"] = 90, ["extra_r3"] = 92, ["extra_r4"] = 94,
    };

    private static readonly Dictionary<string, int> DeadzoneOffsets = new()
    {
        ["ls_boundary"] = 72, ["ls_center"] = 73, ["rs_boundary"] = 74, ["rs_center"] = 75,
    };

    private static readonly Dictionary<string, string> DefaultButtons = new()
    {
        ["dpad_up"] = "mouse_wheelup", ["dpad_down"] = "mouse_wheeldown",
        ["dpad_left"] = "home", ["dpad_right"] = "end",
        ["a"] = "down", ["b"] = "right", ["x"] = "left", ["y"] = "up",
        ["ls_up"] = "w", ["ls_down"] = "s", ["ls_left"] = "a", ["ls_right"] = "d",
        ["ls"] = "space", ["rs"] = "enter", ["start"] = "none", ["select"] = "none", ["menu"] = "none",
    };

    private static readonly Dictionary<string, string> PhawxButtons = new()
    {
        ["dpad_up"] = "up", ["dpad_down"] = "down", ["dpad_left"] = "left", ["dpad_right"] = "right",
        ["a"] = "space", ["b"] = "leftctrl", ["x"] = "z", ["y"] = "leftalt",
        ["ls_up"] = "w", ["ls_down"] = "s", ["ls_left"] = "a", ["ls_right"] = "d",
        ["ls"] = "leftshift", ["rs"] = "enter", ["start"] = "escape", ["select"] = "enter", ["menu"] = "none",
    };

    private static readonly Dictionary<string, string> TriggerGpd = new()
    {
        ["lb"] = "mouse_left", ["rb"] = "mouse_right", ["lt"] = "mouse_middle", ["rt"] = "mouse_fast",
    };

    private static readonly Dictionary<string, string> TriggerClicks = new()
    {
        ["lb"] = "mouse_middle", ["rb"] = "mouse_fast", ["lt"] = "mouse_right", ["rt"] = "mouse_left",
    };

    private readonly StateHub _hub;
    private readonly ConfigStore _config;
    private readonly object _gate = new();
    private readonly string _backupPath;

    public WinControlsService(StateHub hub, ConfigStore config)
    {
        _hub = hub;
        _config = config;
        _backupPath = Path.Combine(ProtocolInfo.StateDirectory, "wincontrols-backup.bin");
        try { Directory.CreateDirectory(ProtocolInfo.StateDirectory); } catch { }
    }

    public void Initialize()
    {
        try
        {
            var result = ReadFromDevice();
            if (result is null)
            {
                SetState(new WinControlsState
                {
                    Available = false,
                    Status = "unavailable",
                    LastError = "WinControls HID device not found"
                });
                Logger.Warn("WinControls: device not found.");
                return;
            }

            var (fw, cfg) = result.Value;
            var supportsRgb = fw.Contains("K4", StringComparison.Ordinal);
            SetState(new WinControlsState
            {
                Available = true,
                Firmware = fw,
                ConfigLoaded = cfg.Length >= 96,
                SupportsRgb = supportsRgb,
                BackupAvailable = File.Exists(_backupPath),
                Status = "ready"
            });
            Logger.Info($"WinControls: firmware {fw}, RGB {(supportsRgb ? "supported" : "not exposed by this firmware")}.");

            if (!File.Exists(_backupPath))
            {
                try
                {
                    File.WriteAllBytes(_backupPath, cfg);
                    Logger.Info($"WinControls backup saved: {_backupPath}");
                }
                catch (Exception ex) { Logger.Warn($"WinControls backup failed: {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            SetState(new WinControlsState
            {
                Available = false,
                Status = "error",
                LastError = ex.Message
            });
            Logger.Error($"WinControls init failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The EC keeps its 256-byte WinControls config across reboots, including
    /// anything the Windows tool wrote. If the rear-button slots no longer
    /// match the saved Linux config, restore the F20/F21 trigger keys before
    /// the controller pipeline starts. A Windows gamepad-action mapping would
    /// otherwise pulse the physical pad and bypass the daemon's latch.
    /// </summary>
    public void ReconcileBackButtons()
    {
        try
        {
            // Never auto-write hardware on an unsupported GPD model.
            if (!_hub.Device.Supported) return;
            var wc = _config.Snapshot().WinControls;
            if (wc is null) return;
            var read = ReadFromDevice();
            if (read is null) return;
            if (!BackButtonsDiffer(read.Value.Cfg, wc)) return;
            Logger.Info("WinControls: rear-button config differs from saved settings; restoring triggers.");
            Apply(wc);
        }
        catch (Exception ex)
        {
            Logger.Warn($"WinControls rear-button reconcile failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The slider enforces 0-100% in software, so the EC vibration gain must
    /// stay at maximum. Older configs wrote Off/Medium/High presets to byte 66;
    /// bring the device back to maximum gain once at startup without touching
    /// the diagnose path.
    /// </summary>
    public void ReconcileVibrationGain()
    {
        try
        {
            if (!_hub.Device.Supported) return;
            var wc = _config.Snapshot().WinControls;
            if (wc is null) return;
            var read = ReadFromDevice();
            if (read is null) return;
            if (read.Value.Cfg[66] == 2) return;
            Logger.Info("WinControls: vibration gain differs from software-controlled maximum; restoring config.");
            Apply(wc);
        }
        catch (Exception ex)
        {
            Logger.Warn($"WinControls vibration reconcile failed: {ex.Message}");
        }
    }

    private static bool BackButtonsDiffer(byte[] cfg, WinControlsConfig wc) =>
        BackButtonDiffers(cfg, left: true, wc.L4Target, wc) ||
        BackButtonDiffers(cfg, left: false, wc.R4Target, wc);

    private static bool BackButtonDiffers(byte[] cfg, bool left, BackButtonTarget target, WinControlsConfig wc)
    {
        if (target == BackButtonTarget.Unchanged) return false;
        var action = BackButtonAction(target, left, wc);
        if (action == 0) return false;

        var actionOffset = left ? ButtonOffsets["extra_l1"] : ButtonOffsets["extra_r1"];
        var delayOffset = left ? DelayOffsets["extra_l1"] : DelayOffsets["extra_r1"];
        for (var slot = 0; slot < 4; slot++)
        {
            var expectedAction = slot == 0 ? action : (ushort)0;
            var ofs = actionOffset + slot * 2;
            if (cfg[ofs] != (byte)(expectedAction & 0xFF) ||
                cfg[ofs + 1] != (byte)(expectedAction >> 8))
                return true;

            var expectedDelay = slot == 3 ? 25 : 0;
            var delayOfs = delayOffset + slot * 2;
            if (cfg[delayOfs] != (byte)(expectedDelay & 0xFF) || cfg[delayOfs + 1] != 0)
                return true;
        }
        return false;
    }

    public WinControlsState Apply(WinControlsConfig cfg)
    {
        lock (_gate)
        {
            try
            {
                var read = ReadFromDevice();
                if (read is null)
                {
                    var s = new WinControlsState { Available = false, Status = "error", LastError = "WinControls device not found" };
                    SetState(s);
                    return s;
                }

                var (fw, original) = read.Value;
                var supportsRgb = fw.Contains("K4", StringComparison.Ordinal);
                var next = (byte[])original.Clone();

                if (cfg.MouseMode == MouseMode.Mouse) ApplyButtons(next, DefaultButtons);
                else if (cfg.MouseMode == MouseMode.Wasd) ApplyButtons(next, PhawxButtons);

                if (cfg.Triggers == TriggerMode.Gpd) ApplyButtons(next, TriggerGpd);
                else if (cfg.Triggers == TriggerMode.MouseClicks) ApplyButtons(next, TriggerClicks);

                ApplyBackButton(next, left: true, cfg.L4Target, cfg);
                ApplyBackButton(next, left: false, cfg.R4Target, cfg);
                Logger.Info($"WinControls: back buttons L4={cfg.L4Target}, R4={cfg.R4Target}.");

                // Keep the EC vibration gain at maximum and enforce the
                // 0-100% strength in software. This lets the slider preview
                // and in-game rumble share the same fine-grained amplitude
                // without writing/restarting the EC on every slider move.
                next[66] = 2;
                next[67] = 0;

                if (cfg.CustomDeadzones)
                {
                    next[DeadzoneOffsets["ls_center"]] = (byte)(sbyte)Math.Clamp(cfg.LeftCenter, -10, 10);
                    next[DeadzoneOffsets["ls_boundary"]] = (byte)(sbyte)Math.Clamp(cfg.LeftBoundary, -10, 10);
                    next[DeadzoneOffsets["rs_center"]] = (byte)(sbyte)Math.Clamp(cfg.RightCenter, -10, 10);
                    next[DeadzoneOffsets["rs_boundary"]] = (byte)(sbyte)Math.Clamp(cfg.RightBoundary, -10, 10);
                }

                if (supportsRgb)
                {
                    // Only Win 4 firmware exposes the shoulder LED fields in this protocol.
                    next[68] = cfg.RgbMode switch
                    {
                        RgbMode.Off => (byte)0,
                        RgbMode.Solid => (byte)1,
                        RgbMode.Pulse => (byte)0x11,
                        RgbMode.Rainbow => (byte)0x21,
                        _ => (byte)0
                    };
                    var rgb = HsvToRgb(cfg.RgbHue, 100, cfg.RgbBrightness);
                    next[69] = rgb.R;
                    next[70] = rgb.G;
                    next[71] = rgb.B;
                }

                if (original.AsSpan().SequenceEqual(next))
                {
                    var s = new WinControlsState
                    {
                        Available = true,
                        Firmware = fw,
                        ConfigLoaded = true,
                        SupportsRgb = supportsRgb,
                        BackupAvailable = File.Exists(_backupPath),
                        Status = "ready"
                    };
                    SetState(s);
                    return s;
                }

                WriteToDevice(fw, next);
                var ok = new WinControlsState
                {
                    Available = true,
                    Firmware = fw,
                    ConfigLoaded = true,
                    SupportsRgb = supportsRgb,
                    BackupAvailable = File.Exists(_backupPath),
                    Status = "applied",
                    LastError = null
                };
                SetState(ok);
                return ok;
            }
            catch (Exception ex)
            {
                Logger.Error($"WinControls apply failed: {ex.Message}");
                var s = new WinControlsState
                {
                    Available = true,
                    Status = "error",
                    LastError = ex.Message,
                    BackupAvailable = File.Exists(_backupPath)
                };
                SetState(s);
                return s;
            }
        }
    }

    public WinControlsState Reset()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_backupPath))
                    return new WinControlsState { Available = true, Status = "error", LastError = "No backup available" };
                var cfg = File.ReadAllBytes(_backupPath);
                var read = ReadFromDevice();
                if (read is null)
                    return new WinControlsState { Available = false, Status = "error", LastError = "WinControls device not found" };
                WriteToDevice(read.Value.Fw, cfg);
                var s = new WinControlsState
                {
                    Available = true,
                    Firmware = read.Value.Fw,
                    ConfigLoaded = true,
                    BackupAvailable = true,
                    Status = "restored"
                };
                SetState(s);
                return s;
            }
            catch (Exception ex)
            {
                Logger.Error($"WinControls restore failed: {ex.Message}");
                return new WinControlsState { Available = true, Status = "error", LastError = ex.Message };
            }
        }
    }

    private void ApplyButtons(byte[] cfg, Dictionary<string, string> buttons)
    {
        foreach (var (name, action) in buttons)
        {
            if (!ButtonOffsets.TryGetValue(name, out var ofs)) continue;
            if (!ActionMap.TryGetValue(action, out var value)) continue;
            cfg[ofs] = (byte)(value & 0xFF);
            cfg[ofs + 1] = (byte)(value >> 8);
        }
    }

    /// <summary>
    /// Writes one rear button. The EC exposes each rear button as a four-slot
    /// macro chain; slot 1 carries the action and slot 4's delay is the macro
    /// start time. Clear the unused slots so an old macro cannot fire too.
    /// </summary>
    private static void ApplyBackButton(byte[] cfg, bool left, BackButtonTarget target, WinControlsConfig wc)
    {
        if (target == BackButtonTarget.Unchanged) return;

        var action = BackButtonAction(target, left, wc);
        if (action == 0) return;

        var actionOffset = left ? ButtonOffsets["extra_l1"] : ButtonOffsets["extra_r1"];
        var delayOffset = left ? DelayOffsets["extra_l1"] : DelayOffsets["extra_r1"];
        for (var slot = 0; slot < 4; slot++)
        {
            var value = slot == 0 ? action : (ushort)0;
            var ofs = actionOffset + slot * 2;
            cfg[ofs] = (byte)(value & 0xFF);
            cfg[ofs + 1] = (byte)(value >> 8);

            var delay = slot == 3 ? 25 : 0;
            var delayOfs = delayOffset + slot * 2;
            cfg[delayOfs] = (byte)(delay & 0xFF);
            cfg[delayOfs + 1] = 0;
        }
    }

    private static ushort BackButtonAction(BackButtonTarget target, bool left, WinControlsConfig wc) => target switch
    {
        BackButtonTarget.Unchanged => 0,
        BackButtonTarget.SystemKeys => ActionMap[left ? "sysrq" : "pause"],
        BackButtonTarget.Independent => ActionMap[left ? "f20" : "f21"],
        // The GPD EC treats F13-F24 as its own Fn hotkey layer (F14 opens
        // Settings, F20/F21 toggle mic/touchpad). Use neutral modifiers as
        // internal triggers; ControllerPipeline grabs the vendor keyboard
        // interface so they never reach the desktop. Gamepad actions are
        // synthesized from these triggers. If custom WinControls keyboard
        // mappings are enabled, keep F20/F21 because event5 cannot be grabbed.
        _ when wc.MouseMode == MouseMode.Unchanged && wc.Triggers == TriggerMode.Unchanged
            => ActionMap[left ? "rightctrl" : "rightshift"],
        _ => ActionMap[left ? "f20" : "f21"]
    };

    private (string Fw, byte[] Cfg)? ReadFromDevice()
    {
        var path = Sysfs.FindHidraw(VendorId, ProductId, "/input2") ?? Sysfs.FindHidraw(VendorId, ProductId);
        if (path is null) return null;
        var fd = Native.open(path, OReadWrite | OCloexec);
        if (fd < 0) return null;
        try
        {
            var fw = ReadInitial(fd);
            if (fw is null) return null;
            var cfg = new List<byte>(256);
            for (var i = 0; i < 4; i++)
            {
                SetFeature(fd, Command(0x11, (byte)i));
                Thread.Sleep(50);
                var page = GetFeature(fd);
                if (page is null || page.Length < 64) return null;
                cfg.AddRange(page);
            }
            SetFeature(fd, Command(0x12));
            Thread.Sleep(50);
            var verify = GetFeature(fd);
            if (verify is null) return null;
            if (!CheckVersion(verify, out var fw2) || fw2 != fw) return null;
            var hash = BitConverter.ToInt32(verify, 24);
            var sum = cfg.Sum(b => (int)b);
            if (hash != sum)
            {
                Logger.Warn($"WinControls checksum mismatch: device {hash:x}, computed {sum:x}");
                return null;
            }
            return (fw, cfg.ToArray());
        }
        finally
        {
            Native.close(fd);
        }
    }

    private static string? ReadInitial(int fd)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            SetFeature(fd, Command(0x10));
            Thread.Sleep(50);
            var res = GetFeature(fd);
            if (res is not null && CheckVersion(res, out var fw)) return fw;
            Thread.Sleep(100);
        }
        return null;
    }

    private static bool CheckVersion(byte[] res, out string fw)
    {
        fw = "";
        if (res.Length < 13 || res[8] != 0xAA) return false;
        var gmMajor = res[9];
        var gmMinor = res[10];
        var extMajor = res[11];
        var extMinor = res[12];
        fw = $"X{gmMajor}{gmMinor:X2}K{extMajor}{extMinor:X2}";
        if (gmMajor == 3 && gmMinor <= 0x15) return true;
        if (gmMajor == 4 && gmMinor <= 0x09) return true;
        if (gmMajor == 5 && gmMinor <= 0x10) return true;
        return false;
    }

    private static void WriteToDevice(string fw, byte[] cfg)
    {
        var path = Sysfs.FindHidraw(VendorId, ProductId, "/input2") ?? Sysfs.FindHidraw(VendorId, ProductId)
                   ?? throw new InvalidOperationException("WinControls device not found");
        var fd = Native.open(path, OReadWrite | OCloexec);
        if (fd < 0) throw new InvalidOperationException("Could not open WinControls device");
        try
        {
            SetFeature(fd, Command(0x21));
            Thread.Sleep(50);
            var res = GetFeature(fd);
            if (res is null || !CheckVersion(res, out var fwNow) || fwNow != fw)
                throw new InvalidOperationException("WinControls did not enter write mode");

            for (var i = 0; i < 8; i++)
            {
                var payload = new byte[16];
                Array.Copy(cfg, i * 16, payload, 0, 16);
                SetFeature(fd, Command(0x21, (byte)i, payload));
                Thread.Sleep(50);
            }

            SetFeature(fd, Command(0x22));
            Thread.Sleep(50);
            res = GetFeature(fd);
            if (res is null || !CheckVersion(res, out var fw2) || fw2 != fw)
                throw new InvalidOperationException("WinControls write verification failed");
            var hash = BitConverter.ToInt32(res, 24);
            var sum = cfg.Sum(b => (int)b);
            if (hash != sum)
                throw new InvalidOperationException($"WinControls checksum mismatch: device {hash:x}, computed {sum:x}");

            SetFeature(fd, Command(0x23));
            Logger.Info("WinControls config committed; device will restart.");
        }
        finally
        {
            Native.close(fd);
        }
        Thread.Sleep(1500);
    }

    private static byte[] Command(byte cid, byte ofs = 0, byte[]? payload = null)
    {
        var buf = new byte[33];
        buf[0] = 0x01;
        buf[1] = 0xA5;
        buf[2] = cid;
        buf[3] = 0x5A;
        buf[4] = (byte)(0xFF ^ cid);
        buf[5] = 0x00;
        buf[6] = ofs;
        buf[7] = 0x00;
        if (payload is not null) Array.Copy(payload, 0, buf, 8, Math.Min(payload.Length, 25));
        return buf;
    }

    private static bool SetFeature(int fd, byte[] buf)
    {
        unsafe
        {
            fixed (byte* p = buf)
                return Native.ioctl(fd, HidIocSetFeature33, (nint)p) >= 0;
        }
    }

    private static byte[]? GetFeature(int fd)
    {
        var buf = new byte[64];
        buf[0] = 0x01;
        unsafe
        {
            fixed (byte* p = buf)
            {
                var r = Native.ioctl(fd, HidIocGetFeature64, (nint)p);
                if (r < 0) return null;
            }
        }
        return buf;
    }

    private static (byte R, byte G, byte B) HsvToRgb(int hue, int saturation, int value)
    {
        var h = (hue % 360 + 360) % 360 / 60.0;
        var s = saturation / 100.0;
        var v = value / 100.0;
        var c = v * s;
        var x = c * (1 - Math.Abs(h % 2 - 1));
        var m = v - c;
        (double r, double g, double b) = h switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        return ((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    private void SetState(WinControlsState s)
    {
        lock (_gate) _hub.SetWinControls(s);
    }

    private static class Native
    {
        [DllImport("libc", SetLastError = true)]
        public static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

        [DllImport("libc", SetLastError = true)]
        public static extern int close(int fd);

        [DllImport("libc", SetLastError = true)]
        public static extern int ioctl(int fd, nuint request, nint arg);
    }
}
