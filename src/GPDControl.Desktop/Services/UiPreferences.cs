using System.Text.Json;
using System.Text.Json.Serialization;

namespace GPDControl.Desktop.Services;

internal sealed class UiPrefs
{
    public string Language { get; set; } = "auto";
    public bool CloseToTray { get; set; } = true;
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 820;
    public bool WindowMaximized { get; set; }
}

internal readonly record struct WindowGeometry(double Width, double Height, bool Maximized);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UiPrefs))]
internal partial class UiJsonContext : JsonSerializerContext;

/// <summary>
/// UI-local preferences stored at ~/.config/gpd-control-center/ui.json.
/// All access is best-effort: a broken or unwritable config must never break
/// the UI, it simply falls back to defaults.
/// </summary>
internal static class UiPreferences
{
    private static readonly object Gate = new();

    private static readonly string FilePath = Path.Combine(
        HomeDirectory(),
        ".config", "gpd-control-center", "ui.json");

    private static string HomeDirectory()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(profile)
            ? Environment.GetEnvironmentVariable("HOME") ?? "."
            : profile;
    }

    private static UiPrefs LoadUnlocked()
    {
        try
        {
            if (!File.Exists(FilePath)) return new UiPrefs();
            return JsonSerializer.Deserialize(File.ReadAllText(FilePath), UiJsonContext.Default.UiPrefs)
                   ?? new UiPrefs();
        }
        catch
        {
            return new UiPrefs();
        }
    }

    private static void SaveUnlocked(UiPrefs prefs)
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(prefs, UiJsonContext.Default.UiPrefs);
            File.WriteAllText(FilePath, json);
        }
        catch
        {
            // Preference writes are best-effort.
        }
    }

    public static string LoadLanguage()
    {
        lock (Gate) return LoadUnlocked().Language;
    }

    public static void SaveLanguage(string value)
    {
        lock (Gate)
        {
            var prefs = LoadUnlocked();
            prefs.Language = value;
            SaveUnlocked(prefs);
        }
    }

    public static bool LoadCloseToTray()
    {
        lock (Gate) return LoadUnlocked().CloseToTray;
    }

    public static void SaveCloseToTray(bool value)
    {
        lock (Gate)
        {
            var prefs = LoadUnlocked();
            prefs.CloseToTray = value;
            SaveUnlocked(prefs);
        }
    }

    public static WindowGeometry LoadWindowGeometry()
    {
        lock (Gate)
        {
            var prefs = LoadUnlocked();
            return new WindowGeometry(prefs.WindowWidth, prefs.WindowHeight, prefs.WindowMaximized);
        }
    }

    public static void SaveWindowGeometry(double width, double height, bool maximized)
    {
        lock (Gate)
        {
            var prefs = LoadUnlocked();
            if (width > 0) prefs.WindowWidth = width;
            if (height > 0) prefs.WindowHeight = height;
            prefs.WindowMaximized = maximized;
            SaveUnlocked(prefs);
        }
    }
}
