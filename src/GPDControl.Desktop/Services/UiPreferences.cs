using System.Text.Json;
using System.Text.Json.Serialization;

namespace GPDControl.Desktop.Services;

internal sealed class UiPrefs
{
    public string Language { get; set; } = "auto";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UiPrefs))]
internal partial class UiJsonContext : JsonSerializerContext;

/// <summary>
/// UI-local preferences stored at ~/.config/gpd-control-center/ui.json.
/// All access is best-effort: a broken or unwritable config must never break
/// the UI, it simply falls back to "auto".
/// </summary>
internal static class UiPreferences
{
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

    public static string LoadLanguage()
    {
        try
        {
            if (!File.Exists(FilePath)) return "auto";
            var prefs = JsonSerializer.Deserialize(File.ReadAllText(FilePath), UiJsonContext.Default.UiPrefs);
            return prefs?.Language ?? "auto";
        }
        catch
        {
            return "auto";
        }
    }

    public static void SaveLanguage(string value)
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(new UiPrefs { Language = value }, UiJsonContext.Default.UiPrefs);
            File.WriteAllText(FilePath, json);
        }
        catch
        {
            // Preference writes are best-effort.
        }
    }
}
