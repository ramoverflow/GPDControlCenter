using GPDControl.Protocol;

namespace GPDControl.Daemon.Controllers;

public sealed class GyroState
{
    private GyroPreview? _preview;

    public void Set(GyroPreview? preview) => Volatile.Write(ref _preview, preview);
    public GyroPreview? Get() => Volatile.Read(ref _preview);
}
