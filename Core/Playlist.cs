using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Alchemy;

/// <summary>
/// Lists (.m3u8): a small text file that names the parts of a video, on the disk or on the internet. Many are not written by the rules (HLS), and
/// ffmpeg refuses those; it also silently skips parts it can't find, waits for ever for the end of an unfinished list and takes the first quality
/// instead of the best one. Here every kind that names a video becomes something ffmpeg reads completely:
///   HLS lists · the same with a byte order mark, UTF-16, empty lines or without its first line · bare lists of parts · a list that only names
///   another list or one video (also on the internet) · parts with any extension or none · names with ?… or %20 behind them.
/// A list of separate videos or songs stands for those files (<see cref="Separate"/>).
/// </summary>
public static class Playlist
{
    public static bool Is(string path) => Path.GetExtension(path).Equals(".m3u8", StringComparison.OrdinalIgnoreCase);

    const string Net = "-protocol_whitelist file,crypto,data,http,https,tcp,tls,httpproxy -rw_timeout 20000000 ";
    /// <summary>
    /// Input options for ffmpeg and ffprobe: parts may be on the internet; a list without an end is read from its start and given up soon;
    /// a part that fails is tried again; a server that doesn't answer is not waited for longer than 20 s.
    /// </summary>
    const string Hls = "-live_start_index 0 -m3u8_hold_counters 3 -max_reload 3 -seg_max_retry 2 ";
    /// <summary>Sites give parts all kinds of extensions (.jpg, .html, none). ffmpeg refuses those to protect other files of the computer.</summary>
    const string AnyName = "-allowed_extensions ALL -allowed_segment_extensions ALL -extension_picky 0 ";

    /// <summary>The input for ffmpeg and ffprobe: what the file needs as options, and what to open.</summary>
    public static (string options, string open) Input(string path)
    {
        if (!Is(path) || IsVideoItself(path)) return ("", path);
        var open = Open(path);
        if (!OnDisk(open) && !_live.ContainsKey(open)) return (Net, open);
        // any name is fine on the internet and next to the list, but a list must not reach into other folders with it
        var home = Path.GetDirectoryName(Path.GetFullPath(path)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return (Net + Hls + (Files(path).All(f => f.StartsWith(home, StringComparison.OrdinalIgnoreCase)) ? AnyName : ""), open);
    }
    public static bool IsOneAtAnAddress(string path) => Open(path) is var open && Remote(open) && !_live.ContainsKey(open);
    public static bool IsInput(string args) => args.Contains(Net);

    /// <summary>ffmpeg's warning (not an error for it) when it leaves a part out.</summary>
    public static bool PartLost(string line) => line.Contains("failed too many times, skipping");

    // ---------- reading ----------
    static bool OnDisk(string path) => !Remote(path) && Is(path) && File.Exists(path);

    static string[] Lines(string path)
    {
        if (!OnDisk(path)) return [];
        try { return Text(Bytes(path)) is string t ? Split(t) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Ff.Log("playlist: " + e.Message); return []; }
    }

    static byte[] Bytes(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);   // another program may still write it
        if (f.Length > 50_000_000) return [0, 1];   // no list is that long
        var b = new byte[f.Length]; int n = f.ReadAtLeast(b, b.Length, false);
        if (n > 2 && b[0] == 0x1F && b[1] == 0x8B)   // saved as the server sent it: packed
        {
            using var z = new System.IO.Compression.GZipStream(new MemoryStream(b, 0, n), System.IO.Compression.CompressionMode.Decompress); using var all = new MemoryStream();
            var buf = new byte[65536]; int r; while ((r = z.Read(buf)) > 0 && all.Length < 50_000_000) all.Write(buf, 0, r);
            return all.ToArray();
        }
        return n == b.Length ? b : b[..n];
    }

    /// <summary>The text in any common encoding; null when it isn't text.</summary>
    static string Text(byte[] b)
    {
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        // UTF-16 without its mark: every second byte is zero
        int n = Math.Min(b.Length, 400) / 2 * 2, even = 0, odd = 0;
        for (int i = 0; i < n; i += 2) { if (b[i] == 0) even++; if (b[i + 1] == 0) odd++; }
        if (n >= 8 && odd > n * 0.45 && even == 0) return Encoding.Unicode.GetString(b);
        if (n >= 8 && even > n * 0.45 && odd == 0) return Encoding.BigEndianUnicode.GetString(b);
        return b.AsSpan().Contains((byte)0) ? null : Encoding.UTF8.GetString(b);
    }

    static string[] Split(string text)
    {
        static string[] Cut(string t) => t.Split('\n', '\r', '\u2028', '\u2029', '\u0085').Select(l => l.Trim().Trim('\uFEFF')).Where(l => l != "").ToArray();
        var lines = Cut(text);
        if (lines.Any(l => l[0] != '#' && !l.Contains("#EXT")) || !text.Contains("#EXT")) return lines;
        // no line of its own for any name: copied into one line, or from the source of a page ("…\n…")
        text = text.Replace("\\r", "").Replace("\\n", "\n").Replace("\\/", "/").Replace("\\\"", "\"").Trim().Trim('"', '\'', '`');
        return Cut(Regex.Replace(text, @"\s*(?=#EXT)", "\n")).SelectMany(l =>
            Regex.Match(l, @"^(#EXTINF:[^,]*,.*?|#EXT(?:[^\s""]|""[^""]*"")+)\s*(?<=[\s,])(\S+)$") is { Success: true } m && !(l.StartsWith("#EXTINF") && !Regex.IsMatch(m.Groups[2].Value, @"[./]")) ? new[] { m.Groups[1].Value.Trim(), m.Groups[2].Value } : [l]).ToArray();
    }

    /// <summary>Not a list at all, but a video that was saved with this extension.</summary>
    static bool IsVideoItself(string path)
    {
        try { return OnDisk(path) && Bytes(path) is { Length: > 1 } b && Text(b) == null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    /// <summary>Written by the rules for streams (HLS); the others are only names, sometimes with a length and a title.</summary>
    static bool HasRules(string[] lines) => lines.Any(l => l.StartsWith("#EXT-X-"));

    static double Seconds(string extinf) => double.TryParse(extinf["#EXTINF:".Length..].Split(',', ' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    /// <summary>A list without rules: do its names look like the parts of one video? (Lists of TV channels give no length or -1, lists of songs minutes.)</summary>
    static bool AreParts(string[] lines)
    {
        var names = Entries(lines).ToList(); var length = lines.Where(l => l.StartsWith("#EXTINF:")).Select(Seconds).ToList();
        if (names.Count < 2) return false;
        var ext = names.Select(Ext).Distinct().ToList();
        if (ext.Count > 1 || length.Any(d => d <= 0)) return false;
        if (ext[0] is "ts" or "m2ts" or "mts") return true;
        // the same name with another number each time
        bool numbered = length.Count == 0 && names.Select(n => Regex.Replace(n.Split('?')[0], @"\d+", "#")).Distinct().Count() == 1;
        return numbered && Formats.KindOf("x." + ext[0]) is not (Kind.Video or Kind.Audio) || length.Count == names.Count && length.All(d => d <= 30) && Formats.KindOf("x." + ext[0]) is not (Kind.Video or Kind.Audio);
    }
    static string Ext(string uri) { var n = uri.Split('?', '#')[0].Split('/', '\\')[^1]; int i = n.LastIndexOf('.'); return i < 0 ? "" : n[(i + 1)..].ToLowerInvariant(); }

    /// <summary>More addresses than this in one list are TV channels, not videos somebody wants to convert.</summary>
    const int MostAddresses = 50;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _origin = new();
    /// <summary>The list a file was made from (<see cref="Separate"/>), otherwise the file itself: results belong next to it.</summary>
    public static string Origin(string path) => _origin.TryGetValue(path, out var list) ? list : path;

    /// <summary>
    /// The files a list of separate videos or songs stands for; empty for a stream. Those on the internet get a small list of their own, named by their title.
    /// </summary>
    public static List<string> Separate(string path)
    {
        var lines = Lines(path); var names = Entries(lines).ToList();
        if (HasRules(lines) || AreParts(lines) || names.Count == 1 && Is(names[0])) return [];
        var res = new List<string>(); bool web = names.Count > 1 && names.Count(Remote) <= MostAddresses; string title = null; int n = 0;
        foreach (var l in lines)
        {
            if (l.StartsWith("#EXTINF:")) { int i = l.LastIndexOf(','); title = i < 0 ? null : l[(i + 1)..].Trim(); }
            if (l[0] == '#') continue;
            n++;
            if (Local(path, l) is string f) { if (File.Exists(f)) res.Add(f); }
            else if (web && l.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var name = string.IsNullOrEmpty(title) ? Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(l.Split('?', '#')[0].TrimEnd('/').Split('/')[^1])) : title;
                name = string.Concat(name.Select(c => c < 32 || "\\/:*?\"<>|".Contains(c) ? '_' : c)).Trim(' ', '.'); if (name.Length > 80) name = name[..80].Trim(' ', '.');
                if (Save(null, ["#EXTM3U", l], $"{n:000}", name == "" ? $"Video {n}" : name) is string one) { _origin[one] = Path.GetFullPath(path); res.Add(one); }
            }
            title = null;
        }
        return res.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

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
            var home = Path.GetDirectoryName(Path.GetFullPath(list));
            string At(string name) => Path.GetFullPath(Path.Combine(home, name));
            var plain = At(uri);
            if (File.Exists(plain)) return plain;
            // names from a website: "part%201.ts?key=…" or "/video/part1.ts", saved as "part 1.ts" and "part1.ts"
            var web = Uri.UnescapeDataString(uri.Split('?', '#')[0]);
            foreach (var name in new[] { uri.Split('?', '#')[0], web, web.Split('/', '\\')[^1] })
                if (name != "" && At(name) is var f && File.Exists(f)) return f;
            return plain;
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
        return lines.Where(l => l.StartsWith("#EXTINF:")).Sum(l => Math.Max(0, Seconds(l)));
    }

    // ---------- before converting ----------
    /// <summary>Stops with a clear message when the list can't become a video; missing parts would otherwise make it shorter without anybody noticing.</summary>
    public static void Check(string path)
    {
        if (!OnDisk(path)) return;
        var lines = Lines(path); var names = Entries(lines).ToList();
        if (names.Count == 0)
        {
            if (IsVideoItself(path)) return;
            long size = new FileInfo(path).Length;
            if (size > 0) try { Bytes(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { throw new UserError(Loc.T("err.playlistRead")); }
            throw new UserError(size == 0 ? Loc.T("err.playlistZero") : Loc.F("err.playlistEmpty", Fmt.Bytes(size), lines.Length));
        }
        if (lines[0].StartsWith('<')) throw new UserError(Loc.T("err.playlistPage"));
        var open = Open(path); var used = Lines(open);
        if (used.Any(l => l.StartsWith("#EXT-X-KEY") || l.StartsWith("#EXT-X-SESSION-KEY") ? Attr(l, "METHOD")?.StartsWith("SAMPLE-AES") == true || Attr(l, "KEYFORMAT") is not (null or "identity") : false))
            throw new UserError(Loc.T("err.playlistDrm"));
        var missing = (OnDisk(open) ? Files(open) : Remote(open) ? [] : new HashSet<string> { open }).Where(f => !File.Exists(f)).ToList();
        if (missing.Count > 0) throw new UserError(Loc.F("err.playlistMissing", missing.Count, Path.GetFileName(missing[0])));
        if (!HasRules(lines) && names.Count > 1 && !AreParts(lines)) throw new UserError(Loc.F("err.playlistMany", names.Count));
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

    // ---------- something ffmpeg reads ----------
    static string Full(string list, string uri) => Local(list, uri) is string f ? "file:" + f.Replace('\\', '/') : uri;
    static string FullLine(string list, string line) => line[0] != '#' ? Full(list, line) : Attr(line, "URI") is { Length: > 0 } u ? line.Replace($"URI=\"{u}\"", $"URI=\"{Full(list, u)}\"") : line;

    /// <summary>What to give to ffmpeg: the list itself, a corrected copy in the temp folder, or the one video it names (a file or an address).</summary>
    public static string Open(string path) => Is(path) ? Open(path, 0) : path;

    static string Open(string path, int depth)
    {
        var lines = Lines(path);
        if (!HasRules(lines))
        {
            var names = Entries(lines).ToList();
            if (names.Count == 1 && depth < 4)
                return Local(path, names[0]) is string f ? OnDisk(f) ? Open(f, depth + 1) : f : Fetch(names[0]) is string got ? Open(got, depth + 1) : names[0];
            return AreParts(lines) ? Save(path, Bare(path, lines)) : path;
        }
        if (IsMaster(lines)) return Best(path, lines);
        return ByTheRules(path, lines) ? path : Save(path, ["#EXTM3U", .. Target(lines), .. lines.Where(l => l != "#EXTM3U").Select(l => FullLine(path, l))]);
    }

    /// <summary>ffmpeg wants the first line to be the very first bytes, a target length, and names that are the names of the files.</summary>
    static bool ByTheRules(string path, string[] lines)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = new byte[8]; if (f.ReadAtLeast(head, 8, false) < 8 || Encoding.ASCII.GetString(head) is not ("#EXTM3U\n" or "#EXTM3U\r")) return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        var home = Path.GetDirectoryName(Path.GetFullPath(path));
        return !Target(lines).Any() && Entries(lines).All(u => Remote(u) || !File.Exists(Local(path, u)) || File.Exists(Path.Combine(home, u)));
    }

    static string[] Target(string[] lines) => lines.Any(l => l.StartsWith("#EXT-X-TARGETDURATION")) ? []
        : [$"#EXT-X-TARGETDURATION:{(int)Math.Ceiling(lines.Where(l => l.StartsWith("#EXTINF:")).Select(Seconds).DefaultIfEmpty(10).Max())}"];

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _length = new();

    /// <summary>Only names, perhaps with lengths: written again as a stream.</summary>
    static IEnumerable<string> Bare(string path, string[] lines)
    {
        var parts = new List<(string uri, double length)>(); double next = 0;
        foreach (var l in lines)
            if (l.StartsWith("#EXTINF:")) next = Seconds(l);
            else if (l[0] != '#') { parts.Add((l, next)); next = 0; }
        // without lengths the parts themselves are asked, otherwise the length of the video would be a guess
        var length = parts.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(p => p.length > 0 ? p.length
            : Local(path, p.uri) is string f && File.Exists(f) && parts.Count <= 500 ? _length.GetOrAdd(f, _ => Ff.Info(f)?.Duration is > 0 and var d ? d : 10) : 10).ToList();
        return ["#EXTM3U", "#EXT-X-VERSION:3", $"#EXT-X-TARGETDURATION:{(int)Math.Ceiling(length.Max())}",
            .. parts.SelectMany((p, i) => new[] { $"#EXTINF:{Ff.F(length[i])},", Full(path, p.uri) }), "#EXT-X-ENDLIST"];
    }

    /// <summary>Of several qualities only the best one and its default sound, so "the first picture" is always the right one.</summary>
    static string Best(string path, string[] lines)
    {
        var best = Variants(path, lines).FirstOrDefault();
        if (best.uri == null) return path;
        var l = new List<string> { "#EXTM3U" };
        if (Attr(best.inf, "AUDIO") is string group)
        {
            var sounds = lines.Where(x => x.StartsWith("#EXT-X-MEDIA:") && Attr(x, "TYPE") == "AUDIO" && Attr(x, "GROUP-ID") == group).ToList();
            if ((sounds.FirstOrDefault(x => Attr(x, "DEFAULT") == "YES") ?? sounds.FirstOrDefault()) is string sound) l.Add(FullLine(path, sound));
        }
        l.Add(Regex.Replace(best.inf, ",(SUBTITLES|CLOSED-CAPTIONS|VIDEO)=(\"[^\"]*\"|[^,]*)", ""));
        // the list of that quality can need correcting too
        l.Add(Local(path, best.uri) is string f && OnDisk(f) ? Full(path, Open(f, 3)) : Full(path, best.uri));
        return Save(path, l);
    }

    // ---- lists on the internet ----
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _fetched = new();
    /// <summary>Addresses that are lists ffmpeg should read itself, because they still grow.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _live = new();
    static readonly Lazy<HttpClient> _http = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(15) });

    /// <summary>A copy of the list at an address, with full addresses inside; null when it is something else (a video), still grows, or can't be reached.</summary>
    static string Fetch(string url)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
        if (_fetched.TryGetValue(url, out var known) && File.Exists(known)) return known;
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var a = _http.Value.Send(new HttpRequestMessage(HttpMethod.Get, url), HttpCompletionOption.ResponseHeadersRead, stop.Token);
            if (!a.IsSuccessStatusCode) { Ff.Log($"playlist: the server answered {(int)a.StatusCode}"); return null; }
            using var s = a.Content.ReadAsStream(stop.Token);
            using var all = new MemoryStream(); var buf = new byte[65536]; int n;
            while ((n = s.Read(buf)) > 0)
            {
                all.Write(buf, 0, n);
                if (all.Length >= 16 && !Encoding.UTF8.GetString(all.GetBuffer(), 0, 16).TrimStart('\uFEFF', '\r', '\n', ' ').StartsWith("#EXT") || all.Length > 20_000_000) return null;
            }
            var lines = Split(Encoding.UTF8.GetString(all.ToArray()));
            if (lines.Length == 0 || !lines[0].StartsWith("#EXT")) return null;
            if (HasRules(lines) && !IsMaster(lines) && !lines.Contains("#EXT-X-ENDLIST")) { _live[url] = true; return null; }
            var from = a.RequestMessage?.RequestUri ?? new Uri(url);
            // a list from the internet names only things on the internet, never files of this computer
            string Web(string u) => Uri.TryCreate(from, u, out var x) && x.Scheme is "http" or "https" or "data" or "skd" ? x.AbsoluteUri : from.AbsoluteUri;
            var copy = Save(null, lines.Select(l => l[0] != '#' ? Web(l) : Attr(l, "URI") is { Length: > 0 } u ? l.Replace($"URI=\"{u}\"", $"URI=\"{Web(u)}\"") : l));
            return copy == null ? null : _fetched[url] = copy;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UriFormatException or InvalidOperationException) { Ff.Log("playlist: " + e.Message); return null; }
    }

    /// <summary>Writes a list to the temp folder and tells its path; <paramref name="orElse"/> when that is not possible.</summary>
    static string Save(string orElse, IEnumerable<string> lines, string number = "", string name = null)
    {
        var text = string.Join("\n", lines) + "\n";
        var dir = Path.Combine(Temp.Dir, "playlists");
        var id = System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..24] + number;
        if (name != null) dir = Path.Combine(dir, id);
        var file = Path.Combine(dir, (name ?? id) + ".m3u8");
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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ff.Log("playlist: " + e.Message); return File.Exists(file) ? file : orElse; }
    }
}
