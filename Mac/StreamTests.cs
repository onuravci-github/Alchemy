#if LOCAL_TESTS
using System.Net;
using System.Net.Sockets;

namespace Alchemy;

/// <summary>
/// TS and HLS (.m3u8) in both directions, with the cases ffmpeg alone gets wrong: missing parts, lists without an end, several qualities.
/// Shared: the Mac self-test runs it, and the Windows one when its local Tests folder is there.
/// </summary>
static class StreamTests
{
    /// <summary><paramref name="box"/> must be new or empty.</summary>
    public static void Run(string box, Action<string, bool, object> check)
    {
        string src = Path.Combine(box, "stream-in"), res = Path.Combine(box, "stream-out");
        Directory.CreateDirectory(src); Directory.CreateDirectory(res);
        var s = new Settings { OutputMode = 2, CustomDir = res, UseGpu = Program.S.UseGpu };
        string Q(string p) => Ff.Q(p);
        void F(string args) => Ff.Run(args, 0, null, default);

        Item Do(string path, Target t, Action<Options> opt = null)
        {
            var it = new Item { Path = path, Size = 1, Kind = Formats.KindOf(path), Opt = new Options() };
            Batch.LoadInfo([it], s, a => a()); opt?.Invoke(it.Opt); it.Target = t;
            Batch.RunAll(new Runner(s), [it], default).Wait(60_000);
            return it;
        }
        // really decodes the pictures
        int Pictures(string f)
        {
            var tmp = Temp.Folder();
            try { Ff.Run($"{Ff.In(f)} -map 0:v:0 -fps_mode passthrough -vf scale=16:16 {Q(Path.Combine(tmp, "p%05d.bmp"))}", 0, null, default); return Directory.GetFiles(tmp).Length; }
            finally { Temp.Delete(tmp); }
        }
        void Good(string name, Item it, int pictures, int height = 360, string codec = null)
        {
            if (!it.IsDone) { check(name, false, it.StateText); return; }
            var i = Ff.Info(it.Outputs[0]); int n = Pictures(it.Outputs[0]);
            check(name, i is { HasVideo: true, HasAudio: true } && Math.Abs(n - pictures) <= 1 && i.Height == height && Math.Abs(i.Duration - pictures / 30.0) < 0.2 && (codec == null || i.VCodec == codec),
                $"{Path.GetFileName(it.Outputs[0])}, {it.Outputs.Count} files, {n} pictures, {i?.Duration:0.00} s, {i?.Width}x{i?.Height}, {i?.VCodec}/{i?.ACodec}");
        }

        // a key picture every 2 s, 15 s long
        var mp4 = Path.Combine(src, "100% ğ video.mp4");
        F($"-f lavfi -i testsrc2=s=640x360:r=30:d=15 -f lavfi -i sine=d=15 -c:v libx264 -preset ultrafast -g 60 -keyint_min 60 -sc_threshold 0 -pix_fmt yuv420p -c:a aac {Q(mp4)}");

        // ---- saving as TS and M3U8 ----
        var ts = Do(mp4, Formats.Ts); Good("mp4 → ts", ts, 450, codec: "h264");
        var hls = Do(mp4, Formats.Hls); Good("mp4 → m3u8, without encoding", hls, 450, codec: "h264");
        check("m3u8: a folder with the list and its parts", hls.IsDone && hls.OutputFolder != null && Playlist.Is(hls.Outputs[0]) && hls.Outputs.Count >= 3 && Playlist.Files(hls.Outputs[0]).SetEquals(hls.Outputs.Skip(1)), string.Join(" ", hls.Outputs.Select(Path.GetFileName)));
        var small = Do(mp4, Formats.Hls, o => o.VideoHeight = 240); Good("mp4 → m3u8, 240p", small, 450, 240, "h264");
        check("m3u8: encoded parts of 6 s", small.Outputs.Count == 4, small.Outputs.Count - 1);
        var limit = Do(mp4, Formats.Hls, o => o.SizeLimitMb = 1); Good("mp4 → m3u8, at most 1 MB", limit, 450); check("m3u8: the parts count for the size", limit.IsDone && limit.OutSize <= 1024 * 1024, limit.OutSize);
        Good("mp4 → m3u8, trimmed", Do(mp4, Formats.Hls, o => { o.TrimStart = 2; o.TrimEnd = 7; }), 150);

        // ---- opening them again ----
        if (!ts.IsDone || !hls.IsDone) return;
        Good("ts → mp4", Do(ts.Outputs[0], Formats.Mp4), 450, codec: "h264");
        Good("ts → m3u8", Do(ts.Outputs[0], Formats.Hls), 450);
        Good("m3u8 → mp4", Do(hls.Outputs[0], Formats.Mp4), 450, codec: "h264");
        Good("m3u8 → ts", Do(hls.Outputs[0], Formats.Ts), 450);
        Good("m3u8 → mkv, trimmed", Do(hls.Outputs[0], Formats.Mkv, o => { o.TrimStart = 3; o.TrimEnd = 9; }), 180);
        var mp3 = Do(hls.Outputs[0], Formats.Mp3); check("m3u8 → mp3", mp3.IsDone && Math.Abs(Ff.Info(mp3.Outputs[0]).Duration - 15) < 0.2, mp3.StateText);

        // ---- lists that ffmpeg alone gets wrong ----
        var dir = Path.Combine(src, "yayın %20 x"); Directory.CreateDirectory(dir);
        foreach (var f in hls.Outputs) File.Copy(f, Path.Combine(dir, Playlist.Is(f) ? "tam.m3u8" : Path.GetFileName(f)));
        var full = File.ReadAllLines(Path.Combine(dir, "tam.m3u8")); var part = full.Where(l => l.EndsWith(".ts")).ToArray();
        string List(string name, IEnumerable<string> lines) { var p = Path.Combine(dir, name); File.WriteAllLines(p, lines); return p; }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var noEnd = Do(List("sonsuz.m3u8", full.Where(l => !l.Contains("ENDLIST") && !l.Contains("PLAYLIST-TYPE"))), Formats.Mp4);
        Good("list without an end: from the start, everything", noEnd, 450); check("list without an end: length known, ends soon", Math.Abs((noEnd.Info?.Duration ?? 0) - 15) < 0.3 && clock.Elapsed.TotalSeconds < 45, $"{noEnd.Info?.Duration:0.0} s long, took {clock.Elapsed.TotalSeconds:0} s");

        var gone = Do(List("eksik.m3u8", full.Select(l => l == part[1] ? "yok.ts" : l)), Formats.Mp4);
        check("missing part: a clear message, no short video", gone.IsError && gone.Message == Loc.F("err.playlistMissing", 1, "yok.ts") && gone.Outputs.Count == 0, gone.StateText);

        // ---- lists that are not written by the rules (ffmpeg alone refuses all of these) ----
        var bare = full.Where(l => l == "#EXTM3U" || l.StartsWith("#EXTINF") || !l.StartsWith('#')).ToArray();
        void Opens(string name, string list, int pictures = 450) => Good("opens: " + name, Do(list, Formats.Mp4), pictures);
        string Bytes(string name, string text, System.Text.Encoding e) { var p = Path.Combine(dir, name); File.WriteAllText(p, text, e); return p; }
        var text = string.Join("\n", full);
        Opens("only names and lengths", List("sade.m3u8", bare)); Opens("only names", List("adlar.m3u8", part));
        Opens("byte order mark", Bytes("bom.m3u8", text, new System.Text.UTF8Encoding(true))); Opens("UTF-16", Bytes("utf16.m3u8", text, System.Text.Encoding.Unicode));
        Opens("empty lines first", Bytes("bosluk.m3u8", "\r\n\r\n" + text.Replace("\n", "\r\n"), new System.Text.UTF8Encoding(false)));
        Opens("no first line", List("basliksiz.m3u8", full.Skip(1))); Opens("no target length", List("suresiz.m3u8", full.Where(l => !l.Contains("TARGETDURATION"))));
        Opens("names another list", List("tek.m3u8", ["#EXTM3U", "tam.m3u8"])); Opens("names one video", List("tekvideo.m3u8", ["#EXTM3U", "#EXTINF:-1,Film", Path.Combine("..", Path.GetFileName(mp4))]));
        foreach (var p in part) { File.Copy(Path.Combine(dir, p), Path.Combine(dir, p.Replace(".ts", ".jpg"))); File.Copy(Path.Combine(dir, p), Path.Combine(dir, p.Replace(".ts", ""))); File.Copy(Path.Combine(dir, p), Path.Combine(dir, p.Replace("part_", "bir parça "))); }
        Opens("parts called .jpg", List("jpg.m3u8", full.Select(l => l.StartsWith('#') ? l : l.Replace(".ts", ".jpg")))); Opens("parts without extension", List("uzantisiz.m3u8", full.Select(l => l.StartsWith('#') ? l : l.Replace(".ts", ""))));
        Opens("names from a website", List("site.m3u8", full.Select(l => l.StartsWith('#') ? l : "/video/" + Uri.EscapeDataString(l.Replace("part_", "bir parça ")) + "?key=1&x=2")));
        Opens("everything in one line", Bytes("teksatir.m3u8", string.Join(" ", full), new System.Text.UTF8Encoding(false))); Opens("one line without spaces", Bytes("bitisik.m3u8", string.Concat(full), new System.Text.UTF8Encoding(false)));
        Opens("copied from the source of a page", Bytes("kacisli.m3u8", "\"" + text.Replace("\n", "\\n") + "\"", new System.Text.UTF8Encoding(false)));
        Opens("UTF-16 without its mark", Bytes("utf16le.m3u8", text, new System.Text.UnicodeEncoding(false, false))); Opens("UTF-16 big endian without its mark", Bytes("utf16be.m3u8", text, new System.Text.UnicodeEncoding(true, false)));
        using (var z = new System.IO.Compression.GZipStream(File.Create(Path.Combine(dir, "gz.m3u8")), System.IO.Compression.CompressionLevel.Fastest)) z.Write(System.Text.Encoding.UTF8.GetBytes(text)); Opens("packed (gzip)", Path.Combine(dir, "gz.m3u8"));
        File.Copy(ts.Outputs[0], Path.Combine(dir, "ts-video.m3u8")); Opens("a TS video with this extension", Path.Combine(dir, "ts-video.m3u8")); File.Copy(mp4, Path.Combine(dir, "mp4-video.m3u8")); Opens("an MP4 video with this extension", Path.Combine(dir, "mp4-video.m3u8"));
        using (new FileStream(Path.Combine(dir, "tam.m3u8"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) Opens("while another program has it open", Path.Combine(dir, "tam.m3u8"));

        // what can't become a video says why, and every list is accepted into the window
        void Says(string name, string list, string message) { var it = Do(list, Formats.Mp4); check("says why: " + name, it.IsError && it.Message == message && Batch.Scan([list], new()) is { skipped: 0, found.Count: 1 }, it.StateText); }
        Says("0 bytes", List("bos.m3u8", []), Loc.T("err.playlistZero")); var only = Bytes("yalniz.m3u8", "#EXTM3U\n", new System.Text.UTF8Encoding(false)); Says("no address", only, Loc.F("err.playlistEmpty", Fmt.Bytes(8), 1));
        Says("web page", List("sayfa.m3u8", ["<!DOCTYPE html>", "<html>", "</html>"]), Loc.T("err.playlistPage"));
        Says("copy protected", List("drm.m3u8", full.Take(1).Append("#EXT-X-KEY:METHOD=SAMPLE-AES,URI=\"skd://x\",KEYFORMAT=\"com.apple.streamingkeydelivery\"").Concat(full.Skip(1))), Loc.T("err.playlistDrm"));
        Says("TV channels", List("kanallar.m3u8", Enumerable.Range(1, 60).SelectMany(n => new[] { $"#EXTINF:-1 tvg-id=\"{n}\",Kanal {n}", $"http://127.0.0.1:9/{n}.ts" }).Prepend("#EXTM3U")), Loc.F("err.playlistMany", 60));

        // ---- several qualities, the worst first, with the sound in a list of its own ----
        var low = Path.Combine(dir, "low.ts"); F($"-i {Q(mp4)} -an -vf scale=160:90 -c:v libx264 -preset ultrafast {Q(low)}");
        var sound = Path.Combine(dir, "sound.ts"); F($"-i {Q(mp4)} -vn -c:a aac {Q(sound)}");
        string[] One(string f) => ["#EXTM3U", "#EXT-X-VERSION:3", "#EXT-X-TARGETDURATION:16", "#EXTINF:15,", f, "#EXT-X-ENDLIST"];
        var high = Path.Combine(dir, "high.ts"); F($"-i {Q(mp4)} -an -c copy {Q(high)}");
        List("low.m3u8", One("low.ts")); List("high.m3u8", One("high.ts")); List("sound.m3u8", One("sound.ts"));
        var master = List("ana.m3u8", ["#EXTM3U", "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",NAME=\"tr\",DEFAULT=YES,URI=\"sound.m3u8\"", "#EXT-X-STREAM-INF:BANDWIDTH=100000,RESOLUTION=160x90,AUDIO=\"a\"", "low.m3u8", "#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=640x360,AUDIO=\"a\"", "high.m3u8"]);
        Good("several qualities: the best one, with its sound", Do(master, Formats.Mp4), 450);

        // ---- parts on the internet ----
        // (a server of our own that answers every request at once, like real ones: ffmpeg asks for the next part while it still reads one)
        var web = new TcpListener(IPAddress.Loopback, 0); web.Start(); int port = ((IPEndPoint)web.LocalEndpoint).Port;
        var asked = new System.Collections.Concurrent.ConcurrentQueue<string>(); var since = System.Diagnostics.Stopwatch.StartNew();
        void Answer(TcpClient c)
        {
            try
            {
                using (c)
                {
                    var net = c.GetStream(); var r = new StreamReader(net, System.Text.Encoding.Latin1);
                    while (r.ReadLine() is string line && line != "")
                    {
                        string name = Path.GetFileName(line.Split(' ')[1]), f = Path.Combine(dir, name); long skip = 0; while (r.ReadLine() is string h && h != "") if (h.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase)) _ = long.TryParse(h[13..].Split('-')[0], out skip);
                        bool there = File.Exists(f); var b = there ? File.ReadAllBytes(f) : [];
                        // like real servers it can start in the middle, except for "kopuk": that one breaks off
                        bool cut = name.StartsWith("kopuk"), range = there && !cut; int from = range ? (int)Math.Min(skip, b.Length) : 0, size = b.Length; b = b[from..(cut ? size / 2 : size)];
                        asked.Enqueue($"{since.Elapsed.TotalSeconds:0.0} s {name}");
                        net.Write(System.Text.Encoding.Latin1.GetBytes($"HTTP/1.1 {(!there ? "404 Not Found" : range ? "206 Partial Content" : "200 OK")}\r\nContent-Type: video/mp2t\r\n{(range ? $"Accept-Ranges: bytes\r\nContent-Range: bytes {from}-{size - 1}/{size}\r\n" : "")}Content-Length: {size - from}\r\n\r\n")); net.Write(b);
                        if (cut) return;
                        asked.Enqueue($"{since.Elapsed.TotalSeconds:0.0} s {name} sent");
                    }
                }
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or IndexOutOfRangeException) { }
        }
        new Thread(() => { try { while (true) { var c = web.AcceptTcpClient(); new Thread(() => Answer(c)) { IsBackground = true }.Start(); } } catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { } }) { IsBackground = true }.Start();
        var online = Do(List("web.m3u8", full.Select(l => l.EndsWith(".ts") ? $"http://127.0.0.1:{port}/{l}" : l)), Formats.Mp4);
        Good("parts on the internet", online, 450);
        string at = $"http://127.0.0.1:{port}/";
        Good("the whole list on the internet", Do(List("adres.m3u8", ["#EXTM3U", at + "tam.m3u8"]), Formats.Mp4), 450);
        Good("several qualities on the internet: the best one", Do(List("adres2.m3u8", [at + "ana.m3u8"]), Formats.Mp4), 450);
        Good("bare list on the internet, parts called .jpg", Do(List("adres3.m3u8", part.Select(p => at + p.Replace(".ts", ".jpg"))), Formats.Mp4), 450);
        // separate videos on the internet: one row each, results next to the list
        File.Copy(mp4, Path.Combine(dir, "film.mp4")); var several = List("filmler.m3u8", ["#EXTM3U", "#EXTINF:-1,Birinci: film?", at + "film.mp4", "#EXTINF:-1,", at + "tam.m3u8"]);
        var rows = Batch.Scan([several], new()).found.Select(f => f.path).ToList();
        check("separate videos on the internet: a row each", rows.Select(Path.GetFileName).SequenceEqual(["Birinci_ film_.m3u8", "tam.m3u8"]), string.Join(" | ", rows.Select(Path.GetFileName)));
        foreach (var r in rows) Good("separate video on the internet", Do(r, Formats.Mp4), 450);
        F($"-i {Q(mp4)} -c copy -movflags +faststart {Q(Path.Combine(dir, "kopuk.mp4"))}"); File.Copy(mp4, Path.Combine(dir, "kopuk2.mp4"));
        foreach (var name in new[] { "kopuk.mp4", "kopuk2.mp4" }) { var it = Do(List(name + ".m3u8", [at + name]), Formats.Mp4); check("connection breaks off: no half or empty video (" + name + ")", it.IsError && it.Outputs.Count == 0, it.StateText); }
        check("separate videos: results belong next to the list", rows.All(r => new Runner(new Settings()).OutDir(r) == dir), null);
        List("canli.m3u8", full.Where(l => !l.Contains("ENDLIST") && !l.Contains("PLAYLIST-TYPE"))); var live = List("adres-canli.m3u8", ["#EXTM3U", at + "canli.m3u8"]);
        var endless = Do(live, Formats.Mp4); check("live broadcast without an end time: says what to do", endless.IsError && endless.Message == Loc.T("err.playlistLive"), endless.StateText);
        Good("live broadcast, 5 s of it", Do(live, Formats.Mp4, o => o.TrimEnd = 5), 150);
        var dead = Do(List("olu.m3u8", ["#EXTM3U", at + "yok.m3u8"]), Formats.Mp4); check("address that is gone: a clear message", dead.IsError && dead.Message == Loc.T("err.playlistLost"), dead.StateText);
        if (!online.IsDone) Console.WriteLine($"     after {since.Elapsed.TotalSeconds:0.0} s; asked for: {string.Join(" | ", asked)}\n     log: {string.Join("\n     ", File.ReadLines(Ff.LogPath).TakeLast(8))}");
        var lost = Do(List("web-eksik.m3u8", full.Select(l => l.EndsWith(".ts") ? $"http://127.0.0.1:{port}/{(l == part[1] ? "yok.ts" : l)}" : l)), Formats.Mp4);
        check("lost part on the internet: a clear message, no short video", lost.IsError && lost.Message == Loc.T("err.playlistLost") && lost.Outputs.Count == 0, lost.StateText);
        web.Stop();

        // ---- adding a folder ----
        var own = Path.Combine(src, "klasör"); Directory.CreateDirectory(own);
        foreach (var f in hls.Outputs) File.Copy(f, Path.Combine(own, Path.GetFileName(f)));
        File.Copy(ts.Outputs[0], Path.Combine(own, "ayrı.ts")); 
        F($"-i {Q(mp4)} -vn -t 2 {Q(Path.Combine(own, "a.mp3"))}"); F($"-i {Q(mp4)} -vn -t 2 {Q(Path.Combine(own, "b.mp3"))}"); File.WriteAllText(Path.Combine(own, "müzik.m3u8"), "#EXTM3U\n#EXTINF:200,a\na.mp3\n#EXTINF:180,b\nb.mp3\n");
        var (found, skipped) = Batch.Scan([own], new());
        check("folder: the stream, other videos and songs, not the parts", found.Count == 4 && skipped == 0 && found.Any(f => f.path.EndsWith("ayrı.ts")) && found.First(f => Playlist.Is(f.path)).size == hls.OutSize, string.Join(" ", found.Select(f => Path.GetFileName(f.path))) + $", {skipped} skipped");
        check("list of songs: stands for its songs", Batch.Scan([Path.Combine(own, "müzik.m3u8")], new()).found.Select(f => Path.GetFileName(f.path)).SequenceEqual(["a.mp3", "b.mp3"]), null);
        check("folder: added again, still no parts", Batch.Scan([own], found.Select(f => f.path).ToHashSet()).found.Count == 0, null);

        // ---- stopping ----
        var stop = new Item { Path = mp4, Kind = Kind.Video, Opt = new Options { Quality = 3, FastCopy = false }, Target = Formats.Hls, Info = Ff.Info(mp4) };
        using var cts = new CancellationTokenSource(); int before = Directory.GetDirectories(res).Length;
        var run = Batch.RunAll(new Runner(s), [stop], cts.Token);
        for (int i = 0; i < 200 && stop.OutputFolder == null; i++) Thread.Sleep(10);
        Thread.Sleep(150); cts.Cancel(); run.Wait(15_000);
        check("stopped: no half stream is left", stop.State == State.Cancelled && Directory.GetDirectories(res).Length == before, stop.State);
    }
}
#endif
