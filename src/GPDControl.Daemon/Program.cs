using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using GPDControl.Daemon.Controllers;
using GPDControl.Protocol;

namespace GPDControl.Daemon;

public static class Program
{
    private static FileStream? _lock;

    public static int Main(string[] args)
    {
        if (args.Contains("--version"))
        {
            Console.WriteLine($"gpd-daemon {ProtocolInfo.AppVersion}");
            return 0;
        }
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine("""
                GPD Control Center daemon
                  gpd-daemon                 run as a service
                  gpd-daemon --diagnose      run hardware checks and exit
                  gpd-daemon --reset-hardware reset fan to auto and clean IMU trigger
                  gpd-daemon --restore-pad   make the built-in gamepad visible to SDL again
                  gpd-daemon --version       print version
                """);
            return 0;
        }

        Logger.Level = Environment.GetEnvironmentVariable("GPDCC_LOG") ?? "info";

        if (args.Contains("--restore-pad"))
        {
            PhysicalPadHider.Restore(force: true);
            Console.WriteLine("Physical gamepad restored.");
            if (!args.Contains("--reset-hardware")) return 0;
        }

        if (args.Contains("--reset-hardware"))
        {
            FanService.ResetToAuto();
            Console.WriteLine("Hardware reset: fan auto.");
            return 0;
        }

        if (args.Contains("--diagnose"))
        {
            var diagStore = new ConfigStore();
            var diagHub = new StateHub(diagStore);
            var diagBrightness = new BrightnessService(diagHub);
            var diagWc = new WinControlsService(diagHub, diagStore);
            diagWc.Initialize();
            using var diagCts = new CancellationTokenSource();
            var diagTdp = new TdpService(diagHub, diagStore, diagCts.Token);
            var diagFan = new FanService(diagHub, diagStore, diagCts.Token);
            var diagController = new ControllerService(diagHub, diagStore, diagCts.Token);
            var diagIpc = new IpcServer(diagHub, diagStore, diagTdp, diagFan, diagWc, diagController, diagBrightness, diagCts.Token);
            var diag = new DiagnosticsService(diagHub, diagIpc);
            var report = diag.Run();
            foreach (var item in report.Items)
                Console.WriteLine($"{(item.Ok ? "OK  " : "FAIL")} {item.Name}: {item.Detail}");
            return report.AllOk ? 0 : 2;
        }

        try
        {
            Directory.CreateDirectory(ProtocolInfo.StateDirectory);
            Directory.CreateDirectory("/run/gpd-control-center");
            var lockPath = Path.Combine(ProtocolInfo.StateDirectory, "daemon.lock");
            _lock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            _lock.SetLength(0);
            var pid = Encoding.ASCII.GetBytes(Environment.ProcessId.ToString());
            _lock.Write(pid);
            _lock.Flush();
        }
        catch (Exception ex)
        {
            Logger.Error($"Could not acquire daemon lock: {ex.Message}");
            return 1;
        }

        using var cts = new CancellationTokenSource();
        using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; cts.Cancel(); });
        using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; cts.Cancel(); });

        Logger.Info($"GPD Control Center daemon {ProtocolInfo.AppVersion} starting.");
        Logger.Info($"Device: {Sysfs.Read("/sys/devices/virtual/dmi/id/product_name")} / kernel {Sysfs.Kernel}");

        var config = new ConfigStore();
        var state = new StateHub(config);
        var brightness = new BrightnessService(state);
        var winControls = new WinControlsService(state, config);
        winControls.Initialize();
        winControls.ReconcileBackButtons();
        winControls.ReconcileVibrationGain();

        var tdp = new TdpService(state, config, cts.Token);
        var fan = new FanService(state, config, cts.Token);
        var controller = new ControllerService(state, config, cts.Token);
        var ipc = new IpcServer(state, config, tdp, fan, winControls, controller, brightness, cts.Token);
        ipc.Diagnostics = new DiagnosticsService(state, ipc);

        // Clear any hide flag left by a killed daemon. The controller pipeline
        // hides the pad again as soon as the virtual controller exists.
        PhysicalPadHider.Restore(force: true);

        var threads = new List<(string Name, Thread Thread)>();
        void Start(string name, Action action)
        {
            var t = new Thread(() => action()) { IsBackground = true, Name = name };
            threads.Add((name, t));
            t.Start();
        }

        var noTdp = args.Contains("--no-tdp") || Environment.GetEnvironmentVariable("GPDCC_NO_TDP") == "1";
        var noFan = args.Contains("--no-fan") || Environment.GetEnvironmentVariable("GPDCC_NO_FAN") == "1";
        var noController = args.Contains("--no-controller") || Environment.GetEnvironmentVariable("GPDCC_NO_CONTROLLER") == "1";
        Start("monitoring", new MonitoringService(state, cts.Token).Run);
        if (!noTdp) Start("tdp", tdp.Run);
        else Logger.Warn("TDP service disabled by command line.");
        if (!noFan) Start("fan", fan.Run);
        else Logger.Warn("Fan service disabled by command line.");
        if (!noController) Start("controller", controller.Run);
        else Logger.Warn("Controller service disabled by command line.");

        try
        {
            ipc.Start();
        }
        catch (Exception ex)
        {
            Logger.Error($"IPC failed to start: {ex.Message}");
        }

        cts.Token.WaitHandle.WaitOne();
        Logger.Info("Shutting down.");
        cts.Cancel();
        foreach (var (name, t) in threads)
        {
            if (!t.Join(3000)) Logger.Warn($"Thread '{name}' did not stop in time.");
        }
        controller.Stop();
        FanService.ResetToAuto();
        ipc.Stop();
        try { _lock?.Dispose(); } catch { }
        Logger.Info("Daemon stopped.");
        return 0;
    }
}
