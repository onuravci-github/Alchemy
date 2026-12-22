namespace Alchemy;

/// <summary>
/// Application identity and folders.
/// Settings/data: %APPDATA%\Creaps\Alchemy · cache and log: %LOCALAPPDATA%\Creaps\Alchemy ·
/// temp jobs: %TEMP%\Creaps.Alchemy · shared ffmpeg: %LOCALAPPDATA%\Creaps\ffmpeg.
/// If CREAPS_DATA_DIR is set (tests), everything goes under that folder and the old folder is not migrated.
/// </summary>
public static class AppPaths
{
    public const string Name = "Alchemy";
    public const string Id = "Creaps.Alchemy";

    static readonly string Override = Environment.GetEnvironmentVariable("CREAPS_DATA_DIR");
    public static bool IsOverride => !string.IsNullOrWhiteSpace(Override);
    static string Root => Path.GetFullPath(Override.Trim());

    static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string Data => IsOverride ? Root : Path.Combine(AppData, "Creaps", Name);
#if MAC
    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    /// <summary>~/Library/Caches/Creaps.Alchemy (log and cache); settings are in ~/Library/Application Support/Creaps/Alchemy.</summary>
    public static string Cache => IsOverride ? Path.Combine(Root, "cache") : Path.Combine(Home, "Library", "Caches", Id);
    /// <summary>Where the user's Quick Actions live (a sandbox folder in tests).</summary>
    public static string Services => IsOverride ? Path.Combine(Root, "Services") : Path.Combine(Home, "Library", "Services");
#else
    public static string Cache => IsOverride ? Path.Combine(Root, "cache") : Path.Combine(LocalAppData, "Creaps", Name);
#endif
    public static string TempRoot => IsOverride ? Path.Combine(Root, "temp") : Path.Combine(Path.GetTempPath(), Id);
    /// <summary>Shared ffmpeg folder of the Creaps apps. Tests: CREAPS_FFMPEG_DIR, then CREAPS_DATA_DIR\ffmpeg.</summary>
    public static string SharedFfmpeg =>
        Environment.GetEnvironmentVariable("CREAPS_FFMPEG_DIR") is { Length: > 0 } f ? Path.GetFullPath(f.Trim())
        : IsOverride ? Path.Combine(Root, "ffmpeg") : Path.Combine(LocalAppData, "Creaps", "ffmpeg");
    public static string LogFile => Path.Combine(Cache, "alchemy.log");

    /// <summary>Explorer "Send to" folder (a temp folder in tests).</summary>
    public static string SendTo => IsOverride ? Path.Combine(Root, "SendTo") : Environment.GetFolderPath(Environment.SpecialFolder.SendTo);

    /// <summary>Root of the right-click registry entries (under HKCU). A separate location in tests so the real menu is untouched.</summary>
    public static string ShellClassesRoot => IsOverride ? @"Software\Creaps\AlchemyTest\Classes" : @"Software\Classes";

    /// <summary>Copies the old Simya settings folder (%APPDATA%\Simya; legacy name, kept for compatibility) if present and the new one is missing; the old one is not deleted.</summary>
    public static void Migrate()
    {
        if (IsOverride) return;
        try
        {
            var old = Path.Combine(AppData, "Simya");
            if (Directory.Exists(Data) || !Directory.Exists(old)) return;
            CopyDir(old, Data);
            Ff.Log("old settings copied: " + old + " → " + Data);
        }
        catch (Exception e) { Ff.Log("settings migration: " + e.Message); }
    }

    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), false);
        foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }
}
