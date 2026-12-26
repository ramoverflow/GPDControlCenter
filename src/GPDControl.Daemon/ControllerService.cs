using GPDControl.Daemon.Controllers;
using GPDControl.Protocol;

namespace GPDControl.Daemon;

/// <summary>
/// Supervisor for the physical GPD controller pipeline. Restarts the pipeline
/// after configuration changes, suspend/resume, or device re-enumeration.
/// </summary>
public sealed class ControllerService
{
    private readonly StateHub _hub;
    private readonly ConfigStore _config;
    private readonly CancellationToken _ct;
    public GyroState Gyro { get; } = new();
    private CancellationTokenSource? _current;
    private readonly VibrationPreviewService _vibrationPreview = new();
    private EvdevDevice? _disabledBackSuppressor;
    private ControllerStatus _status = new() { State = "starting" };

    public ControllerService(StateHub hub, ConfigStore config, CancellationToken ct)
    {
        _hub = hub;
        _config = config;
        _ct = ct;
    }

    public ControllerStatus Status => _status;

    public void Run()
    {
        Logger.Info("Controller service starting.");
        while (!_ct.IsCancellationRequested)
        {
            var cfg = _config.Snapshot().Controller;
            if (cfg.Mode == ControllerMode.Disabled)
            {
                Gyro.Set(null);
                var pad = _hub.PadInput;
                if (pad.Buttons != PadButtons.None || pad.L4Pressed || pad.R4Pressed)
                    _hub.SetPadInput(new PadInputState());
                UpdateDisabledBackSuppressor();
                SetStatus(new ControllerStatus { State = "disabled", Mode = cfg.Mode });
                _ct.WaitHandle.WaitOne(500);
                continue;
            }

            // The pipeline owns the event5 grab while the virtual pad runs.
            _disabledBackSuppressor?.Dispose();
            _disabledBackSuppressor = null;
            SetStatus(new ControllerStatus
            {
                State = "waiting",
                Mode = cfg.Mode,
                LastError = null
            });

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_ct);
            _current = linked;
            try
            {
                using var pipeline = new ControllerPipeline(_hub, _config, cfg, linked.Token, Gyro);
                pipeline.Run();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                var waiting = ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
                              ex.Message.Contains("Could not open physical gamepad", StringComparison.OrdinalIgnoreCase) ||
                              ex.Message.Contains("disconnected", StringComparison.OrdinalIgnoreCase) ||
                              ex.Message.Contains("re-enumerated", StringComparison.OrdinalIgnoreCase);
                SetStatus(new ControllerStatus
                {
                    State = waiting ? "waiting" : "error",
                    Mode = cfg.Mode,
                    LastError = ex.Message
                });
                Logger.Warn($"Controller: {(waiting ? "waiting" : "error")}: {ex.Message}");
            }
            finally
            {
                _current = null;
                if (linked.IsCancellationRequested && !_ct.IsCancellationRequested)
                    Logger.Info("Controller: restart requested.");
            }

            if (!_ct.IsCancellationRequested)
                _ct.WaitHandle.WaitOne(700);
        }
        _disabledBackSuppressor?.Dispose();
        _disabledBackSuppressor = null;
        SetStatus(new ControllerStatus { State = "stopped" });
    }

    /// <summary>
    /// While the virtual pad is disabled there is no pipeline to own the
    /// event5 grab, but the EC may still hold RightCtrl/RightShift triggers.
    /// Grab and drain the vendor keyboard interface so they cannot leak into
    /// the desktop as modifier keys.
    /// </summary>
    private void UpdateDisabledBackSuppressor()
    {
        var wc = _config.Snapshot().WinControls;
        var needed = wc is not null && ControllerPipeline.ShouldGrabBackButtons(wc);
        if (!needed)
        {
            _disabledBackSuppressor?.Dispose();
            _disabledBackSuppressor = null;
            return;
        }

        if (_disabledBackSuppressor is null)
        {
            var path = ControllerPipeline.FindBackButtons();
            if (path is null) return;
            _disabledBackSuppressor = EvdevDevice.Open(path, grab: true);
            if (_disabledBackSuppressor is not null)
                Logger.Info($"Controller: rear-button triggers suppressed while disabled ({path}).");
        }
        _disabledBackSuppressor?.ReadEvents(_ => { });
        if (_disabledBackSuppressor?.Disconnected == true)
        {
            _disabledBackSuppressor.Dispose();
            _disabledBackSuppressor = null;
        }
    }

    public void Restart()
    {
        try { _current?.Cancel(); } catch { }
    }

    public bool PreviewVibration(int strength, int durationMs = 350)
        => _vibrationPreview.Preview(strength, durationMs);

    public void Stop()
    {
        try { _current?.Cancel(); } catch { }
        _vibrationPreview.Dispose();
    }

    private void SetStatus(ControllerStatus s)
    {
        _status = s;
        _hub.SetController(s);
    }
}
