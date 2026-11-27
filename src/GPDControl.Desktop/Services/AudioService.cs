using System.Diagnostics;
using System.Globalization;

namespace GPDControl.Desktop.Services;

public sealed record AudioState(bool Available, double Volume, bool Muted, string? Error);

public sealed class AudioService
{
    public async Task<AudioState> GetAsync()
    {
        try
        {
            var (code, stdout, stderr) = await RunAsync("wpctl", "get-volume @DEFAULT_AUDIO_SINK@");
            if (code != 0)
                return new AudioState(false, 0, false, string.IsNullOrWhiteSpace(stderr) ? "wpctl failed" : stderr.Trim());
            var text = stdout.Trim();
            var volume = 0.0;
            var idx = text.IndexOf("Volume:", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var rest = text[(idx + 7)..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (rest.Length > 0 && double.TryParse(rest[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    volume = Math.Clamp(v, 0, 1.5);
            }
            var muted = text.Contains("[MUTED]", StringComparison.OrdinalIgnoreCase);
            return new AudioState(true, volume, muted, null);
        }
        catch (Exception ex)
        {
            return new AudioState(false, 0, false, ex.Message);
        }
    }

    public async Task SetVolumeAsync(double volume)
    {
        volume = Math.Clamp(volume, 0, 1.5);
        await RunAsync("wpctl", $"set-volume @DEFAULT_AUDIO_SINK@ {volume.ToString("0.00", CultureInfo.InvariantCulture)}");
    }

    public async Task ToggleMuteAsync()
    {
        await RunAsync("wpctl", "set-mute @DEFAULT_AUDIO_SINK@ toggle");
    }

    private static async Task<(int Code, string Out, string Err)> RunAsync(string file, string args)
    {
        using var p = new Process
        {
            StartInfo = new ProcessStartInfo(file, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        p.Start();
        var output = await p.StandardOutput.ReadToEndAsync();
        var error = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return (p.ExitCode, output, error);
    }
}
