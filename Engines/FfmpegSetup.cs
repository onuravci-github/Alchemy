using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Alchemy;

/// <summary>
/// If ffmpeg is not found, downloads it without asking to the shared folder (%LOCALAPPDATA%\Creaps\ffmpeg).
/// Cutline and Capture use the same folder and the same lock: once one downloads it, the others find it too.
/// Source: the win64 gpl-shared package of the FFmpeg-Builds (BtbN) GitHub "latest" release.
/// </summary>
public static class FfmpegSetup
{
    // Both lock names used by the Creaps apps, always taken in this order (Capture uses the first, Alchemy/Cutline the second).
    static readonly string[] MutexNames = [@"Global\Creaps.FfmpegDownload", @"Local\Creaps.ffmpeg.download"];
    const string ApiUrl = "https://api.github.com/repos/BtbN/FFmpeg-Builds/releases/latest";
    const string FallbackUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl-shared.zip";
    static readonly Regex ReleaseAsset = new(@"^ffmpeg-n(?<v>[\d.]+)-latest-win64-gpl-shared-[\d.]+\.zip$", RegexOptions.IgnoreCase);

    static readonly object _lock = new();
    static Task<bool> _task;
    static volatile bool _busy;
    static DateTime _failedAt = DateTime.MinValue;

    /// <summary>Is a download in progress?</summary>
    public static bool Busy => _busy;
    /// <summary>0..1; -1 if the size is unknown.</summary>
    public static double Progress { get; private set; } = -1;
    public static long Received { get; private set; }
    /// <summary>User-facing description of the last error.</summary>
    public static string LastError { get; private set; }
    /// <summary>State changed (may be raised from any thread). Parameter: whether the download has finished (successfully or not).</summary>
    public static event Action<bool> Changed;

    /// <summary>Short status text such as "Downloading ffmpeg… 42%".</summary>
    public static string StatusText => Progress >= 0
        ? Loc.F("ffmpeg.downloadingPct", Progress * 100)
        : Received > 0 ? Loc.F("ffmpeg.downloadingMb", Received / 1048576.0) : Loc.T("ffmpeg.downloading");

    /// <summary>
    /// Starts the download if ffmpeg is not ready (returns the same task if one is already running).
    /// <paramref name="force"/> false and it failed within the last 60 s, it does not retry and returns null.
    /// </summary>
    public static Task<bool> Ensure(bool force = false)
    {
        lock (_lock)
        {
            if (Ff.Available) return Task.FromResult(true);
            if (_busy && _task != null) return _task;
            if (!force && DateTime.UtcNow - _failedAt < TimeSpan.FromSeconds(60)) return null;
            LastError = null; Progress = -1; Received = 0;
            _busy = true;
            _task = Task.Run(Run);
            Raise(false);
            return _task;
        }
    }

    static void Raise(bool finished) { try { Changed?.Invoke(finished); } catch { } }

    static bool Run()
    {
        bool ok = false;
        try { ok = RunLocked(); }
        catch (Exception e)
        {
            Ff.Log("ffmpeg download: " + e);
            LastError = Loc.T("ffmpeg.downloadFailed");
        }
        if (!ok)
        {
            _failedAt = DateTime.UtcNow;
            LastError ??= Loc.T("ffmpeg.downloadFailed");
        }
        Ff.Reset();
        _busy = false;
        Raise(true);
        return ok && Ff.Available;
    }

    static bool RunLocked()
    {
        var held = new List<Mutex>();
        foreach (var name in MutexNames)
        {
            var m = TryTake(name, TimeSpan.FromMinutes(20));
            if (m != null) held.Add(m);
        }
        if (held.Count == 0) { Ff.Log("ffmpeg download: could not take any lock"); return false; }
        try
        {
            // another Creaps app may have downloaded it in the meantime
            Ff.Reset();
            if (Ff.Available) { Ff.Log("ffmpeg already downloaded by another app: " + Ff.FFmpeg); return true; }
            return Download();
        }
        finally
        {
            for (int i = held.Count - 1; i >= 0; i--) { try { held[i].ReleaseMutex(); } catch { } held[i].Dispose(); }
        }
    }

    /// <summary>Takes a named mutex; null if it cannot be created (e.g. no right for Global\) or the wait times out.</summary>
    static Mutex TryTake(string name, TimeSpan wait)
    {
        Mutex m;
        try { m = new Mutex(false, name); }
        catch (Exception e) { Ff.Log($"ffmpeg download: lock {name} unavailable: {e.Message}"); return null; }
        try { if (m.WaitOne(wait)) return m; }
        catch (AbandonedMutexException) { return m; }
        m.Dispose();
        Ff.Log($"ffmpeg download: timed out waiting for {name}");
        return null;
    }

    static bool Download()
    {
        var target = AppPaths.SharedFfmpeg;
        var parent = Path.GetDirectoryName(target);
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, "ffmpeg.download-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        try
        {
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Creaps-Alchemy/" + AppUpdates.Version);
            var url = ResolveUrl(http);
            Ff.Log("ffmpeg downloading: " + url + " → " + target);

            var zip = Path.Combine(staging, "ffmpeg.zip");
            using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30)))
            using (var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).GetAwaiter().GetResult())
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? -1;
                using var src = resp.Content.ReadAsStream(cts.Token);
                using var dst = File.Create(zip);
                var buf = new byte[1 << 16];
                long got = 0; var last = Stopwatch.StartNew();
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    got += n;
                    if (last.ElapsedMilliseconds > 200)
                    {
                        Received = got; Progress = total > 0 ? Math.Min(0.99, (double)got / total) : -1;
                        Raise(false); last.Restart();
                    }
                }
                Received = got;
                if (total > 0 && got != total) throw new IOException($"incomplete download {got}/{total}");
            }

            // only bin\ffmpeg.exe, ffprobe.exe and the DLLs (ffplay is not needed)
            var outDir = Path.Combine(staging, "ffmpeg");
            Directory.CreateDirectory(outDir);
            using (var za = ZipFile.OpenRead(zip))
                foreach (var e in za.Entries)
                {
                    var name = e.Name;
                    if (name.Length == 0 || !e.FullName.Replace('\\', '/').Contains("/bin/", StringComparison.OrdinalIgnoreCase)) continue;
                    bool want = name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("ffprobe.exe", StringComparison.OrdinalIgnoreCase)
                                || name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                    if (want) e.ExtractToFile(Path.Combine(outDir, name), true);
                }
            File.Delete(zip);
            if (!Works(Path.Combine(outDir, "ffmpeg.exe")) || !File.Exists(Path.Combine(outDir, "ffprobe.exe")))
                throw new IOException("the downloaded ffmpeg does not run");

            if (Directory.Exists(target))
            {
                if (Works(Path.Combine(target, "ffmpeg.exe"))) return true;   // someone put it there in the meantime
                Directory.Delete(target, true);                               // partial/corrupt old copy
            }
            Directory.Move(outDir, target);
            Progress = 1; Raise(false);
            Ff.Log("ffmpeg ready: " + target);
            return true;
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
    }

    /// <summary>gpl-shared package of the latest stable release; fixed "master" URL if the API is unreachable.</summary>
    static string ResolveUrl(HttpClient http)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var json = http.GetStringAsync(ApiUrl, cts.Token).GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            string best = null; Version bestV = null;
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                var m = ReleaseAsset.Match(name);
                if (!m.Success || !Version.TryParse(m.Groups["v"].Value.Contains('.') ? m.Groups["v"].Value : m.Groups["v"].Value + ".0", out var v)) continue;
                if (bestV == null || v > bestV) { bestV = v; best = a.GetProperty("browser_download_url").GetString(); }
            }
            if (best != null) return best;
        }
        catch (Exception e) { Ff.Log("could not fetch ffmpeg release list: " + e.Message); }
        return FallbackUrl;
    }

    static bool Works(string exe)
    {
        try
        {
            if (!File.Exists(exe)) return false;
            using var p = Process.Start(new ProcessStartInfo(exe, "-hide_banner -version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(20000)) { try { p.Kill(true); } catch { } return false; }
            return p.ExitCode == 0;
        }
        catch { return false; }
    }
}
