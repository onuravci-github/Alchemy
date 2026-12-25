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
                        string name = Path.GetFileName(line.Split(' ')[1]), f = Path.Combine(dir, name); while (r.ReadLine() is string h && h != "") { }
                        bool there = File.Exists(f); var b = there ? File.ReadAllBytes(f) : [];
                        asked.Enqueue($"{since.Elapsed.TotalSeconds:0.0} s {name}");
                        net.Write(System.Text.Encoding.Latin1.GetBytes($"HTTP/1.1 {(there ? "200 OK" : "404 Not Found")}\r\nContent-Type: video/mp2t\r\nContent-Length: {b.Length}\r\n\r\n")); net.Write(b);
                        asked.Enqueue($"{since.Elapsed.TotalSeconds:0.0} s {name} sent");
                    }
                }
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or IndexOutOfRangeException) { }
        }
        new Thread(() => { try { while (true) { var c = web.AcceptTcpClient(); new Thread(() => Answer(c)) { IsBackground = true }.Start(); } } catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { } }) { IsBackground = true }.Start();
        var online = Do(List("web.m3u8", full.Select(l => l.EndsWith(".ts") ? $"http://127.0.0.1:{port}/{l}" : l)), Formats.Mp4);
        Good("parts on the internet", online, 450);
        if (!online.IsDone) Console.WriteLine($"     after {since.Elapsed.TotalSeconds:0.0} s; asked for: {string.Join(" | ", asked)}\n     log: {string.Join("\n     ", File.ReadLines(Ff.LogPath).TakeLast(8))}");
        var lost = Do(List("web-eksik.m3u8", full.Select(l => l.EndsWith(".ts") ? $"http://127.0.0.1:{port}/{(l == part[1] ? "yok.ts" : l)}" : l)), Formats.Mp4);
        check("lost part on the internet: a clear message, no short video", lost.IsError && lost.Message == Loc.T("err.playlistLost") && lost.Outputs.Count == 0, lost.StateText);
        web.Stop();

        // ---- adding a folder ----
        var own = Path.Combine(src, "klasör"); Directory.CreateDirectory(own);
        foreach (var f in hls.Outputs) File.Copy(f, Path.Combine(own, Path.GetFileName(f)));
        File.Copy(ts.Outputs[0], Path.Combine(own, "ayrı.ts")); File.WriteAllText(Path.Combine(own, "müzik.m3u8"), "#EXTM3U\n#EXTINF:3,a\nsong.mp3\n");
        var (found, skipped) = Batch.Scan([own], new());
        check("folder: the list and other videos, not the parts; a list of songs is not a video", found.Count == 2 && skipped == 1 && found.Any(f => f.path.EndsWith("ayrı.ts")) && found.First(f => Playlist.Is(f.path)).size == hls.OutSize, string.Join(" ", found.Select(f => Path.GetFileName(f.path))) + $", {skipped} skipped");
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
