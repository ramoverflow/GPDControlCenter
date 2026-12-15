namespace GPDControl.Desktop.Services;

/// <summary>
/// Manages the per-user XDG autostart entry
/// (~/.config/autostart/gpd-control-center.desktop). The file is intentionally
/// local to the desktop user and does not require root privileges.
/// </summary>
internal static class AutostartService
{
    private const string DesktopFileName = "gpd-control-center.desktop";

    private static string HomeDirectory()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(profile)
            ? Environment.GetEnvironmentVariable("HOME") ?? "."
            : profile;
    }

    private static string ConfigHome()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        return string.IsNullOrWhiteSpace(xdg) || !Path.IsPathRooted(xdg)
            ? Path.Combine(HomeDirectory(), ".config")
            : xdg;
    }

    private static string EntryPath => Path.Combine(ConfigHome(), "autostart", DesktopFileName);

    public static bool IsEnabled()
    {
        try
        {
            if (!File.Exists(EntryPath)) return false;
            foreach (var raw in File.ReadLines(EntryPath))
            {
                var line = raw.Trim();
                if (line.Equals("Hidden=true", StringComparison.OrdinalIgnoreCase)) return false;
                if (line.Equals("X-GNOME-Autostart-enabled=false", StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        var path = EntryPath;
        if (!enabled)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var content =
            "[Desktop Entry]\n" +
            "Type=Application\n" +
            "Name=GPD Control Center\n" +
            "Name[zh_CN]=GPD 控制中心\n" +
            "Comment=TDP, fan curves, controller emulation and GPD hardware controls\n" +
            "Comment[zh_CN]=TDP、风扇曲线、手柄模拟与 GPD 硬件控制\n" +
            "Exec=/usr/bin/gpd-control-center --minimized\n" +
            "Icon=gpd-control-center\n" +
            "Terminal=false\n" +
            "Categories=Settings;HardwareSettings;System;\n" +
            "X-GNOME-Autostart-enabled=true\n";
        File.WriteAllText(path, content);
    }
}
