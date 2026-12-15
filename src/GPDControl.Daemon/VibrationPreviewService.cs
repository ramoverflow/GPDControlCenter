using GPDControl.Daemon.Controllers;

namespace GPDControl.Daemon;

/// <summary>
/// Plays a short physical rumble for the WinControls vibration slider. The
/// preview owns a separate non-grabbed evdev handle so it can run without
/// restarting the emulated controller, and it is cancelled and replaced when
/// the slider moves again.
/// </summary>
public sealed class VibrationPreviewService : IDisposable
{
    private readonly object _gate = new();
    private EvdevDevice? _device;
    private CancellationTokenSource? _cts;

    public bool Preview(int strength, int durationMs = 350)
    {
        strength = Math.Clamp(strength, 0, 100);
        durationMs = Math.Clamp(durationMs, 50, 1000);
        lock (_gate)
        {
            StopLocked();

            // Zero means the slider is explicitly off; stop any previous
            // preview and report success without touching the hardware.
            if (strength == 0) return true;

            var path = ControllerPipeline.FindGamepad();
            if (path is null)
            {
                Logger.Warn("Vibration preview: physical gamepad not found.");
                return false;
            }
            var device = EvdevDevice.Open(path, grab: false, writable: true);
            if (device is null)
            {
                Logger.Warn($"Vibration preview: could not open {path} for writing.");
                return false;
            }

            var amplitude = (ushort)Math.Clamp((int)Math.Round(strength * 65535 / 100.0), 0, ushort.MaxValue);
            if (!device.UploadRumble(amplitude, amplitude))
            {
                Logger.Warn($"Vibration preview: rumble upload/playback failed on {path}.");
                device.Dispose();
                return false;
            }

            var cts = new CancellationTokenSource();
            _device = device;
            _cts = cts;
            _ = Task.Run(() => StopAfterAsync(device, cts, durationMs));
            return true;
        }
    }

    private async Task StopAfterAsync(EvdevDevice device, CancellationTokenSource cts, int durationMs)
    {
        try { await Task.Delay(durationMs, cts.Token); }
        catch (OperationCanceledException) { return; }

        lock (_gate)
        {
            if (!ReferenceEquals(_device, device)) return;
            _cts?.Dispose();
            _cts = null;
            _device = null;
            try { device.StopRumble(); } catch { }
            try { device.Dispose(); } catch { }
        }
    }

    private void StopLocked()
    {
        var cts = _cts;
        _cts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            try { cts.Dispose(); } catch { }
        }
        var device = _device;
        _device = null;
        if (device is not null)
        {
            try { device.StopRumble(); } catch { }
            try { device.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        lock (_gate) StopLocked();
    }
}
