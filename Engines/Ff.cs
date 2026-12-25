using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Alchemy;

/// <summary>ffmpeg / ffprobe calls.</summary>
public static partial class Ff
{
    static string _ffmpeg, _ffprobe;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Path to ffmpeg; null if not found.</summary>
    public static string FFmpeg => _ffmpeg ??= Find("ffmpeg");
    public static string FFprobe => _ffprobe ??= Find("ffprobe");
    public static bool Available => FFmpeg != null && FFprobe != null;

    /// <summary>Search order: app folder\ffmpeg → shared Creaps folder → PATH. On a Mac first the app package (Contents/Helpers), and Homebrew before PATH.</summary>
    public static IEnumerable<string> SearchDirs()
    {
#if MAC
        yield return BundleDir;
#endif
        yield return Path.Combine(AppContext.BaseDirectory, "ffmpeg");
        yield return AppPaths.SharedFfmpeg;
#if MAC
        yield return "/opt/homebrew/bin";   // apps started from Finder don't get the shell's PATH
        yield return "/usr/local/bin";
#endif
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            yield return dir.Trim().Trim('"');
    }

    static string Find(string exe)
    {
        if (OperatingSystem.IsWindows()) exe += ".exe";
        foreach (var dir in SearchDirs())
        {
            try { var p = Path.Combine(dir, exe); if (File.Exists(p)) return p; } catch { }
        }
        return null;
    }

    /// <summary>Resets the path and GPU caches (after ffmpeg has been downloaded).</summary>
    public static void Reset()
    {
        _ffmpeg = _ffprobe = null;
        _nvenc = _nvencHevc = _nvencAv1 = null;
#if MAC
        _vt = _vtHevc = null; _encoders = null;
#endif
    }

    /// <summary>A path as one command-line argument (quotes and trailing backslashes are legal in Mac file names).</summary>
    public static string Q(string path)
    {
        if (path.IndexOf('"') < 0 && !path.EndsWith('\\')) return "\"" + path + "\"";
        var sb = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in path)
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }

    /// <summary>
    /// If ffmpeg is missing, starts the download or waits for the one in progress; <paramref name="status"/> receives the wait text.
    /// Throws a readable UserError if it cannot be downloaded.
    /// </summary>
    public static void Require(CancellationToken ct, Action<string> status = null)
    {
        if (Available) return;
        var t = FfmpegSetup.Ensure();
        if (t == null) throw new UserError(FfmpegSetup.LastError ?? Loc.T("ffmpeg.missing"));
        while (!t.Wait(250, ct)) status?.Invoke(FfmpegSetup.StatusText);
        status?.Invoke(null);
        if (!t.Result || !Available) throw new UserError(FfmpegSetup.LastError ?? Loc.T("ffmpeg.missing"));
    }

    public static string F(double v) => v.ToString("0.###", Inv);

    // ---------- hardware acceleration ----------
    static bool? _nvenc, _nvencHevc, _nvencAv1;
    public static bool Nvenc => _nvenc ??= Probe("h264_nvenc");
    public static bool NvencHevc => _nvencHevc ??= Probe("hevc_nvenc");
    public static bool NvencAv1 => _nvencAv1 ??= Probe("av1_nvenc");
#if MAC
    static bool? _vt, _vtHevc;
    /// <summary>Apple's media engine with constant quality (Apple Silicon). Intel Macs only offer a fixed bitrate there, so the processor encodes instead.</summary>
    public static bool VideoToolbox { get => _vt ??= Probe("h264_videotoolbox -q:v 60"); set => _vt = value; }   // set: tests
    public static bool VideoToolboxHevc { get => _vtHevc ??= Probe("hevc_videotoolbox -q:v 60"); set => _vtHevc = value; }
    /// <summary>Is hardware video encoding available?</summary>
    public static bool Gpu => VideoToolbox;

    /// <summary>In the app package: Contents/MacOS/Alchemy → Contents/Helpers.</summary>
    public static string BundleDir => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Helpers"));

    static HashSet<string> _encoders;
    /// <summary>Names of the encoders in this ffmpeg (tests may set it).</summary>
    public static HashSet<string> Encoders
    {
        get
        {
            if (_encoders != null) return _encoders;
            if (!Available) return [];
            var (code, output, _) = RunExe(FFmpeg, "-hide_banner -encoders", 20000);
            var set = new HashSet<string>(code != 0 ? [] : output.Split('\n').Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length > 1).Select(p => p[1]));
            return set.Count == 0 ? set : _encoders = set;
        }
        set => _encoders = value;
    }

    /// <summary>Can this ffmpeg write the target? (The Mac build has no JPEG XL encoder, for example.) Unknown counts as yes.</summary>
    public static bool CanWrite(Target t) => t.Id switch { "jxl" => Has("libjxl"), "avif" => Has("libaom-av1"), _ => true };
    static bool Has(string encoder) => Encoders is not { Count: > 0 } e || e.Contains(encoder);
#else
    /// <summary>Is hardware video encoding available?</summary>
    public static bool Gpu => Nvenc;
#endif

    /// <summary>Does the encoder actually work on this computer (is there a GPU)?</summary>
    static bool Probe(string enc)
    {
        try
        {
            var r = RunSimple($"-hide_banner -loglevel error -f lavfi -i color=c=black:s=256x256:r=30 -frames:v 3 -c:v {enc} -f null -", 15000);
            return r.code == 0;
        }
        catch { return false; }
    }

    /// <summary>Probes the GPU in the background ahead of time (so the first conversion does not wait).</summary>
    public static void Warm() => Task.Run(() =>
    {
#if MAC
        _ = Encoders; _ = VideoToolbox; _ = VideoToolboxHevc;
        Log($"start: Alchemy {MacUpdate.Version}, ffmpeg {FFmpeg ?? "missing"}, VideoToolbox H.264 {VideoToolbox} / H.265 {VideoToolboxHevc}");
#else
        _ = Nvenc; _ = NvencHevc; _ = NvencAv1;
#endif
    });

    // ---------- ffprobe ----------
    public static MediaInfo Info(string path)
    {
        var (code, output, why) = RunExe(FFprobe,
            $"-v error -show_entries format=duration,bit_rate:stream=index,codec_type,codec_name,sample_rate,width,height,r_frame_rate,nb_frames,duration:stream_disposition=attached_pic:stream_side_data=rotation:stream_tags=rotate -of json {(Playlist.Is(path) ? Playlist.Options : "")}{Q(Playlist.Open(path))}", 20000);
        if (code != 0 || string.IsNullOrWhiteSpace(output)) { why = why.Trim(); Log($"ffprobe {code} {path}: {(why.Length > 400 ? why[^400..] : why)}"); return null; }
        var mi = new MediaInfo();
        using var doc = JsonDocument.Parse(output);
        var root = doc.RootElement;
        if (root.TryGetProperty("format", out var fmt))
        {
            if (fmt.TryGetProperty("duration", out var d) && double.TryParse(d.GetString(), NumberStyles.Float, Inv, out var dv)) mi.Duration = dv;
            if (fmt.TryGetProperty("bit_rate", out var b) && long.TryParse(b.GetString(), out var bv)) mi.Bitrate = bv;
        }
        if (root.TryGetProperty("streams", out var streams))
            foreach (var s in streams.EnumerateArray())
            {
                var type = s.TryGetProperty("codec_type", out var t) ? t.GetString() : "";
                var codec = s.TryGetProperty("codec_name", out var c) ? c.GetString() : null;
                bool cover = s.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1;
                if (type == "video" && cover) { mi.HasCover = true; continue; }
                if (type == "video" && !mi.HasVideo)
                {
                    mi.HasVideo = true; mi.VCodec = codec;
                    mi.Width = s.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
                    mi.Height = s.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                    int rot = 0;
                    if (s.TryGetProperty("side_data_list", out var sdl))
                        foreach (var sd in sdl.EnumerateArray())
                            if (sd.TryGetProperty("rotation", out var r)) rot = (int)r.GetDouble();
                    if (rot == 0 && s.TryGetProperty("tags", out var tags) && tags.TryGetProperty("rotate", out var rt)) int.TryParse(rt.GetString(), out rot);
                    if (Math.Abs(rot) % 180 == 90) (mi.Width, mi.Height) = (mi.Height, mi.Width);
                    if (s.TryGetProperty("r_frame_rate", out var fr))
                    {
                        var p = (fr.GetString() ?? "").Split('/');
                        if (p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, Inv, out var a) && double.TryParse(p[1], NumberStyles.Float, Inv, out var bb) && bb > 0) mi.Fps = a / bb;
                    }
                    if (s.TryGetProperty("nb_frames", out var nf) && int.TryParse(nf.GetString(), out var nfv)) mi.Frames = nfv;
                    if (mi.Duration <= 0 && s.TryGetProperty("duration", out var sd2) && double.TryParse(sd2.GetString(), NumberStyles.Float, Inv, out var sdv)) mi.Duration = sdv;
                }
                else if (type == "audio" && !mi.HasAudio)
                {
                    mi.HasAudio = true; mi.ACodec = codec;
                    if (s.TryGetProperty("sample_rate", out var sr) && int.TryParse(sr.GetString(), out var srv)) mi.SampleRate = srv;
                    if (mi.Duration <= 0 && s.TryGetProperty("duration", out var ad) && double.TryParse(ad.GetString(), NumberStyles.Float, Inv, out var adv)) mi.Duration = adv;
                }
            }
        if (mi.Duration <= 0 && Playlist.Is(path)) mi.Duration = Playlist.Duration(path);
        return mi;
    }

    // ---------- ffmpeg ----------
    /// <summary>The input argument for a video or audio file ("-i …", with what a stream list needs).</summary>
    public static string In(string path) => (Playlist.Is(path) ? Playlist.Options : "") + "-i " + Q(Playlist.Open(path));

    /// <summary>Tests: when set, <see cref="Run"/> hands the arguments here instead of starting ffmpeg.</summary>
    public static Action<string> Capture;

    /// <summary>
    /// Runs ffmpeg. <paramref name="duration"/> is the expected output duration (s), used for progress.
    /// On failure, throws a UserError with ffmpeg's last lines. <paramref name="folder"/>: where names without a folder in the arguments belong.
    /// </summary>
    public static void Run(string args, double duration, Action<double> progress, CancellationToken ct, string folder = null)
    {
        if (Capture != null) { Capture(args); return; }
        Require(ct);
        bool list = args.Contains(Playlist.Options), lost = false;   // lost parts of a stream are only a warning for ffmpeg
        var psi = new ProcessStartInfo(FFmpeg, $"-hide_banner -nostdin -y -loglevel {(list ? "warning" : "error")} -progress pipe:1 -nostats " + args)
        {
            WorkingDirectory = folder ?? "",
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        Log("ffmpeg " + psi.Arguments);
        using var p = Process.Start(psi) ?? throw new UserError(Loc.T("ffmpeg.startFailed"));
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) { if (list && Playlist.PartLost(e.Data)) lost = true; err.AppendLine(e.Data); if (err.Length > 20000) err.Remove(0, 10000); /* the reason comes last */ } };
        p.BeginErrorReadLine();
        void Line(string line)
        {
            if (duration > 0 && line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12), out var us) && us > 0)
                progress?.Invoke(Math.Clamp(us / 1e6 / duration, 0, 0.995));
        }
#if MAC
        Watch(p, Line, ct);   // ends an ffmpeg that no longer does anything (Mac\Limits.cs)
#else
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        string line;
        while ((line = p.StandardOutput.ReadLine()) != null) Line(line);
        p.WaitForExit();
#endif
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0)
        {
            string e; lock (err) e = err.ToString().Trim();
            Log("ERROR " + p.ExitCode + ": " + e);
            throw new UserError(Explain(e));
        }
        if (lost) { lock (err) Log("parts lost: " + err.ToString().Trim()); throw new UserError(Loc.T("err.playlistLost")); }
    }

    /// <summary>Turns ffmpeg error text into a short explanation (in the selected language).</summary>
    static string Explain(string e)
    {
        if (e.Contains("No such file")) return Loc.T("ff.err.noFile");
        if (e.Contains("Invalid data found")) return Loc.T("ff.err.invalid");
        if (e.Contains("does not contain any stream") || e.Contains("Output file does not contain")) return Loc.T("ff.err.noStream");
        if (e.Contains("matches no streams")) return Loc.T("ff.err.noNeededStream");
        if (e.Contains("Permission denied")) return Loc.T("ff.err.permission");
        if (e.Contains("No space left")) return Loc.T("ff.err.noSpace");
        var last = e.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? Loc.T("ff.err.unknown");
        return last.Length > 160 ? last[..160] + "…" : last;
    }

    public static (int code, string output) RunSimple(string args, int timeoutMs = 60000)
    {
        var r = RunExe(FFmpeg, args, timeoutMs);
        return (r.code, r.err);
    }

    static (int code, string output, string err) RunExe(string exe, string args, int timeoutMs)
    {
        if (exe == null || !File.Exists(exe)) return (-1, "", "ffmpeg missing");
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi);
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-1, "", "timed out"); }
        return (p.ExitCode, outTask.Result, errTask.Result);
    }

    // ---------- log ----------
    static readonly object _logLock = new();
    public static string LogPath => AppPaths.LogFile;
    public static void Log(string s)
    {
        try
        {
            lock (_logLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 2_000_000) fi.Delete();
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {s}\n");
            }
        }
        catch { }
    }
}
