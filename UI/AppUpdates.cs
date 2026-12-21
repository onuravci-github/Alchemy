using System.Windows;
using Creaps.Updates;

namespace Alchemy;

/// <summary>
/// In-app update check (GitHub Releases through the shared Creaps UpdateCheck). Only an installed copy checks:
/// a dev build has no CreapsSetup.exe next to it, so the button is hidden and nothing runs.
/// Downloading and installing is done by CreapsSetup.exe.
/// </summary>
public static class AppUpdates
{
    static InstalledApp _installed;
    static bool _looked;

    public static InstalledApp Installed
    {
        get
        {
            if (!_looked) { _looked = true; _installed = UpdateCheck.FindInstalled(AppContext.BaseDirectory); }
            return _installed;
        }
    }

    public static bool Enabled => Installed != null;

    /// <summary>The running version: the installed one, else the build's own version (dev builds).</summary>
    public static string Version => Installed?.Version ?? typeof(AppUpdates).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public static void Prepare()
    {
#if LOCAL_TESTS
        // local tests point the check at a fake GitHub server
        var api = Environment.GetEnvironmentVariable("CREAPS_GITHUB_API");
        if (!string.IsNullOrEmpty(api)) { UpdateCheck.ApiBase = api; UpdateCheck.DownloadBase = api; }
#endif
    }

    /// <summary>A few seconds after start, at most once a day (setting "Check for updates automatically").</summary>
    public static void StartAutomatic()
    {
        var s = Program.S;
        if (!Enabled || !UpdateCheck.ShouldCheckAutomatically(s.LastUpdateCheckUtc, s.AutoUpdateCheck)) return;
        Prepare();
        Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(6));
            var info = UpdateCheck.CheckLatest(Installed);
            Ff.Log($"update check (automatic): {info.Status} {info.Version} {info.Message}");
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                bool done = true;
                if (info.Status == UpdateStatus.Available && info.Version != s.SkippedVersion)
                    done = Offer(info, false) != null;   // postponed in fullscreen / Do Not Disturb: ask again next start
                if (done) { s.LastUpdateCheckUtc = DateTime.UtcNow; s.Save(); }
            });
        });
    }

    /// <summary>"Check for updates" button: always checks; <paramref name="say"/> gets the calm result text.</summary>
    public static void CheckNow(Action<string, bool> say)
    {
        if (!Enabled) return;
        Prepare();
        Task.Run(() =>
        {
            var info = UpdateCheck.CheckLatest(Installed);
            Ff.Log($"update check (manual): {info.Status} {info.Version} {info.Message}");
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                Program.S.LastUpdateCheckUtc = DateTime.UtcNow; Program.S.Save();
                switch (info.Status)
                {
                    case UpdateStatus.Available: Offer(info, true); break;
                    case UpdateStatus.UpToDate: say(Loc.F("update.upToDate", AppPaths.Name, Installed.Version), true); break;
                    default: say(Loc.T("update.failed"), false); break;
                }
            });
        });
    }

    static Notice Offer(UpdateInfo info, bool force) =>
        Notice.ShowUpdate(info.Version, info.Notes(Loc.Lang),
            update: () =>
            {
                if (!UpdateCheck.LaunchUpdate(Installed, info.Version, true))
                {
                    Ff.Log("update: could not start CreapsSetup.exe");
                    (Application.Current?.MainWindow as MainWindow)?.ShowToast(Loc.T("update.failed"), kind: MainWindow.ToastKind.Warning);
                }
            },
            skip: () => { Program.S.SkippedVersion = info.Version; Program.S.Save(); },
            force: force);
}
