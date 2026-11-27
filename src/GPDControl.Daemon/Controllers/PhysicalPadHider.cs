using System.Diagnostics;

namespace GPDControl.Daemon.Controllers;

/// <summary>
/// Hides the built-in Xbox 360 pad from SDL while a virtual controller is
/// active. The packaged udev rule checks <see cref="FlagPath"/>, clears
/// ID_INPUT_JOYSTICK and sets ID_CLASS=gpdcc-hidden for the physical USB
/// device only. The daemon still owns the device node and keeps reading it
/// directly through evdev; no permissions are changed.
/// </summary>
public static class PhysicalPadHider
{
    private const string FlagPath = "/run/gpd-control-center/controller-emulated";
    private static readonly object Gate = new();
    private static bool _hidden;

    /// <summary>Hide the physical pad and refresh udev for the connected device.</summary>
    public static void Hide() => Apply(hidden: true, force: false);

    /// <summary>Make the physical pad visible again.</summary>
    /// <param name="force">
    /// Refresh udev even when this process did not hide the device. Used on
    /// startup and shutdown to clear state left by a killed daemon.
    /// </param>
    public static void Restore(bool force = false) => Apply(hidden: false, force);

    private static void Apply(bool hidden, bool force)
    {
        lock (Gate)
        {
            if (!force && _hidden == hidden) return;
            _hidden = hidden;

            try
            {
                if (hidden)
                {
                    Directory.CreateDirectory("/run/gpd-control-center");
                    File.WriteAllText(FlagPath, "1");
                    Logger.Info("Controller: physical gamepad hidden from SDL.");
                }
                else if (File.Exists(FlagPath))
                {
                    File.Delete(FlagPath);
                    Logger.Info("Controller: physical gamepad restored for SDL.");
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Controller: could not update physical pad hide flag: {ex.Message}");
                return;
            }

            RefreshUdev();
        }
    }

    private static void RefreshUdev()
    {
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/udevadm")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("trigger");
            psi.ArgumentList.Add("--action=change");
            psi.ArgumentList.Add("--settle");
            psi.ArgumentList.Add("--subsystem-match=input");
            psi.ArgumentList.Add("--property-match=ID_VENDOR_ID=045e");
            psi.ArgumentList.Add("--property-match=ID_MODEL_ID=028e");

            using var process = Process.Start(psi);
            if (process is null)
            {
                Logger.Warn("Controller: could not start udevadm to refresh the physical pad.");
                return;
            }
            if (!process.WaitForExit(3000))
            {
                try { process.Kill(); } catch { }
                Logger.Warn("Controller: udevadm trigger timed out.");
                return;
            }
            if (process.ExitCode != 0)
                Logger.Warn($"Controller: udevadm trigger exited with {process.ExitCode}.");
        }
        catch (Exception ex)
        {
            Logger.Warn($"Controller: udevadm trigger failed: {ex.Message}");
        }
    }
}
