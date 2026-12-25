using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Alchemy;

/// <summary>
/// HLS streams (.m3u8): a small text file that lists the parts of a video, on the disk or on the internet.
/// ffmpeg reads them, but it silently skips parts it can't find, waits for ever for the end of an unfinished list and takes the first quality
/// instead of the best one. The rules here prevent that.
/// </summary>
public static class Playlist
{
    public static bool Is(string path) => Path.GetExtension(path).Equals(".m3u8", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Input options for ffmpeg and ffprobe: parts may be on the internet; a list without an end is read from its start and given up soon;
    /// a part that fails is tried again; a server that doesn't answer is not waited for longer than 20 s.
    /// </summary>
    public const string Options = "-protocol_whitelist file,crypto,data,http,https,tcp,tls,httpproxy -live_start_index 0 -m3u8_hold_counters 3 -max_reload 3 -seg_max_retry 2 -rw_timeout 20000000 ";

    /// <summary>ffmpeg's warning (not an error for it) when it leaves a part out.</summary>
    public static bool PartLost(string line) => line.Contains("failed too many times, skipping");

    // ---------- reading ----------
    static string[] Lines(string path)
    {
        try { return new FileInfo(path).Length > 20_000_000 ? [] : File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l != "").ToArray(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>A stream, not a music player's list of songs (those use the same extension).</summary>
    public static bool IsStream(string path) => Lines(path).Any(l => l.StartsWith("#EXT-X-"));

    static bool IsMaster(string[] lines) => lines.Any(l => l.StartsWith("#EXT-X-STREAM-INF"));
    static string Attr(string line, string name) => Regex.Match(line, $"[:,]{name}=(?:\"([^\"]*)\"|([^,]*))") is { Success: true } m ? m.Groups[1].Value + m.Groups[2].Value : null;
    static bool Remote(string uri) => uri.Contains("://") && !uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Full path of an entry on the disk; null when it is on the internet.</summary>
    static string Local(string list, string uri)
    {
        if (Remote(uri)) return null;
        try
        {
            if (uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return new Uri(uri).LocalPath;
            if (uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) uri = uri[5..];
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(list)), uri));
        }
        catch (Exception e) when (e is ArgumentException or UriFormatException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>Everything a list names: parts, other lists, keys, start segments.</summary>
    static IEnumerable<string> Entries(string[] lines) => lines.Select(l => l[0] != '#' ? l : l.StartsWith("#EXT-X-") ? Attr(l, "URI") : null).Where(u => !string.IsNullOrEmpty(u));

    /// <summary>The files on the disk that belong to the stream, the lists inside it included (whether they exist or not).</summary>
    public static HashSet<string> Files(string path)
    {
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(string list, int depth)
        {
            foreach (var f in Entries(Lines(list)).Select(u => Local(list, u)))
                if (f != null && all.Add(f) && Is(f) && depth < 3) Walk(f, depth + 1);
        }
        Walk(path, 0);
        all.Remove(Path.GetFullPath(path));
        return all;
    }

    /// <summary>Size of the list and its parts on the disk.</summary>
    public static long Size(string path)
    {
        long n = 0;
        foreach (var f in Files(path).Append(path)) try { n += new FileInfo(f).Length; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return n;
    }

    /// <summary>Seconds, added up from the list (ffprobe tells none for a list without an end); 0 when unknown.</summary>
    public static double Duration(string path)
    {
        var open = Open(path); var lines = Lines(open);
        if (IsMaster(lines)) { var v = Variants(open, lines).Select(x => Local(open, x.uri)).FirstOrDefault(); lines = v != null ? Lines(v) : []; }
        return lines.Where(l => l.StartsWith("#EXTINF:")).Sum(l => double.TryParse(l[8..].Split(',')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0);
    }

    // ---------- before converting ----------
    /// <summary>Stops with a clear message when parts are missing on the disk; otherwise the result would be shorter without anybody noticing.</summary>
    public static void Check(string path)
    {
        if (!Is(path) || !File.Exists(path)) return;
        if (!IsStream(path)) throw new UserError(Loc.T("err.playlistNotVideo"));
        var missing = Files(Open(path)).Where(f => !File.Exists(f)).ToList();
        if (missing.Count > 0) throw new UserError(Loc.F("err.playlistMissing", missing.Count, Path.GetFileName(missing[0])));
    }

    // ---------- several qualities ----------
    /// <summary>The qualities of a master list, best first; those whose list is not on the disk come last.</summary>
    static List<(string inf, string uri)> Variants(string path, string[] lines)
    {
        var l = new List<(string inf, string uri)>();
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].StartsWith("#EXT-X-STREAM-INF") && lines.Skip(i + 1).FirstOrDefault(x => x[0] != '#') is string uri) l.Add((lines[i], uri));
        long Pixels(string inf) => Attr(inf, "RESOLUTION")?.Split('x') is [var w, var h] && long.TryParse(w, out var a) && long.TryParse(h, out var b) ? a * b : 0;
        long Rate(string inf) => long.TryParse(Attr(inf, "BANDWIDTH"), out var r) ? r : 0;
        return l.OrderByDescending(v => Local(path, v.uri) is not string f || File.Exists(f)).ThenByDescending(v => Pixels(v.inf)).ThenByDescending(v => Rate(v.inf)).ToList();
    }

    /// <summary>
    /// What to give to ffmpeg. A list that offers several qualities is replaced by one (in the temp folder) with only the best quality and its
    /// default sound, so "the first picture" is always the right one. Everything else is returned as it is.
    /// </summary>
    public static string Open(string path)
    {
        if (!Is(path)) return path;
        var lines = Lines(path);
        if (!IsMaster(lines)) return path;
        var best = Variants(path, lines).FirstOrDefault();
        if (best.uri == null) return path;
        string Full(string uri) => Local(path, uri) is string f ? "file:" + f.Replace('\\', '/') : uri;
        var sb = new StringBuilder("#EXTM3U\n");
        var inf = Regex.Replace(best.inf, ",(SUBTITLES|CLOSED-CAPTIONS|VIDEO)=(\"[^\"]*\"|[^,]*)", "");
        if (Attr(best.inf, "AUDIO") is string group)
        {
            var sounds = lines.Where(l => l.StartsWith("#EXT-X-MEDIA:") && Attr(l, "TYPE") == "AUDIO" && Attr(l, "GROUP-ID") == group).ToList();
            var sound = sounds.FirstOrDefault(l => Attr(l, "DEFAULT") == "YES") ?? sounds.FirstOrDefault();
            if (sound != null) sb.Append(Attr(sound, "URI") is string u ? sound.Replace($"URI=\"{u}\"", $"URI=\"{Full(u)}\"") : sound).Append('\n');
        }
        sb.Append(inf).Append('\n').Append(Full(best.uri)).Append('\n');
        var text = sb.ToString();
        var dir = Path.Combine(Temp.Dir, "playlists");
        var file = Path.Combine(dir, System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..24] + ".m3u8");
        try
        {
            // the name comes from the content: a file that is there is the right one, and jobs running at once can share it
            if (File.Exists(file)) return file;
            Directory.CreateDirectory(dir);
            var tmp = file + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            File.Move(tmp, file, true);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ff.Log("playlist: " + e.Message); return File.Exists(file) ? file : path; }
    }
}
