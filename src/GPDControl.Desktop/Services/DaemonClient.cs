using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using GPDControl.Protocol;

namespace GPDControl.Desktop.Services;

public sealed class DaemonClient : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement?>> _pending = new();
    private Socket? _socket;
    private NetworkStream? _stream;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private int _nextId;
    private volatile bool _connected;
    private string _lastError = "";
    private volatile bool _gyroWanted;
    private bool _gyroSent;
    private readonly SemaphoreSlim _gyroLock = new(1, 1);
    private volatile bool _inputWanted;
    private bool _inputSent;
    private readonly SemaphoreSlim _inputLock = new(1, 1);

    public event Action<Snapshot>? SnapshotReceived;
    public event Action<Metrics>? MetricsReceived;
    public event Action<string>? ConnectionChanged;
    public event Action<ToastDto>? ToastReceived;
    public event Action<GyroPreview>? GyroReceived;
    public event Action<PadInputState>? PadInputReceived;

    public Snapshot? Snapshot { get; private set; }
    public bool IsConnected => _connected;
    public string LastError => _lastError;
    public string SocketPath { get; } = Environment.GetEnvironmentVariable("GPDCC_SOCKET") ?? ProtocolInfo.SocketPath;

    public DaemonClient()
    {
        _ = Task.Run(ReconnectLoopAsync);
    }

    private async Task ReconnectLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            if (!_connected)
            {
                try
                {
                    await ConnectAsync(_cts.Token);
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    ConnectionChanged?.Invoke(AppStrings.Current.NotConnectedWithError(ex.Message));
                }
            }
            try { await Task.Delay(_connected ? 1500 : 2000, _cts.Token); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        CloseSocket();
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), ct);
        var stream = new NetworkStream(socket, ownsSocket: true);
        var reader = new StreamReader(stream, new UTF8Encoding(false), false, 8192, leaveOpen: true);
        var writer = new StreamWriter(stream, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        _socket = socket;
        _stream = stream;
        _reader = reader;
        _writer = writer;
        _gyroSent = false;
        _inputSent = false;
        _connected = true;
        ConnectionChanged?.Invoke(AppStrings.Current.ConnectedText);
        _ = Task.Run(() => ReadLoopAsync(reader, ct), ct);

        var hello = await RequestAsync(Methods.Hello, null, AppJsonContext.Default.HelloResult, ct);
        if (hello is not null && hello.ProtocolVersion != ProtocolInfo.Version)
            ConnectionChanged?.Invoke(AppStrings.Current.ProtocolMismatch(ProtocolInfo.Version, hello.ProtocolVersion));

        var snap = await RequestAsync(Methods.GetSnapshot, null, AppJsonContext.Default.Snapshot, ct);
        if (snap is not null)
        {
            Snapshot = snap;
            SnapshotReceived?.Invoke(snap);
        }
        await RequestWithParamsAsync(Methods.Subscribe, new SubscribeRequest { Metrics = true, State = true, Input = false },
            AppJsonContext.Default.SubscribeRequest, AppJsonContext.Default.Boolean, ct);

        // A reconnect creates a fresh daemon-side client, so restore the gyro
        // subscription if the controller page is currently active.
        if (_gyroWanted)
        {
            try { await SubscribeGyroAsync(true, ct); } catch { }
        }
        if (_inputWanted)
        {
            try { await SubscribePadInputAsync(true, ct); } catch { }
        }
    }

    private async Task ReadLoopAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt32(out var id))
                {
                    if (_pending.TryRemove(id, out var tcs))
                    {
                        if (root.TryGetProperty("error", out var errEl))
                            tcs.TrySetException(new InvalidOperationException(errEl.TryGetProperty("message", out var m) ? m.GetString() : "RPC error"));
                        else if (root.TryGetProperty("result", out var result))
                            tcs.TrySetResult(result.Clone());
                        else
                            tcs.TrySetResult(null);
                    }
                    continue;
                }

                if (!root.TryGetProperty("method", out var methodEl)) continue;
                var method = methodEl.GetString();
                if (!root.TryGetProperty("params", out var paramsEl)) continue;

                switch (method)
                {
                    case Methods.Metrics:
                        var metrics = paramsEl.Deserialize(AppJsonContext.Default.Metrics);
                        if (metrics is not null) MetricsReceived?.Invoke(metrics);
                        break;
                    case Methods.State:
                        var snapshot = paramsEl.Deserialize(AppJsonContext.Default.Snapshot);
                        if (snapshot is not null)
                        {
                            Snapshot = snapshot;
                            SnapshotReceived?.Invoke(snapshot);
                        }
                        break;
                    case Methods.Toast:
                        var toast = paramsEl.Deserialize(AppJsonContext.Default.ToastDto);
                        if (toast is not null) ToastReceived?.Invoke(toast);
                        break;
                    case Methods.Gyro:
                        var gyro = paramsEl.Deserialize(AppJsonContext.Default.GyroPreview);
                        if (gyro is not null) GyroReceived?.Invoke(gyro);
                        break;
                    case Methods.Input:
                        var padInput = paramsEl.Deserialize(AppJsonContext.Default.PadInputState);
                        if (padInput is not null) PadInputReceived?.Invoke(padInput);
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _lastError = ex.Message;
        }
        finally
        {
            _connected = false;
            _gyroSent = false;
            _inputSent = false;
            ConnectionChanged?.Invoke(AppStrings.Current.DisconnectedWithError(_lastError));
            foreach (var kv in _pending)
                kv.Value.TrySetException(new InvalidOperationException("Daemon disconnected"));
            _pending.Clear();
        }
    }

    public async Task<T?> RequestAsync<T>(string method, JsonElement? parameters, JsonTypeInfo<T> info, CancellationToken ct = default)
    {
        if (!_connected || _writer is null)
            throw new InvalidOperationException("Daemon is not connected");

        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        var request = new RpcRequest { Id = id, Method = method, Params = parameters };
        var line = JsonSerializer.Serialize(request, AppJsonContext.Default.RpcRequest);
        await _writeLock.WaitAsync(ct);
        try
        {
            await _writer.WriteLineAsync(line.AsMemory(), ct);
        }
        finally { _writeLock.Release(); }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var reg = timeout.Token.Register(() => tcs.TrySetException(new TimeoutException($"RPC timeout: {method}")));
        var result = await tcs.Task;
        if (result is null) return default;
        return result.Value.Deserialize(info);
    }

    public Task<TResult?> RequestWithParamsAsync<TParam, TResult>(string method, TParam parameters,
        JsonTypeInfo<TParam> paramInfo, JsonTypeInfo<TResult> resultInfo, CancellationToken ct = default)
    {
        var element = JsonSerializer.SerializeToElement(parameters, paramInfo);
        return RequestAsync(method, element, resultInfo, ct);
    }

    public Task<HelloResult?> HelloAsync(CancellationToken ct = default)
        => RequestAsync(Methods.Hello, null, AppJsonContext.Default.HelloResult, ct);

    public Task<Snapshot?> GetSnapshotAsync(CancellationToken ct = default)
        => RequestAsync(Methods.GetSnapshot, null, AppJsonContext.Default.Snapshot, ct);

    public Task<AppConfig?> GetConfigAsync(CancellationToken ct = default)
        => RequestAsync(Methods.GetConfig, null, AppJsonContext.Default.AppConfig, ct);

    public Task<TdpState?> SetTdpAsync(TdpConfig cfg, CancellationToken ct = default)
        => RequestWithParamsAsync(Methods.SetTdp, cfg, AppJsonContext.Default.TdpConfig, AppJsonContext.Default.TdpState, ct);

    public Task<FanState?> SetFanAsync(FanConfig cfg, CancellationToken ct = default)
        => RequestWithParamsAsync(Methods.SetFan, cfg, AppJsonContext.Default.FanConfig, AppJsonContext.Default.FanState, ct);

    public Task<ControllerStatus?> SetControllerAsync(ControllerConfig cfg, CancellationToken ct = default)
        => RequestWithParamsAsync(Methods.SetController, cfg, AppJsonContext.Default.ControllerConfig, AppJsonContext.Default.ControllerStatus, ct);

    public Task<WinControlsState?> SetWinControlsAsync(WinControlsConfig cfg, CancellationToken ct = default)
        => RequestWithParamsAsync(Methods.SetWinControls, cfg, AppJsonContext.Default.WinControlsConfig, AppJsonContext.Default.WinControlsState, ct);

    public Task<bool> PreviewVibrationAsync(int strength, int durationMs = 350, CancellationToken ct = default)
        => RequestWithParamsAsync(Methods.PreviewVibration, new VibrationPreviewRequest { Strength = strength, DurationMs = durationMs },
            AppJsonContext.Default.VibrationPreviewRequest, AppJsonContext.Default.Boolean, ct);

    public Task<BrightnessState?> SetBrightnessAsync(int percent, CancellationToken ct = default)
        => RequestWithParamsAsync(Methods.SetBrightness, new BrightnessRequest { Percent = percent }, AppJsonContext.Default.BrightnessRequest, AppJsonContext.Default.BrightnessState, ct);

    public Task<DiagnosticsReport?> RunDiagnosticsAsync(CancellationToken ct = default)
        => RequestAsync(Methods.RunDiagnostics, null, AppJsonContext.Default.DiagnosticsReport, ct);

    public Task<WinControlsState?> ResetWinControlsAsync(CancellationToken ct = default)
        => RequestAsync(Methods.ResetWinControls, null, AppJsonContext.Default.WinControlsState, ct);

    public Task<ControllerStatus?> RestartControllerAsync(CancellationToken ct = default)
        => RequestAsync(Methods.RestartController, null, AppJsonContext.Default.ControllerStatus, ct);

    public async Task<bool> SubscribePadInputAsync(bool enabled, CancellationToken ct = default)
    {
        // Remember the desired subscription across reconnects, like the gyro
        // preview, so reopening the WinControls page restores live highlights.
        _inputWanted = enabled;
        await _inputLock.WaitAsync(ct);
        try
        {
            if (!_connected) return false;
            var target = _inputWanted;
            if (_inputSent == target) return true;
            var ok = await RequestWithParamsAsync(Methods.SubscribeInput, new SubscribeInputRequest { Enabled = target },
                AppJsonContext.Default.SubscribeInputRequest, AppJsonContext.Default.Boolean, ct);
            if (ok) _inputSent = target;
            return ok;
        }
        finally { _inputLock.Release(); }
    }

    public async Task<bool> SubscribeGyroAsync(bool enabled, CancellationToken ct = default)
    {
        // Remember the desired state across reconnects and serialize the actual
        // requests so rapid page switches cannot reorder true/false and leave
        // the preview frozen.
        _gyroWanted = enabled;
        await _gyroLock.WaitAsync(ct);
        try
        {
            if (!_connected) return false;
            var target = _gyroWanted;
            if (_gyroSent == target) return true;
            var ok = await RequestWithParamsAsync(Methods.SubscribeGyro, new SubscribeGyroRequest { Enabled = target },
                AppJsonContext.Default.SubscribeGyroRequest, AppJsonContext.Default.Boolean, ct);
            if (ok) _gyroSent = target;
            return ok;
        }
        finally { _gyroLock.Release(); }
    }

    public async Task<LogsResult?> GetLogsAsync(int limit = 200, CancellationToken ct = default)
    {
        return await RequestWithParamsAsync(Methods.GetLogs, new LogsRequest { Limit = limit }, AppJsonContext.Default.LogsRequest, AppJsonContext.Default.LogsResult, ct);
    }

    private void CloseSocket()
    {
        try { _reader?.Dispose(); } catch { }
        try { _writer?.Dispose(); } catch { }
        try { _stream?.Dispose(); } catch { }
        try { _socket?.Dispose(); } catch { }
        _reader = null;
        _writer = null;
        _stream = null;
        _socket = null;
        _connected = false;
        _gyroSent = false;
        _inputSent = false;
    }

    public void Dispose()
    {
        _cts.Cancel();
        CloseSocket();
        _cts.Dispose();
    }
}
