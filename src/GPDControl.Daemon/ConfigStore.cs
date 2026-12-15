using System.Text.Json;
using GPDControl.Protocol;

namespace GPDControl.Daemon;

public sealed class ConfigStore
{
    private readonly object _gate = new();
    private AppConfig _config;

    public string Path { get; }

    public ConfigStore()
    {
        Path = Environment.GetEnvironmentVariable("GPDCC_CONFIG") ?? ProtocolInfo.DefaultConfigPath;
        _config = Load();
    }

    public AppConfig Current
    {
        get { lock (_gate) return _config; }
    }

    public AppConfig Snapshot()
    {
        lock (_gate)
        {
            // The daemon never mutates a published config instance, so sharing is safe.
            return _config;
        }
    }

    public void Replace(AppConfig config)
    {
        Validate(config);
        lock (_gate)
        {
            _config = config;
            SaveLocked(config);
        }
    }

    public void SetTdp(TdpConfig tdp) => ReplaceSection(c => c.Tdp = tdp);
    public void SetFan(FanConfig fan) => ReplaceSection(c => c.Fan = fan);
    public void SetController(ControllerConfig controller) => ReplaceSection(c => c.Controller = controller);
    public void SetWinControls(WinControlsConfig wc) => ReplaceSection(c => c.WinControls = wc);
    public void SetBrightness(int percent) => ReplaceSection(c => c.BrightnessPercent = percent);

    private void ReplaceSection(Action<AppConfig> change)
    {
        lock (_gate)
        {
            var next = new AppConfig
            {
                Schema = _config.Schema,
                Tdp = _config.Tdp,
                Fan = _config.Fan,
                Controller = _config.Controller,
                WinControls = _config.WinControls,
                BrightnessPercent = _config.BrightnessPercent
            };
            change(next);
            Validate(next);
            _config = next;
            SaveLocked(next);
        }
    }

    private AppConfig Load()
    {
        try
        {
            if (File.Exists(Path))
            {
                var text = File.ReadAllText(Path);
                var cfg = JsonSerializer.Deserialize(text, AppJsonContext.Default.AppConfig);
                if (cfg is not null)
                {
                    Validate(cfg);
                    Logger.Info($"Loaded config: {Path}");
                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not load config '{Path}': {ex.Message}; using defaults.");
        }

        var defaults = new AppConfig
        {
            Fan = new FanConfig { Mode = FanMode.Auto, Sensor = FanSensor.Edge, Curve = FanDefaults.DefaultEdgeCurve() }
        };
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(Path, JsonSerializer.Serialize(defaults, AppJsonContext.Default.AppConfig));
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not create default config: {ex.Message}");
        }
        return defaults;
    }

    private void SaveLocked(AppConfig config)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = Path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(config, AppJsonContext.Default.AppConfig));
            File.Move(tmp, Path, true);
            Logger.Debug($"Saved config: {Path}");
        }
        catch (Exception ex)
        {
            Logger.Error($"Could not save config: {ex.Message}");
        }
    }

    public static void Validate(AppConfig c)
    {
        var schema = c.Schema;

        c.Tdp ??= new TdpConfig();
        var max = c.Tdp.Unlocked ? 32 : 28;
        c.Tdp.TdpWatts = Math.Clamp(c.Tdp.TdpWatts, 4, max);
        c.Tdp.TempTargetC = Math.Clamp(c.Tdp.TempTargetC, 60, 100);
        switch (c.Tdp.Mode)
        {
            case TdpMode.Quiet: c.Tdp.TdpWatts = Math.Min(c.Tdp.TdpWatts, 10); break;
            case TdpMode.Balanced: c.Tdp.TdpWatts = Math.Clamp(c.Tdp.TdpWatts, 10, 20); break;
            case TdpMode.Performance: c.Tdp.TdpWatts = Math.Clamp(c.Tdp.TdpWatts, 20, max); break;
        }

        c.Fan ??= new FanConfig();
        c.Fan.Curve ??= FanDefaults.DefaultEdgeCurve();
        c.Fan.Curve = c.Fan.Curve
            .Where(p => p is not null)
            .Select(p => new FanPoint(Math.Clamp(p.TempC, 20, 100), Math.Clamp(p.Percent, 0, 100)))
            .OrderBy(p => p.TempC)
            .DistinctBy(p => p.TempC)
            .ToList();
        if (c.Fan.Curve.Count < 2)
            c.Fan.Curve = c.Fan.Sensor == FanSensor.Tctl ? FanDefaults.DefaultTctlCurve() : FanDefaults.DefaultEdgeCurve();

        c.Controller ??= new ControllerConfig();
        // Migrate the old DualSense/DualSenseCompat modes to the PS4 mode and
        // the removed Xbox Elite mode to the classic Xbox 360 mode.
        c.Controller.Mode = c.Controller.Mode switch
        {
            ControllerMode.DualSense or ControllerMode.DualSenseCompat => ControllerMode.Ps4,
            ControllerMode.XboxElite => ControllerMode.Xbox,
            _ => c.Controller.Mode
        };
        c.Controller.ImuHz = c.Controller.ImuHz switch
        {
            100 or 200 or 400 or 800 => c.Controller.ImuHz,
            _ => 400
        };
        c.Controller.StickDeadzonePercent = Math.Clamp(c.Controller.StickDeadzonePercent, 0, 30);
        c.Controller.GyroAxes ??= new GyroAxisMapping();
        c.Controller.GyroAxes.XSource = Math.Clamp(c.Controller.GyroAxes.XSource, 0, 2);
        c.Controller.GyroAxes.YSource = Math.Clamp(c.Controller.GyroAxes.YSource, 0, 2);
        c.Controller.GyroAxes.ZSource = Math.Clamp(c.Controller.GyroAxes.ZSource, 0, 2);

        c.WinControls ??= new WinControlsConfig();
        if (schema < 3)
        {
            // Schema 2 stored the WinControls vibration preset. Map it to the
            // 0-100% software strength used by the slider and preview.
            c.WinControls.VibrationStrength = c.WinControls.Vibration switch
            {
                VibrationMode.Off => 0,
                VibrationMode.High => 100,
                _ => 50
            };
        }
        c.WinControls.Vibration = null;
        c.WinControls.VibrationStrength = Math.Clamp(c.WinControls.VibrationStrength, 0, 100);
        if (schema < 2)
        {
            // Schema 1 stored one HHD-style preset for both rear buttons.
            // Split it into the new per-button Xbox 360 targets.
            var legacy = c.WinControls.L4R4 switch
            {
                L4R4Mode.Hhd => BackButtonTarget.Independent,
                L4R4Mode.Default => BackButtonTarget.SystemKeys,
                _ => BackButtonTarget.Unchanged
            };
            c.WinControls.L4Target = legacy;
            c.WinControls.R4Target = legacy;
            c.WinControls.L4R4 = L4R4Mode.Unchanged;
        }
        if ((int)c.WinControls.L4Target is < 0 or > (int)BackButtonTarget.DpadRight)
            c.WinControls.L4Target = BackButtonTarget.Unchanged;
        if ((int)c.WinControls.R4Target is < 0 or > (int)BackButtonTarget.DpadRight)
            c.WinControls.R4Target = BackButtonTarget.Unchanged;
        c.WinControls.LeftCenter = Math.Clamp(c.WinControls.LeftCenter, -10, 10);
        c.WinControls.LeftBoundary = Math.Clamp(c.WinControls.LeftBoundary, -10, 10);
        c.WinControls.RightCenter = Math.Clamp(c.WinControls.RightCenter, -10, 10);
        c.WinControls.RightBoundary = Math.Clamp(c.WinControls.RightBoundary, -10, 10);
        c.WinControls.RgbHue = Math.Clamp(c.WinControls.RgbHue, 0, 360);
        c.WinControls.RgbBrightness = Math.Clamp(c.WinControls.RgbBrightness, 0, 100);

        c.BrightnessPercent = c.BrightnessPercent < 0 ? -1 : Math.Clamp(c.BrightnessPercent, 0, 100);
        c.Schema = 3;
    }
}
