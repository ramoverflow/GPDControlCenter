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
                SetStatus(new ControllerStatus { State = "disabled", Mode = cfg.Mode });
                _ct.WaitHandle.WaitOne(500);
                continue;
            }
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
                              ex.Message.Contains("Could not open physical gamepad", StringComparison.OrdinalIgnoreCase);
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
        SetStatus(new ControllerStatus { State = "stopped" });
    }

    public void Restart()
    {
        try { _current?.Cancel(); } catch { }
    }

    public void Stop()
    {
        try { _current?.Cancel(); } catch { }
    }

    private void SetStatus(ControllerStatus s)
    {
        _status = s;
        _hub.SetController(s);
    }
}
