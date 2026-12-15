using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class IpcServer
{
    private readonly StateHub _hub;
    private readonly ConfigStore _config;
    private readonly TdpService _tdp;
    private readonly FanService _fan;
    private readonly WinControlsService _winControls;
    private readonly ControllerService _controller;
    private readonly BrightnessService _brightness;
    private readonly CancellationToken _ct;
    private readonly List<Client> _clients = new();
    private readonly object _clientsGate = new();
    private readonly SemaphoreSlim _stateSignal = new(0, 1);
    private readonly SemaphoreSlim _inputSignal = new(0, 1);
    private readonly SemaphoreSlim _gyroSignal = new(0, 1);
    private Socket? _listener;
    private long _lastMetricsPush;

    public IpcServer(StateHub hub, ConfigStore config, TdpService tdp, FanService fan,
        WinControlsService winControls, ControllerService controller, BrightnessService brightness, CancellationToken ct)
    {
        _hub = hub;
        _config = config;
        _tdp = tdp;
        _fan = fan;
        _winControls = winControls;
        _controller = controller;
        _brightness = brightness;
        _ct = ct;
        SocketPath = Environment.GetEnvironmentVariable("GPDCC_SOCKET") ?? ProtocolInfo.SocketPath;
    }

    public string SocketPath { get; }
    public bool IsListening => _listener is not null;
    public DiagnosticsService? Diagnostics { get; set; }

    public void Stop()
    {
        try { _listener?.Close(); } catch { }
        _listener = null;
        Client[] clients;
        lock (_clientsGate) clients = _clients.ToArray();
        foreach (var c in clients) c.Close();
        // Wake push loops so they observe cancellation promptly.
        Signal(_stateSignal);
        Signal(_inputSignal);
        Signal(_gyroSignal);
    }

    public void Start()
    {
        var dir = Path.GetDirectoryName(SocketPath)!;
        Directory.CreateDirectory(dir);
        try { File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.UserExecute); } catch { }

        var gid = FindGroupId("gpdcc");
        var groupMode = gid >= 0;
        var systemPath = SocketPath == ProtocolInfo.SocketPath;
        if (groupMode)
        {
            if (systemPath) Chown(dir, 0, gid);
            Logger.Info($"IPC group gpdcc (gid {gid}) enabled.");
        }
        else
        {
            Logger.Warn("Group 'gpdcc' not found; IPC socket will be open to local users.");
        }

        if (File.Exists(SocketPath)) File.Delete(SocketPath);
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(SocketPath));
        _listener.Listen(16);

        try
        {
            File.SetUnixFileMode(SocketPath, groupMode
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite
                : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite);
            if (groupMode) Chown(SocketPath, 0, gid);
        }
        catch (Exception ex) { Logger.Warn($"Could not set IPC socket permissions: {ex.Message}"); }

        Logger.Info($"IPC listening on {SocketPath}");
        _ = Task.Run(AcceptLoopAsync, _ct);
        _ = Task.Run(PushLoopAsync, _ct);
        _ = Task.Run(PushGyroLoopAsync, _ct);
        _ = Task.Run(PushInputLoopAsync, _ct);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_ct.IsCancellationRequested && _listener is not null)
        {
            try
            {
                var socket = await _listener.AcceptAsync(_ct);
                var client = new Client(socket);
                lock (_clientsGate) _clients.Add(client);
                RefreshSubscriptions();
                _ = Task.Run(() => HandleClientAsync(client), _ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (!_ct.IsCancellationRequested) Logger.Warn($"IPC accept failed: {ex.Message}");
                await Task.Delay(200, _ct).ContinueWith(_ => { });
            }
        }
    }

    private async Task HandleClientAsync(Client client)
    {
        Logger.Info("IPC client connected.");
        try
        {
            while (!_ct.IsCancellationRequested)
            {
                var line = await client.Reader.ReadLineAsync(_ct);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                RpcResponse response;
                try
                {
                    var req = JsonSerializer.Deserialize(line, AppJsonContext.Default.RpcRequest);
                    if (req is null)
                    {
                        response = Error(null, -32600, "Invalid request");
                    }
                    else
                    {
                        var result = await DispatchAsync(req, client);
                        response = new RpcResponse { Id = req.Id, Result = result };
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"IPC request failed: {ex.Message}");
                    response = Error(null, -32000, ex.Message);
                }
                await client.WriteAsync(response);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_ct.IsCancellationRequested) Logger.Debug($"IPC client closed: {ex.Message}");
        }
        finally
        {
            client.Close();
            lock (_clientsGate) _clients.Remove(client);
            RefreshSubscriptions();
            Logger.Info("IPC client disconnected.");
        }
    }

    private async Task<JsonElement?> DispatchAsync(RpcRequest req, Client client)
    {
        switch (req.Method)
        {
            case Methods.Hello:
                return ToElement(_hub.GetHello(), AppJsonContext.Default.HelloResult);

            case Methods.GetSnapshot:
                return ToElement(_hub.GetSnapshot(), AppJsonContext.Default.Snapshot);

            case Methods.GetConfig:
                return ToElement(_config.Current, AppJsonContext.Default.AppConfig);

            case Methods.SetTdp:
            {
                var tdp = Deserialize<TdpConfig>(req, AppJsonContext.Default.TdpConfig);
                _config.SetTdp(tdp);
                var state = _tdp.Apply(tdp);
                return ToElement(state, AppJsonContext.Default.TdpState);
            }

            case Methods.SetFan:
            {
                var fan = Deserialize<FanConfig>(req, AppJsonContext.Default.FanConfig);
                _config.SetFan(fan);
                await Task.Delay(300, _ct);
                return ToElement(_hub.Fan, AppJsonContext.Default.FanState);
            }

            case Methods.SetController:
            {
                var controller = Deserialize<ControllerConfig>(req, AppJsonContext.Default.ControllerConfig);
                _config.SetController(controller);
                _controller.Restart();
                return ToElement(_hub.Controller, AppJsonContext.Default.ControllerStatus);
            }

            case Methods.SetWinControls:
            {
                var wc = Deserialize<WinControlsConfig>(req, AppJsonContext.Default.WinControlsConfig);
                _config.SetWinControls(wc);
                var state = await Task.Run(() => _winControls.Apply(wc), _ct);
                _controller.Restart();
                return ToElement(state, AppJsonContext.Default.WinControlsState);
            }

            case Methods.PreviewVibration:
            {
                var p = Deserialize<VibrationPreviewRequest>(req, AppJsonContext.Default.VibrationPreviewRequest);
                var started = await Task.Run(() => _controller.PreviewVibration(p.Strength, p.DurationMs), _ct);
                return ToElement(started, AppJsonContext.Default.Boolean);
            }

            case Methods.SetBrightness:
            {
                var p = Deserialize<BrightnessRequest>(req, AppJsonContext.Default.BrightnessRequest);
                _config.SetBrightness(p.Percent);
                var state = _brightness.SetPercent(p.Percent);
                return ToElement(state, AppJsonContext.Default.BrightnessState);
            }

            case Methods.GetLogs:
            {
                var limit = 200;
                if (req.Params is { } p && p.TryGetProperty("limit", out var l) && l.TryGetInt32(out var n)) limit = n;
                return ToElement(new LogsResult { Entries = Logger.Snapshot(limit) }, AppJsonContext.Default.LogsResult);
            }

            case Methods.RunDiagnostics:
                return ToElement(Diagnostics?.Run() ?? new DiagnosticsReport(), AppJsonContext.Default.DiagnosticsReport);

            case Methods.RestartController:
                _controller.Restart();
                return ToElement(_hub.Controller, AppJsonContext.Default.ControllerStatus);

            case Methods.ResetWinControls:
            {
                var state = await Task.Run(() => _winControls.Reset(), _ct);
                _controller.Restart();
                return ToElement(state, AppJsonContext.Default.WinControlsState);
            }

            case Methods.Subscribe:
            {
                var sub = Deserialize<SubscribeRequest>(req, AppJsonContext.Default.SubscribeRequest);
                lock (_clientsGate)
                {
                    client.Metrics = sub.Metrics;
                    client.State = sub.State;
                    client.Input = sub.Input;
                }
                RefreshSubscriptions();
                return ToElement(true, AppJsonContext.Default.Boolean);
            }

            case Methods.SubscribeGyro:
            {
                var sub = Deserialize<SubscribeGyroRequest>(req, AppJsonContext.Default.SubscribeGyroRequest);
                lock (_clientsGate) client.Gyro = sub.Enabled;
                RefreshSubscriptions();
                return ToElement(true, AppJsonContext.Default.Boolean);
            }

            case Methods.SubscribeInput:
            {
                var sub = Deserialize<SubscribeInputRequest>(req, AppJsonContext.Default.SubscribeInputRequest);
                lock (_clientsGate) client.Input = sub.Enabled;
                RefreshSubscriptions();
                return ToElement(true, AppJsonContext.Default.Boolean);
            }

            default:
                throw new InvalidOperationException($"Unknown method '{req.Method}'");
        }
    }

    private static T Deserialize<T>(RpcRequest req, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
    {
        if (req.Params is null) throw new InvalidOperationException("Missing params");
        return JsonSerializer.Deserialize(req.Params.Value, info) ?? throw new InvalidOperationException("Invalid params");
    }

    private static JsonElement ToElement<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
        => JsonSerializer.SerializeToElement(value, info);

    private void RefreshSubscriptions()
    {
        int monitoring = 0, input = 0, gyro = 0;
        lock (_clientsGate)
        {
            foreach (var c in _clients)
            {
                if (!c.Connected) continue;
                if (c.Metrics || c.State) monitoring++;
                if (c.Input) input++;
                if (c.Gyro) gyro++;
            }
        }
        var hadGyro = _hub.HasGyroSubscribers;
        _hub.SetSubscriberCounts(monitoring, input, gyro);
        if (gyro == 0 && hadGyro)
            _controller.Gyro.Set(null);
        if (monitoring > 0) Signal(_stateSignal);
        if (input > 0) Signal(_inputSignal);
        if (gyro > 0) Signal(_gyroSignal);
    }

    private static void Signal(SemaphoreSlim signal)
    {
        try { signal.Release(); }
        catch (SemaphoreFullException) { }
    }

    private Client[] SubscribedClients(Func<Client, bool> predicate)
    {
        lock (_clientsGate) return _clients.Where(c => c.Connected && predicate(c)).ToArray();
    }

    private async Task PushLoopAsync()
    {
        while (!_ct.IsCancellationRequested)
        {
            try
            {
                if (!_hub.HasMonitoringSubscribers)
                {
                    await _stateSignal.WaitAsync(_ct);
                    continue;
                }
                await Task.Delay(1000, _ct);
                var clients = SubscribedClients(c => c.Metrics || c.State);
                if (clients.Length == 0) continue;

                // Pick up brightness changes made outside the UI (for example
                // GNOME's slider or the firmware hotkeys) before pushing state.
                _brightness.Refresh();

                var snapshot = _hub.GetSnapshot();
                var metricsElement = ToElement(snapshot.Metrics, AppJsonContext.Default.Metrics);
                var stateElement = ToElement(snapshot, AppJsonContext.Default.Snapshot);

                foreach (var c in clients)
                {
                    if (c.Metrics)
                        await c.WriteNotificationAsync(Methods.Metrics, metricsElement);
                    if (c.State)
                        await c.WriteNotificationAsync(Methods.State, stateElement);
                }
                _lastMetricsPush = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (!_ct.IsCancellationRequested) Logger.Debug($"IPC push failed: {ex.Message}");
            }
        }
    }

    private async Task PushInputLoopAsync()
    {
        while (!_ct.IsCancellationRequested)
        {
            try
            {
                if (!_hub.HasInputSubscribers)
                {
                    await _inputSignal.WaitAsync(_ct);
                    continue;
                }
                await Task.Delay(33, _ct);
                var clients = SubscribedClients(c => c.Input);
                if (clients.Length == 0) continue;
                var element = ToElement(_hub.PadInput, AppJsonContext.Default.PadInputState);
                foreach (var c in clients)
                    await c.WriteNotificationAsync(Methods.Input, element);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (!_ct.IsCancellationRequested) Logger.Debug($"Input push failed: {ex.Message}");
            }
        }
    }

    private async Task PushGyroLoopAsync()
    {
        while (!_ct.IsCancellationRequested)
        {
            try
            {
                if (!_hub.HasGyroSubscribers)
                {
                    await _gyroSignal.WaitAsync(_ct);
                    continue;
                }
                await Task.Delay(33, _ct);
                var clients = SubscribedClients(c => c.Gyro);
                if (clients.Length == 0) continue;
                var preview = _controller.Gyro.Get();
                if (preview is null) continue;
                var element = ToElement(preview, AppJsonContext.Default.GyroPreview);
                foreach (var c in clients)
                    await c.WriteNotificationAsync(Methods.Gyro, element);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (!_ct.IsCancellationRequested) Logger.Debug($"Gyro push failed: {ex.Message}");
            }
        }
    }

    private static RpcResponse Error(int? id, int code, string message)
        => new() { Id = id, Error = new RpcError { Code = code, Message = message } };

    private static int FindGroupId(string name)
    {
        try
        {
            foreach (var line in File.ReadLines("/etc/group"))
            {
                var parts = line.Split(':');
                if (parts.Length >= 3 && parts[0] == name && int.TryParse(parts[2], out var gid)) return gid;
            }
        }
        catch { }
        return -1;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int chown([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint owner, uint group);

    private static void Chown(string path, uint owner, int group)
    {
        try { chown(path, owner, (uint)group); } catch { }
    }

    private sealed class Client
    {
        private readonly Socket _socket;
        private readonly NetworkStream _stream;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        public StreamReader Reader { get; }
        public bool Metrics { get; set; } = true;
        public bool State { get; set; } = true;
        public bool Input { get; set; }
        public bool Gyro { get; set; }
        public bool Connected { get; private set; } = true;

        public Client(Socket socket)
        {
            _socket = socket;
            _stream = new NetworkStream(socket, ownsSocket: false);
            Reader = new StreamReader(_stream, new UTF8Encoding(false), false, 4096, leaveOpen: true);
        }

        public async Task WriteAsync(RpcResponse response)
        {
            var element = JsonSerializer.SerializeToElement(response, AppJsonContext.Default.RpcResponse);
            await WriteRawAsync(element.GetRawText());
        }

        public async Task WriteNotificationAsync(string method, JsonElement parameters)
        {
            var notif = new RpcNotification { Method = method, Params = parameters };
            var element = JsonSerializer.SerializeToElement(notif, AppJsonContext.Default.RpcNotification);
            await WriteRawAsync(element.GetRawText());
        }

        private async Task WriteRawAsync(string line)
        {
            if (!Connected) return;
            await _writeLock.WaitAsync();
            try
            {
                var bytes = Encoding.UTF8.GetBytes(line + "\n");
                await _stream.WriteAsync(bytes);
                await _stream.FlushAsync();
            }
            catch
            {
                Connected = false;
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public void Close()
        {
            Connected = false;
            try { Reader.Dispose(); } catch { }
            try { _stream.Dispose(); } catch { }
            try { _socket.Dispose(); } catch { }
        }
    }
}
