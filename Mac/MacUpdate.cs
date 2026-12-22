using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Creaps.Updates;

namespace Alchemy;

/// <summary>
/// Updates from the same GitHub releases as the Windows app. A release that has no Mac file yet is simply not offered.
/// The new version is checked with SHA-256, swapped in after Alchemy has closed, and opened again.
/// </summary>
public static class MacUpdate
{
    const string Repo = "onuravci-github/Alchemy";
    public static string Version => typeof(MacUpdate).Assembly.GetName().Version.ToString(3);
    static string Arch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
    /// <summary>Runs from an Applications folder (not from the disk image or Downloads)?</summary>
    public static bool Installed => OperatingSystem.IsMacOS() && AppContext.BaseDirectory.Contains("/Applications/") && !AppContext.BaseDirectory.Contains("/AppTranslocation/");
    /// <summary>"/Applications/Alchemy.app", or null when not running from an installed app package.</summary>
    static string Bundle { get { var b = AppContext.BaseDirectory; int i = b.IndexOf(".app/", StringComparison.Ordinal); return Installed && i > 0 ? b[..(i + 4)] : null; } }
    public static bool CanUpdate => Bundle != null;
    static bool _busy;
    /// <summary>A new version is being downloaded: the app must not end with its last window now.</summary>
    public static bool Installing { get; private set; }
    static string FailedMark => Path.Combine(AppPaths.Data, "update-failed");

    /// <summary>At start: the last update could not put the new version in place (the old one was started again).</summary>
    public static void ReportFailed()
    {
        if (!File.Exists(FailedMark)) return;
        string why = ""; try { why = File.ReadAllText(FailedMark).Trim(); File.Delete(FailedMark); } catch { }
        Ff.Log("the last update could not replace the app: " + why);
        ByHand();
    }

    static void ByHand() { Say("mac.update.byHand", MainWindow.ToastKind.Warning); Files.OpenUrl($"https://github.com/{Repo}/releases/latest"); }

    static bool CanWrite(string dir)
    {
        try { var f = Path.Combine(dir, ".alchemy-" + Guid.NewGuid().ToString("N")); File.WriteAllText(f, ""); File.Delete(f); return true; } catch { return false; }
    }

    static void Say(string key, MainWindow.ToastKind kind, params object[] args)
    {
        if (App.Main == null) App.ShowMain(null);   // only the small window or a notification was open
        App.Main.ShowToast(Loc.F(key, args), kind: kind);
    }

    /// <summary>Automatic: at most once a day and silent unless there is something new. By hand: always answers.</summary>
    public static async Task Check(bool manual)
    {
        var s = Program.S;
        if (_busy || !CanUpdate || !manual && !UpdateCheck.ShouldCheckAutomatically(s.LastUpdateCheckUtc, s.AutoUpdateCheck)) return;
        _busy = true;
        try
        {
            if (manual) Say("update.checking", MainWindow.ToastKind.Info);
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Creaps-Alchemy/" + Version);
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            s.LastUpdateCheckUtc = DateTime.UtcNow; s.Save();
            var v = doc.RootElement.GetProperty("tag_name").GetString().TrimStart('v');
            var name = $"Alchemy-{v}-Mac-{Arch}.zip";
            string Url(string n) => doc.RootElement.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == n).Select(a => a.GetProperty("browser_download_url").GetString()).FirstOrDefault();
            string zipUrl = Url(name), shaUrl = Url(name + ".sha256");
            bool newer = zipUrl != null && shaUrl != null && UpdateCheck.BelongsToRepo(zipUrl, Repo) && UpdateCheck.BelongsToRepo(shaUrl, Repo) && UpdateCheck.CompareVersions(v, Version) > 0;
            Ff.Log($"update check: latest {v}, {(newer ? "newer" : "nothing new for this Mac")}");
            if (!newer) { if (manual) Say("update.upToDate", MainWindow.ToastKind.Success, AppPaths.Name, Version); return; }
            if (!manual && v == s.SkippedVersion) return;
            Notice.ShowUpdate(v, Notes(doc.RootElement.GetProperty("body").GetString()),
                update: () => _ = Install(zipUrl, shaUrl, name),
                skip: () => { s.SkippedVersion = v; s.Save(); });
        }
        catch (Exception e) { Ff.Log("update check: " + e); if (manual) Say("update.failed", MainWindow.ToastKind.Warning); }
        finally { _busy = false; }
    }

    static string Notes(string body)
    {
        body = (body ?? "").Replace("\r\n", "\n"); int i = body.IndexOf("## Türkçe", StringComparison.Ordinal);
        return i < 0 ? body.Trim() : Loc.Lang == "tr" ? body[(i + 9)..].Trim() : body[..i].Trim();
    }

    // $1 Alchemy's process, $2 the installed app, $3 the new app, $4 the download folder, $5 left behind if it didn't work (its text says why).
    // Paths are arguments, never part of this text. The copy is made next to the old version first, so the change itself is two renames;
    // if anything fails, the old version stays or comes back.
    const string Swap = """
        n=0
        while kill -0 "$1" 2>/dev/null; do
          n=$((n+1)); if [ $n -gt 300 ]; then echo "Alchemy did not close" >"$5"; rm -rf "$4"; exit 1; fi
          sleep 0.2
        done
        (
          rm -rf "$2.new" "$2.old"
          if [ -e "$2.new" ] || [ -e "$2.old" ]; then echo "files of an earlier update are in the way"; exit 1; fi
          /usr/bin/ditto "$3" "$2.new" && mv "$2" "$2.old" || exit 1
          mv "$2.new" "$2" && rm -rf "$2.old" && exit 0
          [ -e "$2" ] || mv "$2.old" "$2"
          exit 1
        ) >"$5" 2>&1 && rm -f "$5"
        rm -rf "$2.new" "$4"
        /usr/bin/open "$2" || { sleep 2; /usr/bin/open "$2"; }
        """;

    static async Task Install(string zipUrl, string shaUrl, string name)
    {
        if (_busy) return;
        if (App.AnyRunning) { Say("mac.update.running", MainWindow.ToastKind.Warning); return; }
        if (!CanWrite(Path.GetDirectoryName(Bundle)) || !CanWrite(Bundle)) { ByHand(); return; }   // e.g. a standard account and an app in /Applications
        _busy = Installing = true;
        string dir = null; bool handedOver = false;
        try
        {
            Say("mac.update.downloading", MainWindow.ToastKind.Info);
            dir = Directory.CreateTempSubdirectory("alchemy-update-").FullName;
            var fresh = await Task.Run(() => Download(zipUrl, shaUrl, name, dir));
            // macOS will ask before the new version opens: say how to allow it while Alchemy can still say it
            App.ShowMain(null);
            if (!await App.Main.Ask(Loc.T("mac.update.allow"), Loc.T("update.update"))) return;
            if (App.AnyRunning) { Say("mac.update.running", MainWindow.ToastKind.Warning); return; }   // started meanwhile
            Directory.CreateDirectory(AppPaths.Data);
            MacNative.SpawnDetached("/bin/sh", "-c", Swap.Replace("\r", ""), "alchemy-update", Environment.ProcessId.ToString(), Bundle, fresh, dir, FailedMark);
            handedOver = true;
            App.Quit();
        }
        catch (Exception e) { Ff.Log("update: " + e); Say("mac.update.failed", MainWindow.ToastKind.Warning); }
        finally
        {
            if (!handedOver && dir != null) try { Directory.Delete(dir, true); } catch { }
            _busy = Installing = false; App.QuitIfIdle();
        }
    }

    /// <summary>Downloads, checks and unpacks the new version. Returns the path of the new Alchemy.app.</summary>
    static async Task<string> Download(string zipUrl, string shaUrl, string name, string dir)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Creaps-Alchemy/" + Version);
        var zip = Path.Combine(dir, name);
        // HttpClient's own limit ends when the headers arrive. This one starts again with every piece: slow is fine, silent is not
        var quiet = TimeSpan.FromSeconds(60);
        using var stalled = new CancellationTokenSource(quiet);
        await using (var from = await http.GetStreamAsync(zipUrl, stalled.Token))
        await using (var to = File.Create(zip))
        {
            var buffer = new byte[1 << 16]; int n;
            while ((n = await from.ReadAsync(buffer, stalled.Token)) > 0) { await to.WriteAsync(buffer.AsMemory(0, n)); stalled.CancelAfter(quiet); }
        }
        var want = UpdateCheck.ExpectedHash(await http.GetStringAsync(shaUrl), name);
        if (want == null || want != UpdateCheck.HexSha256(zip)) throw new InvalidDataException("SHA-256 mismatch");
        var (exit, output) = await Files.Tool("/usr/bin/ditto", 900_000, "-x", "-k", zip, dir);
        var fresh = Path.Combine(dir, "Alchemy.app");
        if (exit != 0 || !File.Exists(Path.Combine(fresh, "Contents/MacOS/Alchemy"))) throw new InvalidDataException("Bad update package: " + output);
        MacNative.MarkDownloaded(fresh);
        return fresh;
    }
}
