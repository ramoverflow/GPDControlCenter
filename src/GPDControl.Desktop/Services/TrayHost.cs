using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace GPDControl.Desktop.Services;

/// <summary>
/// Lightweight tray host process. It does not initialize Avalonia or any GPU
/// stack: it only owns the StatusNotifierItem/DBusMenu tray icon and spawns the
/// full UI as a child process (`--ui --control-stdin`). Hiding to the tray
/// terminates that child, so all window memory and VRAM are released.
/// </summary>
internal sealed class TrayHost
{
    private const int ExitCodeQuitApp = 42;
    private readonly string[] _args;
    private readonly string _socketPath;
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _exitSignal = new(false);
    private readonly CancellationTokenSource _cts = new();

    private TrayDbusService? _dbus;
    private Socket? _listener;
    private Process? _child;
    private bool _childHiding;
    private bool _exiting;

    private TrayHost(string[] args, string socketPath)
    {
        _args = args;
        _socketPath = socketPath;
    }

    public static int Run(string[] args)
    {
        var socketPath = SocketPath();
        // A second launcher (for example from the app grid while the tray
        // host is already running) just asks the host to show the window.
        if (File.Exists(socketPath))
        {
            try
            {
                using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                probe.Connect(new UnixDomainSocketEndPoint(socketPath));
                probe.Send(Encoding.UTF8.GetBytes("show\n"));
                return 0;
            }
            catch
            {
                try { File.Delete(socketPath); } catch { }
            }
        }

        var host = new TrayHost(args, socketPath);
        var exitCode = host.Run();
        GC.KeepAlive(host);
        return exitCode;
    }

    private int Run()
    {
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"tray host failed: {ex.Message}");
            // If the tray/DBus host cannot start, still show the window so the
            // application remains usable.
            try
            {
                var fallback = StartChildProcess();
                if (fallback is null) return 1;
                fallback.WaitForExit();
                return fallback.ExitCode == ExitCodeQuitApp ? ExitCodeQuitApp : 0;
            }
            catch
            {
                return 1;
            }
        }

        _exitSignal.Wait();
        GC.KeepAlive(this);
        return 0;
    }

    private void Start()
    {
        _dbus = new TrayDbusService(this, $"org.freedesktop.StatusNotifierItem-{Environment.ProcessId}-0");
        _dbus.ConnectAsync().GetAwaiter().GetResult();

        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
        _listener.Listen(8);
        _ = Task.Run(AcceptLoopAsync);

        var minimized = _args.Any(a => a is "--minimized" or "--tray" or "-m");
        if (!minimized) EnsureWindow();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await _listener!.AcceptAsync(_cts.Token);
            }
            catch
            {
                break;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    using (client)
                    {
                        var buffer = new byte[128];
                        var n = await client.ReceiveAsync(buffer, _cts.Token);
                        if (n <= 0) return;
                        var command = Encoding.UTF8.GetString(buffer, 0, n).Trim();
                        switch (command)
                        {
                            case "show":
                                EnsureWindow();
                                break;
                            case "hide":
                                HideWindow();
                                break;
                            case "toggle":
                                ToggleWindow();
                                break;
                            case "quit":
                                RequestQuit();
                                break;
                        }
                    }
                }
                catch
                {
                    // Best-effort control channel.
                }
            });
        }
    }

    internal void EnsureWindow()
    {
        lock (_gate)
        {
            if (_exiting) return;
            if (_child is null)
            {
                if (StartChildLocked() is null) return;
            }
            else if (!_childHiding)
            {
                SendLineLocked(_child, "show");
                return;
            }
            else
            {
                return;
            }
        }
        _dbus?.OnMenuChanged();
    }

    internal void ToggleWindow()
    {
        lock (_gate)
        {
            if (_exiting) return;
            if (_child is null)
            {
                if (StartChildLocked() is null) return;
            }
            else if (!_childHiding)
            {
                _childHiding = true;
                SendLineLocked(_child, "hide");
            }
            else
            {
                return;
            }
        }
        _dbus?.OnMenuChanged();
    }

    internal void HideWindow()
    {
        lock (_gate)
        {
            if (_exiting || _child is null || _childHiding) return;
            _childHiding = true;
            SendLineLocked(_child, "hide");
        }
        _dbus?.OnMenuChanged();
    }

    internal bool HasWindow
    {
        get
        {
            lock (_gate) return _child is not null && !_childHiding;
        }
    }

    internal void RequestQuit()
    {
        Process? child;
        lock (_gate)
        {
            if (_exiting) return;
            _exiting = true;
            child = _child;
            _child = null;
            _childHiding = false;
            if (child is not null) SendLineLocked(child, "quit");
        }

        _cts.Cancel();
        try { _listener?.Dispose(); } catch { }
        _listener = null;

        if (child is not null)
        {
            try
            {
                if (!child.WaitForExit(1500)) child.Kill(entireProcessTree: true);
            }
            catch
            {
                // Process already gone.
            }
            try { child.Exited -= OnChildExited; } catch { }
            try { child.Dispose(); } catch { }
        }

        try { _dbus?.Dispose(); } catch { }
        _dbus = null;
        try
        {
            if (File.Exists(_socketPath)) File.Delete(_socketPath);
        }
        catch { }
        _exitSignal.Set();
    }

    private Process? StartChildLocked()
    {
        try
        {
            var process = StartChildProcess();
            if (process is null) return null;
            _child = process;
            _childHiding = false;
            return process;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"tray host: could not start UI: {ex.Message}");
            return null;
        }
    }

    private Process? StartChildProcess()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return null;
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            WorkingDirectory = Environment.CurrentDirectory
        };
        var name = Path.GetFileNameWithoutExtension(exe);
        if (string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var entry = Environment.GetCommandLineArgs().FirstOrDefault();
            if (!string.IsNullOrEmpty(entry) && entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                psi.ArgumentList.Add(entry);
        }
        psi.ArgumentList.Add("--ui");
        psi.ArgumentList.Add("--control-stdin");

        var process = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };
        process.Exited += OnChildExited;
        process.Start();
        return process;
    }

    private void OnChildExited(object? sender, EventArgs e)
    {
        if (sender is not Process process) return;
        int code = 0;
        lock (_gate)
        {
            if (!ReferenceEquals(_child, process)) return;
            try { code = process.ExitCode; } catch { }
            _child = null;
            _childHiding = false;
            process.Exited -= OnChildExited;
            process.Dispose();
            if (_exiting) return;
        }

        if (code == ExitCodeQuitApp)
        {
            RequestQuit();
            return;
        }
        _dbus?.OnMenuChanged();
    }

    private static void SendLineLocked(Process process, string line)
    {
        try
        {
            process.StandardInput.WriteLine(line);
            process.StandardInput.Flush();
        }
        catch
        {
            // Child already exited; the Exited handler will reconcile state.
        }
    }

    private static string SocketPath()
    {
        var dir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            dir = Path.GetTempPath();
        return Path.Combine(dir, "gpd-control-center-tray.sock");
    }
}
