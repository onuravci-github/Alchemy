#if LOCAL_TESTS
using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace Alchemy;

/// <summary>
/// Self-tests of the Mac version (built only with -p:SelfTest=true, never into a release); they run on Windows (preview) and on a real Mac.
///   --selftest=folder [--part=unit|image|doc|video|audio] [--nogpu]   rules, system calls; sample files are really converted to every target
///   --shots=folder                                                     opens every screen with sample files and saves pictures
///   --desktoptest                                                      Mac only, needs a desktop: the real window, its buttons, menus and keys
/// All need CREAPS_DATA_DIR (a sandbox for settings) and take --lang=en|tr. Groups, limits and result.txt: TestHost.cs.
/// </summary>
static class MacTests
{
    static readonly object _lock = new();
    static void Check(string name, bool ok, object info = null) { lock (_lock) Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (info == null ? "" : "  [" + info.ToString().Replace("\r", "").Replace('\n', ' ') + "]")); }

    public static bool TryRun(string[] args, out int code)
    {
        code = 0; string V(string k) => args.FirstOrDefault(a => a.StartsWith(k))?[k.Length..];
        string self = V("--selftest="), shots = V("--shots="); bool desk = args.Contains("--desktoptest");
        if (self == null && shots == null && !desk) return false;
        Console.OutputEncoding = Encoding.UTF8;
        if (!AppPaths.IsOverride) { Console.WriteLine("CREAPS_DATA_DIR must be set"); code = 2; return true; }
        Loc.Init(V("--lang=") ?? "en"); Program.S = new Settings { UseGpu = !args.Contains("--nogpu"), Sound = false }; Settings.NoSave = true;
        if (desk) { code = DesktopTest.Run(); return true; }
        var dir = Path.GetFullPath(self ?? shots);
        code = TestHost.Run(args, dir, self != null ? Groups(dir, V("--part=")) : Screens(dir));
        if (args.Any(a => a.StartsWith("--from="))) Temp.Clean();
        return true;
    }

    // ================= groups =================
    static string _d, _outDir;
    /// <summary>A new sandbox with sample files for one group: input in _d, results in _outDir.</summary>
    static string Box(string dir, string name, Action<string> make = null)
    {
        var box = Path.Combine(dir, name); if (Directory.Exists(box) && Directory.EnumerateFileSystemEntries(box).Any()) throw new InvalidOperationException("The sandbox must be new or empty: " + box);
        _d = Path.Combine(box, "in"); _outDir = Path.Combine(box, "out"); Directory.CreateDirectory(_d); Directory.CreateDirectory(_outDir);
        Program.S.OutputMode = 2; Program.S.CustomDir = _outDir; make?.Invoke(_d); return box;
    }

    static TestHost.Group[] Groups(string dir, string part)
    {
        var l = new List<(string part, TestHost.Group g)>();
        void G(string p, string name, int seconds, Action run) => l.Add((p, new(p + ": " + name, seconds, run)));
        G("unit", "ffmpeg", 90, () => { Check("ffmpeg found", Ff.Available, Ff.FFmpeg); Check("free memory and jobs at once", Runner.FreeRamMb() > 0, $"{Runner.FreeRamMb()} MB, {new Runner(Program.S).Slots()}, {Environment.ProcessorCount} processors"); Console.WriteLine($"     VideoToolbox: h264={Ff.VideoToolbox} hevc={Ff.VideoToolboxHevc}  encoders: {Ff.Encoders.Count}"); });
        G("unit", "rules and texts", 60, () => Unit(Box(dir, "unit")));
        G("unit", "time limits", 60, () => Limits(Box(dir, "limits")));
        if (OperatingSystem.IsMacOS())
        {
            G("unit", "ImageIO", 120, () => MacPictures(Box(dir, "mac-pictures")));
            G("unit", "macOS opens our files", 90, () => MacFiles(Box(dir, "mac-files")));
            G("unit", "staying awake", 60, MacAwake);
            G("unit", "update helper", 60, () => MacHelper(Box(dir, "mac-helper")));
            G("unit", "Quick Action", 60, () => { var lint = Files.Tool("/usr/bin/plutil", 20000, ["-lint", .. Finder.Set(true) ? Directory.GetFiles(AppPaths.Services, "*", SearchOption.AllDirectories) : []]).GetAwaiter().GetResult(); Check("quick action: plutil accepts it", lint.exit == 0, lint.output.Trim()); Finder.Set(false); });
        }
        G("image", "every conversion", 300, () => { Box(dir, "images", MakeImages); Everything(200); });
        G("image", "pixels", 180, () => { var b = Box(dir, "pixels", MakeImages); Pixels(_d, b); });
        G("image", "merging", 180, () => { Box(dir, "image-merge", MakeImages); Merges(); });
        G("doc", "every conversion", 180, () => { Box(dir, "docs", MakeDocs); Everything(120); });
        G("doc", "PDF pages", 120, () => { Box(dir, "pdf", MakeDocs); Pdf(_d); Merges(); });
        G("video", "every conversion", 600, () => { Box(dir, "videos", MakeVideos); Everything(480); });
        G("video", "options and edits", 300, () => { var b = Box(dir, "edits", MakeVideos); Edits(b); });
        G("video", "merging", 240, () => { Box(dir, "video-merge", MakeVideos); Merges(); });
        G("video", "stopping, preview, media engine", 240, () => { Box(dir, "video-more", MakeVideos); var v = Path.Combine(_d, "Tatil videosu.mp4"); Stop(v); Preview(v); if (Program.S.UseGpu) Hardware(v); });
        G("video", "TS and M3U8", 240, () => StreamTests.Run(Box(dir, "streams"), Check));
        G("audio", "every conversion", 240, () => { Box(dir, "sounds", MakeAudio); Everything(180); });
        G("audio", "merging", 90, () => { Box(dir, "sound-merge", MakeAudio); Merges(); });
        return l.Where(x => part == null || x.part == part).Select(x => x.g).ToArray();
    }

    /// <summary>Runs conversions all at once like the app does; whatever isn't finished in time is named, and what is running is told every 20 seconds.</summary>
    static void Convert(List<(string name, Item it)> jobs, int seconds)
    {
        using var cts = new CancellationTokenSource(); var clock = System.Diagnostics.Stopwatch.StartNew(); double told = 0;
        var all = Batch.RunAll(new Runner(Program.S), jobs.Select(j => j.it).ToList(), cts.Token);
        string Names(Func<Item, bool> f) => string.Join(" | ", jobs.Where(j => f(j.it)).Select(j => j.name + (j.it.IsRunning ? $" ({(DateTime.Now - j.it.Started).TotalSeconds:0} s, {j.it.StateText})" : "")));
        while (!all.Wait(250))
        {
            double t = clock.Elapsed.TotalSeconds;
            if (t - told > 20) { told = t; Console.WriteLine($"     {t:0} s, {jobs.Count(j => j.it.IsDone || j.it.IsError)} of {jobs.Count} done, running: {Names(i => i.IsRunning)}"); }
            if (t < seconds) continue;
            Check($"finished within {seconds} s", false, "still running: " + Names(i => i.IsRunning) + "; not started: " + jobs.Count(j => j.it.State == State.Waiting));
            cts.Cancel(); Check("stops when asked", all.Wait(15_000), Names(i => i.IsRunning)); break;
        }
        foreach (var (name, it) in jobs)
            try
            {
                if (it.Target.Id == "txt" && it.Name.StartsWith("sayfalar")) { Check(name + " (pictures only: a clear message)", it.IsError && it.Message == Loc.T("err.pdfNoText"), it.Message); continue; }
                if (!it.IsDone) { Check(name, false, it.StateText); continue; }
                foreach (var o in it.OutputFolder != null ? Directory.GetFiles(it.OutputFolder).Take(3) : it.Outputs) Verify(o);
                Check(name, true, (it.OutputFolder != null ? it.Outputs.Count + " files, " : "") + it.Result);
            }
            catch (Exception e) { Check(name, false, e.Message); }
        Check("nothing half-written is left", !Directory.EnumerateFiles(_outDir, "*", SearchOption.AllDirectories).Any(f => f.Contains(Runner.WritingMark)));
        Console.WriteLine($"     took {clock.Elapsed.TotalSeconds:0} s");
    }

    /// <summary>Every sample file to every target it is offered.</summary>
    static void Everything(int seconds)
    {
        var (found, _) = Batch.Scan([_d], new());
        if (found.Any(f => f.kind == Kind.Pdf)) Check("scan: photo library is left alone", !found.Any(f => f.path.Contains("gizli")), found.Count);
        var jobs = found.SelectMany(f => Formats.TargetsFor(f.kind, Path.GetExtension(f.path), false).Where(t => !Formats.MergeOnly(t)).Select(t => ($"{Path.GetFileName(f.path)} → {t.Id}", Make(f.path, t)))).ToList();
        if (found.FirstOrDefault(f => f.path.EndsWith("saydam.png")).path is string png) { jobs.Add(("50% + grey + 90°", Make(png, Formats.Webp, o => { o.ImageSize = "50%"; o.Grayscale = true; o.Rotate = 90; }))); jobs.Add(("A4 page", Make(png, Formats.Pdf, o => o.PdfA4 = true))); }
        Convert(jobs, seconds);
    }

    static void Edits(string box)
    {
        var vid = Path.Combine(_d, "Tatil videosu.mp4"); var jobs = new List<(string, Item)>(); void J(string n, Item it) => jobs.Add((n, it));
        J("target size 1 MB", Make(vid, Formats.Mp4, o => o.SizeLimitMb = 1)); J("trim 1–3 s at 2×", Make(vid, Formats.Mp4, o => { o.TrimStart = 1; o.TrimEnd = 3; o.Speed = 2; }));
        J("rotate + 480p + mirror", Make(vid, Formats.Mp4Hevc, o => { o.Rotate = 90; o.VideoHeight = 480; o.FlipH = true; }));
        J("edit: trim, +6 dB, fades", Make(vid, Formats.Mp4, o => { o.TrimStart = 1; o.TrimEnd = 4; }, e => { e.VolumeDb = 6; e.FadeIn = 0.5; e.FadeOut = 1; }));
        J("edit: gif 32 colours, 8 fps, 240 px", Make(vid, Formats.Gif, o => o.TrimEnd = 2, e => { e.GifColors = 32; e.GifFps = 8; e.GifWidth = 240; e.GifDither = false; }));
        J("edit: mp3 −10 dB, even volume", Make(vid, Formats.Mp3, o => o.TrimEnd = 2.5, e => { e.VolumeDb = -10; e.Normalize = true; }));
        // names a Mac allows: a percent sign (looks like a pattern to ffmpeg) and, on a Mac, quotes and backslashes
        var odd = Path.Combine(box, OperatingSystem.IsWindows() ? "100%d ' ödev.mp4" : "100%d \"tırnak\" \\ ödev\\.mp4"); File.Copy(vid, odd);
        J("odd name: frames", Make(odd, Formats.FramesJpg)); J("odd name: cover", Make(odd, Formats.Thumb)); J("odd name: mp3", Make(odd, Formats.Mp3)); J("odd name: mkv", Make(odd, Formats.Mkv));
        Convert(jobs, 240);
    }

    static void Merges()
    {
        var (found, _) = Batch.Scan([_d], new());
        void Merge(string name, Target t, Func<string, bool> pick, Action<Options> opt = null)
        {
            var run = found.Where(f => pick(f.path)).Select(f => Make(f.path, t, opt)).ToList(); if (run.Count < 2) return;
            Check("merge offered: " + name, Batch.MergeActive(run, true));
            if (!Batch.RunMerge(new Runner(Program.S), run, default).Wait(100_000)) { Check("merge " + name, false, "not finished after 100 s"); return; }
            try { if (!run[0].IsDone) throw new Exception(run[0].StateText); Verify(run[0].Outputs[0]); Check("merge " + name, true, Path.GetFileName(run[0].Outputs[0]) + " " + Fmt.Bytes(run[0].OutSize)); } catch (Exception e) { Check("merge " + name, false, e.Message); }
        }
        bool K(string f, Kind k) => Formats.KindOf(f) == k;
        Merge("videos → mp4", Formats.Mp4, f => K(f, Kind.Video)); Merge("videos → gif", Formats.Gif, f => K(f, Kind.Video)); Merge("sounds → mp3", Formats.Mp3, f => K(f, Kind.Audio));
        Merge("images → pdf", Formats.Pdf, f => K(f, Kind.Image)); Merge("images → slideshow", Formats.Slideshow, f => K(f, Kind.Image), o => o.SlideSec = 1); Merge("images → gif", Formats.GifStill, f => K(f, Kind.Image));
        Merge("images → webp", Formats.WebpAnim, f => K(f, Kind.Image)); Merge("pdfs → pdf", Formats.Pdf, f => K(f, Kind.Pdf));
    }

    /// <summary>What never answers must not stop the app: a system call, a PDF page, ffmpeg.</summary>
    static void Limits(string box)
    {
        var w = System.Diagnostics.Stopwatch.StartNew(); using var never = new ManualResetEvent(false); int freed = 0;
        int r = Limit.Call("test", 0.4, () => { never.WaitOne(); return 5; }, _ => Interlocked.Increment(ref freed), out bool late); Check("a silent call is left after its limit", late && r == 0 && w.Elapsed.TotalSeconds < 3, w.ElapsedMilliseconds + " ms");
        never.Set(); for (int i = 0; i < 50 && freed == 0; i++) Thread.Sleep(20); Check("its late answer is freed", freed == 1);
        Check("a quick call gives its answer", Limit.Call("test", 5, () => 7, null, out late) == 7 && !late); string msg = null; try { Limit.Call<int>("test", 5, () => throw new UserError("x"), null, out _); } catch (UserError e) { msg = e.Message; } Check("its error arrives", msg == "x");
        // ffmpeg that waits for ever: a connection that is accepted and never says anything
        var silent = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); silent.Start(); int port = ((System.Net.IPEndPoint)silent.LocalEndpoint).Port; Ff.StallSeconds = 3;
        w.Restart(); msg = null; try { Ff.Run($"-i tcp://127.0.0.1:{port} -f null -", 1, null, default); } catch (UserError e) { msg = e.Message; } Check("a hanging ffmpeg is ended with a clear message", msg == Loc.T("mac.ffmpeg.stuck") && w.Elapsed.TotalSeconds < 20, $"{w.Elapsed.TotalSeconds:0.0} s: {msg}");
        Ff.StallSeconds = 180; using var cts = new CancellationTokenSource(800); w.Restart(); bool stopped = false; try { Ff.Run($"-i tcp://127.0.0.1:{port} -f null -", 1, null, cts.Token); } catch (OperationCanceledException) { stopped = true; } Check("Stop works while it hangs", stopped && w.Elapsed.TotalSeconds < 10, $"{w.Elapsed.TotalSeconds:0.0} s");
        silent.Stop(); w.Restart(); Ff.StallSeconds = 3; Ff.Run($"-f lavfi -i testsrc2=s=1280x720:r=30:d=6 -c:v libx264 -preset slow -f null -", 6, null, default); Check("a busy ffmpeg is left alone", true, $"{w.Elapsed.TotalSeconds:0.0} s"); Ff.StallSeconds = 180;
        msg = null; try { Ff.Run($"-i {Q(Path.Combine(box, "yok.mp4"))} -f null -", 1, null, default); } catch (UserError e) { msg = e.Message; } Check("ffmpeg's own errors still arrive", msg == Loc.T("ff.err.noFile"), msg);
    }

    // ================= sample files =================
    static void F(string args) => Ff.Run(args, 0, null, default);
    static string Q(string p) => Ff.Q(p);

    static void MakeVideos(string d)
    {
        F($"-f lavfi -i testsrc2=s=1280x720:r=30:d=4 -f lavfi -i sine=f=440:d=4 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -shortest {Q(Path.Combine(d, "Tatil videosu.mp4"))}");
        F($"-f lavfi -i testsrc=s=720x1280:r=25:d=3 -f lavfi -i sine=f=660:d=3 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -shortest {Q(Path.Combine(d, "dikey.mkv"))}");
        F($"-f lavfi -i testsrc=s=320x240:r=10:d=2 {Q(Path.Combine(d, "hareketli.gif"))}");
    }
    static void MakeAudio(string d)
    {
        F($"-f lavfi -i sine=f=330:d=3:sample_rate=44100 -ac 2 {Q(Path.Combine(d, "ton.wav"))}");
        var cover = Path.Combine(d, "cover.jpg"); F($"-f lavfi -i mandelbrot=s=300x300 -frames:v 1 -update 1 {Q(cover)}");
        F($"-f lavfi -i sine=f=550:d=3 -i {Q(cover)} -map 0:a -map 1:v -c:a libmp3lame -b:a 192k -c:v mjpeg -disposition:v:0 attached_pic -id3v2_version 3 -metadata title=Test {Q(Path.Combine(d, "şarkı.mp3"))}");
        File.Delete(cover);
    }
    static void MakeImages(string d)
    {
        string P(string n) => Path.Combine(d, n);
        F($"-f lavfi -i mandelbrot=s=1600x1200 -frames:v 1 -update 1 -q:v 3 {Q(P("foto.jpg"))}");
        using (var b = new SKBitmap(new SKImageInfo(641, 479, SKColorType.Rgba8888, SKAlphaType.Premul)))
        {
            using (var c = new SKCanvas(b))
            {
                c.Clear(SKColors.Transparent);
                using var p = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(640, 480), [SKColors.Red, SKColors.Blue], SKShaderTileMode.Clamp) };
                c.DrawCircle(320, 240, 200, p);
            }
            ImageEngine.Write(b, SKEncodedImageFormat.Png, 100, P("saydam.png"));
        }
        F($"-f lavfi -i testsrc=s=800x600 -frames:v 1 -c:v libwebp {Q(P("resim.webp"))}");
        F($"-f lavfi -i testsrc2=s=640x480 -frames:v 1 -c:v libaom-av1 -still-picture 1 -cpu-used 8 -pix_fmt yuv420p {Q(P("resim.avif"))}");
        F($"-f lavfi -i testsrc=s=320x240 -frames:v 1 -update 1 {Q(P("resim.tga"))}");
        F($"-f lavfi -i testsrc=s=400x300 -frames:v 1 -update 1 -pix_fmt rgb24 {Q(P("tarama.tif"))}");
        File.WriteAllText(P("çizim.svg"), "<svg xmlns='http://www.w3.org/2000/svg' width='200' height='120' viewBox='0 0 200 120'><rect width='200' height='120' rx='20' fill='#3D86FF'/><circle cx='60' cy='60' r='40' fill='#FF3D63'/><text x='110' y='70' font-size='20' fill='white'>Alchemy</text></svg>");
    }
    static void MakeDocs(string d)
    {
        string P(string n) => Path.Combine(d, n);
        File.WriteAllText(P("altyazı.srt"), "1\n00:00:01,000 --> 00:00:03,500\nMerhaba dünya, çğüşöı\n\n2\n00:00:04,000 --> 00:00:06,000\nİkinci satır\n");
        File.WriteAllText(P("tablo.csv"), "ad,yaş,şehir\nAyşe,31,İzmir\n\"Kaya, Ali\",45,Ankara\nÇağrı,27,\"İstanbul\"\n");
        File.WriteAllText(P("veri.json"), "[{\"ad\":\"Ayşe\",\"yas\":31,\"adres\":{\"il\":\"İzmir\"}},{\"ad\":\"Ali\",\"yas\":45,\"etiket\":[\"a\",\"b\"]}]");
        var pages = new List<SKBitmap>();
        for (int i = 0; i < 3; i++)
        {
            var b = new SKBitmap(1240, 1754); pages.Add(b);
            using var c = new SKCanvas(b); c.Clear(SKColors.White);
            using var p = new SKPaint { Color = i == 1 ? SKColors.Blue : SKColors.Red, IsAntialias = true }; using var font = new SKFont(SKTypeface.Default, 120);
            c.DrawText($"Page {i + 1}", 200, 400, font, p); c.DrawRect(200, 700, 800, 40 + i * 200, p);
        }
        PdfEngine.ImagesToPdf(pages, new Options(), P("sayfalar ğüş.pdf")); pages.ForEach(b => b.Dispose());
        File.WriteAllBytes(P("yazı.pdf"), TextPdf());
        // a made-up photo library: must never be looked into
        Directory.CreateDirectory(P("Kitaplık.photoslibrary")); File.Copy(P("tablo.csv"), P("Kitaplık.photoslibrary/gizli.csv"));
    }
    /// <summary>A one-page PDF with real text, 200×100 points.</summary>
    static byte[] TextPdf()
    {
        var sb = new StringBuilder("%PDF-1.4\n"); var at = new List<int>(); string stream = "BT /F1 18 Tf 20 50 Td (Alchemy text) Tj ET";
        foreach (var o in new[] { "<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R]/Count 1>>", "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>", $"<</Length {stream.Length}>>stream\n{stream}\nendstream", "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>" })
        { at.Add(sb.Length); sb.Append($"{at.Count} 0 obj{o}endobj\n"); }
        int xref = sb.Length; sb.Append("xref\n0 6\n0000000000 65535 f \n"); foreach (var a in at) sb.Append($"{a:0000000000} 00000 n \n");
        return Encoding.ASCII.GetBytes(sb.Append($"trailer<</Size 6/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF").ToString());
    }

    // ================= conversions =================
    static Item Make(string path, Target t, Action<Options> opt = null, Action<Edit> edit = null)
    {
        var it = new Item { Path = path, Size = new FileInfo(path).Length, Kind = Formats.KindOf(path), Opt = new Options() };
        Batch.LoadInfo([it], Program.S, a => a());
        opt?.Invoke(it.Opt); edit?.Invoke(it.Edit); it.Target = t;
        return it;
    }

    static void Verify(string f)
    {
        var fi = new FileInfo(f); if (!fi.Exists || fi.Length == 0) throw new Exception("missing or empty: " + f);
        var k = Formats.KindOf(f);
        if (k is Kind.Video or Kind.Audio || f.EndsWith(".gif")) { var i = Ff.Info(f) ?? throw new Exception("ffprobe could not open it"); if (i.Duration <= 0 && !f.EndsWith(".gif")) throw new Exception("length 0"); }
        else if (k == Kind.Image && !f.EndsWith(".ico")) { using var b = ImageEngine.Load(f); if (b.Width < 1) throw new Exception("empty image"); }
        else if (f.EndsWith(".pdf")) { using var d = UglyToad.PdfPig.PdfDocument.Open(f); if (d.NumberOfPages < 1) throw new Exception("no pages"); }
        else if (f.EndsWith(".json")) System.Text.Json.JsonDocument.Parse(File.ReadAllText(f)).Dispose();
    }

    /// <summary>The Mac's own writers and readers keep the picture: colours, transparency, size, rotation.</summary>
    static void Pixels(string d, string dir)
    {
        static bool Near(SKColor a, SKColor b, int tol = 12) => Math.Abs(a.Red - b.Red) <= tol && Math.Abs(a.Green - b.Green) <= tol && Math.Abs(a.Blue - b.Blue) <= tol && Math.Abs(a.Alpha - b.Alpha) <= tol;
        using var src = ImageEngine.Load(Path.Combine(d, "saydam.png"));
        foreach (var t in new[] { Formats.Png, Formats.Tiff, Formats.Bmp, Formats.GifStill, Formats.Webp, Formats.Avif, Formats.Ico })
        {
            var p = Path.Combine(dir, "pix." + t.Ext); using var copy = src.Copy(); ImageEngine.Save(copy, t, new Options { Quality = 3 }, p, default);
            using var b = ImageEngine.Load(p);
            bool ico = t == Formats.Ico; double k = (double)b.Width / src.Width; SKColor At(int x, int y) => b.GetPixel((int)(x * k), (int)(ico ? (y + 81) * k : y * k)); SKColor want = src.GetPixel(320, 240), corner = At(4, 4);
            Check("pixels " + t.Id, Near(At(320, 240), want, t == Formats.GifStill ? 60 : 16) && (t == Formats.Bmp ? corner == SKColors.White : t == Formats.Avif && !OperatingSystem.IsMacOS() ? VideoStreams(p) == 2 /* ffmpeg only reads the first */ : corner.Alpha < 8), $"{b.Width}×{b.Height} {At(320, 240)} / {want}, corner {corner}");
        }
        // TIFF without transparency, and a strong shrink that must stay smooth
        using (var photo = ImageEngine.Load(Path.Combine(d, "foto.jpg")))
        {
            var p = Path.Combine(dir, "photo.tiff"); ImageEngine.Save(photo, Formats.Tiff, new Options(), p, default); using var b = ImageEngine.Load(p);
            Check("pixels tiff photo", b.Width == 1600 && b.Height == 1200 && new[] { (5, 7), (800, 600), (1599, 1199), (300, 257) }.All(q => Near(b.GetPixel(q.Item1, q.Item2), photo.GetPixel(q.Item1, q.Item2), 2)));
        }
        using (var stripes = new SKBitmap(1000, 100)) { for (int x = 0; x < 1000; x++) for (int y = 0; y < 100; y++) stripes.SetPixel(x, y, x % 2 == 0 ? SKColors.Black : SKColors.White); using var s = ImageEngine.Apply(stripes.Copy(), new Options { ImageSize = "100" }); var c = s.GetPixel(50, 5); Check("shrinking averages fine detail", c.Red is > 90 and < 165, c); }
        // a photo taken sideways
        var turned = Path.Combine(dir, "yan.jpg"); using (var b = new SKBitmap(300, 200)) { using (var c = new SKCanvas(b)) { c.Clear(SKColors.Blue); using var red = new SKPaint { Color = SKColors.Red }; c.DrawRect(0, 0, 150, 200, red); } ImageEngine.Write(b, SKEncodedImageFormat.Jpeg, 95, turned); }
        var jpg = File.ReadAllBytes(turned).ToList(); byte[] exif = [0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "II*\0"u8, 8, 0, 0, 0, 1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0]; jpg.InsertRange(2, exif); File.WriteAllBytes(turned, jpg.ToArray());
        using (var b = ImageEngine.Load(turned)) Check("camera rotation is applied", b.Width == 200 && b.Height == 300 && Near(b.GetPixel(100, 20), SKColors.Red, 30) && Near(b.GetPixel(100, 280), SKColors.Blue, 30), $"{b.Width}×{b.Height}");
        foreach (var f in Directory.GetFiles(d)) if (Formats.KindOf(f) == Kind.Image) Check("thumbnail " + Path.GetFileName(f), HasSmall(f));
    }
    static int VideoStreams(string f) => System.Text.RegularExpressions.Regex.Matches(Ff.RunSimple($"-hide_banner -i {Q(f)}").output, "Stream #.*Video").Count;
    static bool HasSmall(string f)
    {
        using var b = ImageEngine.Small(f, 104); if (b != null) return Math.Max(b.Width, b.Height) <= 104;
        var tmp = Temp.File("png"); Ff.RunSimple($"-y -i {Q(f)} -frames:v 1 -update 1 {Q(tmp)}"); bool ok = File.Exists(tmp); Temp.Delete(tmp); return ok;   // the list falls back to ffmpeg
    }

    static void Pdf(string d)
    {
        int n = 0; PdfEngine.RenderPages(Path.Combine(d, "yazı.pdf"), 144, (i, count, b) => { n++; using (b) { bool dark = false; for (int x = 40; x < 260; x++) for (int y = 60; y < 104; y++) if (b.GetPixel(x, y).Red < 90) dark = true; Check("pdf page drawn", b.Width == 400 && b.Height == 200 && b.GetPixel(2, 2) == SKColors.White && dark, $"{b.Width}×{b.Height}"); } });
        Check("pdf page count", n == 1); using (var f = PdfEngine.FirstPage(Path.Combine(d, "sayfalar ğüş.pdf"), 104)) Check("pdf thumbnail", f?.Height == 104, f?.Width);
        var bad = Path.Combine(AppPaths.Data, "bozuk.pdf"); Directory.CreateDirectory(AppPaths.Data); File.WriteAllText(bad, "not a pdf"); string msg = null; try { PdfEngine.RenderPages(bad, 96, (_, _, b) => b.Dispose()); } catch (UserError e) { msg = e.Message; } Check("damaged pdf: a clear message", msg == Loc.T("err.pdfOpen"), msg);
        var locked = Path.Combine(AppPaths.Data, "kilitli.pdf"); using (var doc = PdfSharp.Pdf.IO.PdfReader.Open(Path.Combine(d, "sayfalar ğüş.pdf"), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify)) { doc.SecuritySettings.UserPassword = "x"; doc.SecuritySettings.OwnerPassword = "y"; doc.Save(locked); }
        msg = null; try { PdfEngine.RenderPages(locked, 96, (_, _, b) => b.Dispose()); } catch (UserError e) { msg = e.Message; } Check("locked pdf: a clear message", msg == Loc.T("err.pdfEncrypted"), msg);
        var txt = Path.Combine(AppPaths.Data, "yazı.txt"); PdfEngine.ToText(Path.Combine(d, "yazı.pdf"), txt, null, default); Check("pdf text", File.ReadAllText(txt).Contains("Alchemy text"));
    }

    static void Stop(string vid)
    {
        var it = Make(vid, Formats.Webm, o => { o.Quality = 3; o.VideoHeight = 0; }); using var cts = new CancellationTokenSource(); var t = Batch.RunAll(new Runner(Program.S), [it], cts.Token); Thread.Sleep(400); cts.Cancel(); t.Wait(8000);
        Check("stop: cancelled quickly and cleaned up", it.State == State.Cancelled && !Directory.EnumerateFiles(Program.S.CustomDir).Any(f => f.Contains(Runner.WritingMark)), it.State);
    }

    /// <summary>With the media engine: the right arguments; and if it refuses a video (here: it doesn't exist, or the picture is too large for it), the processor does it.</summary>
    static void Hardware(string vid)
    {
        string got = null; var it = Make(vid, Formats.Mp4); bool a = Ff.VideoToolbox, b = Ff.VideoToolboxHevc; Ff.VideoToolbox = Ff.VideoToolboxHevc = true;
        try
        {
            Ff.Capture = x => got = x; MediaEngine.Convert(it, Formats.Mp4, "out.mp4", null, default); Check("media engine: constant quality", got.Contains("h264_videotoolbox -q:v 65"), got);
            it.Opt.SizeLimitMb = 2; try { MediaEngine.Convert(it, Formats.Mp4Hevc, Path.Combine(Path.GetDirectoryName(vid), "none.mp4"), null, default); } catch (FileNotFoundException) { } Check("media engine: target size uses a bitrate", got.Contains("hevc_videotoolbox -b:v"), got); it.Opt.SizeLimitMb = 0;
            Ff.Capture = null; if (OperatingSystem.IsMacOS()) return;
            Batch.RunAll(new Runner(Program.S), [it], default).Wait(); Check("media engine refuses: the processor does it", it.IsDone, it.StateText);
        }
        finally { Ff.Capture = null; Ff.VideoToolbox = a; Ff.VideoToolboxHevc = b; }
        if (OperatingSystem.IsMacOS()) { var big = Path.Combine(Program.S.CustomDir, "5k.mp4"); F($"-f lavfi -i testsrc2=s=5120x2880:r=5:d=0.6 -c:v libx264 -preset ultrafast -pix_fmt yuv420p {Q(big)}"); var i5 = Make(big, Formats.Mp4); Batch.RunAll(new Runner(Program.S), [i5], default).Wait(); Check("5K video", i5.IsDone, i5.StateText); }
    }

    /// <summary>The edit window's sound file (what is played on a Mac) has the volume and the length of the edit.</summary>
    static void Preview(string vid)
    {
        double Level(string filter) { var wav = Temp.File("wav"); var r = Ff.RunSimple($"-hide_banner -nostdin -y -ss 1 -t 1.5 -i {Q(vid)} -map 0:a:0 -vn {(filter == "" ? "" : $"-af \"{filter}\"")} -c:a pcm_s16le {Q(wav)}"); if (r.code != 0) return double.NaN; var m = System.Text.RegularExpressions.Regex.Match(Ff.RunSimple($"-hide_banner -nostdin -i {Q(wav)} -af volumedetect -f null -").output, @"mean_volume: (-?[\d.]+)"); Temp.Delete(wav); return m.Success ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : double.NaN; }
        double a = Level(""), b = Level("volume=-10dB"); Check("preview sound follows the volume", Math.Abs(a - b - 10) < 0.6, $"{a} / {b}");
    }

    // ================= rules and texts =================
    static void Unit(string dir)
    {
        Directory.CreateDirectory(dir);
        var en = Loc.Read("en"); var tr = Loc.Read("tr");
        Check("texts: same keys in both languages", en.Keys.ToHashSet().SetEquals(tr.Keys), string.Join(" ", en.Keys.Except(tr.Keys).Concat(tr.Keys.Except(en.Keys)).Take(8)));
        string Holes(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{(\d)").Select(m => m.Groups[1].Value).Distinct().Order()); Check("texts: same placeholders", en.All(k => Holes(k.Value) == Holes(tr[k.Key])), string.Join(" ", en.Where(k => Holes(k.Value) != Holes(tr[k.Key])).Select(k => k.Key)));
        // no Windows words on the screens of a Mac (texts that this version never shows are listed)
        string[] unused = ["settings.windows", "settings.sendTo", "settings.restartAsk", "settings.noOffice", "engine.office", "help.office", "state.with", "err.office", "creaps.hub", "panel.needOffice", "empty.kind.docs", "ffmpeg.download", "ffmpeg.ready", "settings.ffShared", "update.auto", "target.docx", "target.odt", "target.ods", "target.xlsx", "target.pptx", "target.wma", "target.wmv", "target.ico", "target.bmp"];
        foreach (var (l, t) in new[] { ("en", en), ("tr", tr) }) { var bad = t.Where(k => !unused.Any(k.Key.StartsWith) && System.Text.RegularExpressions.Regex.IsMatch(k.Value, @"Windows|Explorer|Gezgin|Ctrl|NVIDIA|Office|\bWord\b|Excel|PowerPoint|PATH")).Select(k => k.Key).ToList(); Check($"texts: no Windows words ({l})", bad.Count == 0, string.Join(" ", bad)); }
        foreach (var ext in new[] { "docx", "xlsx", "pptx", "txt", "odt" }) { var f = Path.Combine(dir, "a." + ext); File.WriteAllText(f, "x"); }
        File.WriteAllText(Path.Combine(dir, "a.csv"), "a,b"); File.WriteAllText(Path.Combine(dir, ".gizli.csv"), "a"); Directory.CreateDirectory(Path.Combine(dir, "Uygulama.app")); File.WriteAllText(Path.Combine(dir, "Uygulama.app", "b.csv"), "a");
        var (found, skipped) = Batch.Scan([dir], new()); Check("scan: documents need Office and are not offered", found.Count(f => !f.path.EndsWith(".gizli.csv")) == 1 && skipped == 5, $"{found.Count} found, {skipped} skipped");
        Check("targets: nothing that needs Office", Enum.GetValues<Kind>().All(k => !Formats.TargetsFor(k, k == Kind.Sheet ? "csv" : k == Kind.Text ? "json" : "x", false).Any(t => t.Id is "docx" or "xlsx" or "pptx" or "odt" or "rtf" or "ods" or "html")));
        var enc = Ff.Encoders; Ff.Encoders = ["libx264"]; Check("targets: JPEG XL and AVIF only if this ffmpeg can write them", !Formats.TargetsFor(Kind.Image, "png", false).Any(t => t.Id is "jxl" or "avif")); Ff.Encoders = enc;
        Check("arguments: names with quotes and backslashes", Ff.Q("a b") == "\"a b\"" && Ff.Q("a\"b\\") == "\"a\\\"b\\\\\"" && Ff.Q("a\\\"b") == "\"a\\\\\\\"b\"", Ff.Q("a\\\"b"));
        Check("jobs at once", Runner.Slots(8, 1000, false, 0) == (1, 1) && Runner.Slots(10, 16000, true, 0).heavy == 3 && Runner.FreeRamMb() > 0, Runner.Slots(10, 16000, true, 0));
        // one instance: a second start gives its files to the first
        var gotFiles = new System.Collections.Concurrent.BlockingCollection<List<string>>(); Check("one instance: the first has the lock", OneInstance.Lock()); OneInstance.Listen(gotFiles.Add);
        var csv = Path.Combine(dir, "a.csv"); Check("one instance: the second gives its files away", !OneInstance.Take([csv]) && gotFiles.TryTake(out var g1, 3000) && g1.Count == 1 && g1[0] == csv); Check("one instance: without files only the window is wanted", !OneInstance.Take([]) && gotFiles.TryTake(out var g2, 3000) && g2.Count == 0); OneInstance.Release();
        // Quick Action in the sandbox
        Check("quick action: off at first", !Finder.On); Check("quick action: written", Finder.Set(true) && Finder.On);
        foreach (var f in Directory.EnumerateFiles(AppPaths.Services, "*", SearchOption.AllDirectories)) { var x = new System.Xml.XmlDocument { XmlResolver = null }; using (var r = new System.Xml.XmlTextReader(f) { DtdProcessing = System.Xml.DtdProcessing.Ignore }) x.Load(r); Check("quick action: valid " + Path.GetFileName(f), x.DocumentElement?.Name == "plist" && (f.EndsWith("Info.plist") ? x.InnerText.Contains(Loc.T("shell.convertWith")) : x.InnerText.Contains("/usr/bin/open -b Creaps.Alchemy \"$@\""))); }
        Check("quick action: one entry, inside the sandbox", Directory.GetDirectories(AppPaths.Services).Length == 1 && AppPaths.Services.StartsWith(AppPaths.Data)); Check("quick action: removed", Finder.Set(false) && !Finder.On);
        foreach (var g in Formats.All.Select(t => Look.Of(t).glyph).Concat(Enum.GetValues<Kind>().Select(k => Look.Of(k).glyph)).Distinct()) if (!GlyphIcon.Known(g)) Check("icon " + ((int)g[0]).ToString("X"), false);
    }

    // ---------- only on a real Mac: the system calls ----------
    static string MacPng(string dir)
    {
        var png = Path.Combine(dir, "mac.png"); using (var b = new SKBitmap(400, 300)) { using (var c = new SKCanvas(b)) { c.Clear(SKColors.Blue); using var red = new SKPaint { Color = SKColors.Red }; c.DrawRect(0, 0, 200, 300, red); } ImageEngine.Write(b, SKEncodedImageFormat.Png, 100, png); }
        return png;
    }
    static void MacPictures(string dir)
    {
        var png = MacPng(dir);
        foreach (var (ext, fmt) in new[] { ("heic", "heic"), ("tiff", "tiff"), ("jp2", "jp2") })
        {
            var f = Path.Combine(dir, "mac." + ext); var r = Files.Tool("/usr/bin/sips", 30000, "-s", "format", fmt, png, "--out", f).GetAwaiter().GetResult();
            if (!File.Exists(f)) { Console.WriteLine($"SKIP  sips could not write {ext}: {r.output}"); continue; }
            using var b = ImageEngine.Load(f); var (l, rr) = (b.GetPixel(20, 20), b.GetPixel(380, 280)); Check("reads " + ext, b.Width == 400 && b.Height == 300 && l.Red > 200 && l.Blue < 60 && rr.Blue > 200 && rr.Red < 60, $"{b.Width}×{b.Height} {l} {rr}");
            using var s = ImageEngine.Small(f, 100); Check("small " + ext, s?.Width == 100, s?.Width);
        }
        Check("a local file is not in the cloud", !MacNative.IsCloudOnly(png));
        // kinds that ImageIO hands to other programs of macOS: how long it takes is told, a silent one must not stop anything
        foreach (var t in new[] { Formats.Avif, Formats.Webp }) { var f = Path.Combine(dir, "io." + t.Ext); using (var b = ImageEngine.Load(png)) ImageEngine.Save(b, t, new Options(), f, default); var sw = System.Diagnostics.Stopwatch.StartNew(); using var x = ImageEngine.Load(f); Check("reads " + t.Ext, x.Width == 400, $"{sw.ElapsedMilliseconds} ms"); }
        Check("ImageIO answered every time", ImageEngine.Silent.Count == 0, string.Join(" ", ImageEngine.Silent));
    }
    static void MacFiles(string dir)
    {
        var png = MacPng(dir);
        foreach (var t in new[] { Formats.Tiff, Formats.Bmp }) { var f = Path.Combine(dir, "ours." + t.Ext); using var b = ImageEngine.Load(png); ImageEngine.Save(b, t, new Options(), f, default); var r = Files.Tool("/usr/bin/sips", 30000, "-g", "pixelWidth", "-g", "pixelHeight", "-g", "hasAlpha", f).GetAwaiter().GetResult(); Check("macOS opens our " + t.Ext, r.exit == 0 && r.output.Contains("pixelWidth: 400"), r.output.Replace("\n", " ")); }
    }
    static void MacAwake()
    {
        using (MacNative.KeepAwake()) { Thread.Sleep(1000); var pm = Files.Tool("/usr/bin/pmset", 20000, "-g", "assertions").GetAwaiter().GetResult(); Check("stays awake while converting", pm.output.Contains("Alchemy: converting files"), pm.output.Length); }
        Thread.Sleep(1000); Check("may sleep again afterwards", !Files.Tool("/usr/bin/pmset", 20000, "-g", "assertions").GetAwaiter().GetResult().output.Contains("Alchemy: converting files"));
    }
    static void MacHelper(string dir)
    {
        var app = Path.Combine(dir, "Mark me.app", "Contents"); Directory.CreateDirectory(app); File.WriteAllText(Path.Combine(app, "x"), "x"); MacNative.MarkDownloaded(Path.GetDirectoryName(app)); Check("download is marked", Files.Tool("/usr/bin/xattr", 20000, "-p", "com.apple.quarantine", Path.Combine(app, "x")).GetAwaiter().GetResult().output.StartsWith("0181;"));
        var done = Path.Combine(dir, "detached"); MacNative.SpawnDetached("/bin/sh", "-c", "ps -o pgid= -p $$ > \"$1\"; echo $$ >> \"$1\"", "t", done); for (int i = 0; i < 40 && (!File.Exists(done) || File.ReadAllLines(done).Length < 2); i++) Thread.Sleep(100); var ids = File.Exists(done) ? File.ReadAllLines(done) : []; Check("helper has a session of its own", ids.Length == 2 && ids[0].Trim() == ids[1].Trim(), string.Join("/", ids));
    }

    // ================= pictures =================
    /// <summary>Runs the app's real message loop (timers included) for a while, or until the condition holds.</summary>
    static bool Pump(double seconds, Func<bool> until = null)
    {
        bool hit = false; var frame = new DispatcherFrame(); var end = DateTime.Now.AddSeconds(seconds);
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Normal, (_, _) => { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); if (until?.Invoke() == true) hit = true; if (hit || DateTime.Now > end) frame.Continue = false; });
        t.Start(); Dispatcher.UIThread.PushFrame(frame); t.Stop(); return hit;
    }

    static string _shots, _samples, _results;
    static MainWindow w;
    static readonly RawInputModifiers cmd = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    static TestHost.Group[] Screens(string dir) =>
    [
        new("screens: list and panel", 150, () => { Start(dir); ListAndPanel(); }), new("screens: edit", 120, () => { Start(dir); EditCard(); }),
        new("screens: settings, help, question", 90, () => { Start(dir); Cards(); }), new("screens: converting and keys", 150, () => { Start(dir); Converting(); }),
        new("screens: small window", 150, () => { Start(dir); SmallWindow(); }), new("screens: notifications", 90, () => { Start(dir); Notices(); }), new("screens: menus", 60, () => { Start(dir, files: false); Menus(); }),
    ];

    /// <summary>A new main window with the sample files in it (the samples are made once).</summary>
    static void Start(string dir, bool files = true)
    {
        _shots = Directory.CreateDirectory(dir).FullName; _samples = Path.Combine(AppPaths.Data, "Örnekler"); _results = Path.Combine(AppPaths.Data, "Sonuçlar"); Directory.CreateDirectory(_results);
        var ready = Path.Combine(AppPaths.Data, "samples-ready");
        if (!File.Exists(ready)) { if (Directory.Exists(_samples)) Directory.Delete(_samples, true); Directory.CreateDirectory(_samples); MakeVideos(_samples); MakeAudio(_samples); MakeImages(_samples); MakeDocs(_samples); File.WriteAllText(ready, ""); }
        Ff.Encoders = Ff.Encoders.Where(e => e != "libjxl").ToHashSet();   // like the ffmpeg in the Mac package
        if (Application.Current == null) Program.Font(AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })).SetupWithoutStarting();
        w?.Close(); Program.S = new Settings { Sound = false, UseGpu = Program.S.UseGpu };
        w = new MainWindow(); w.Show();
        if (!files) return;
        w.AddPaths([_samples]);
        Check("files added", Pump(30, () => w.Items.Count >= 14 && w.Items.Where(i => i.Kind is Kind.Video or Kind.Audio).All(i => i.Info != null)), w.Items.Count); Pump(1);
    }

    static void Shot(string name, Window of = null)
    {
        Pump(0.5); using var b = (of ?? w).CaptureRenderedFrame(); Check("picture " + name, b != null);
#pragma warning disable CS0618
        b?.Save(Path.Combine(_shots, name + ".png"));
#pragma warning restore CS0618
    }
    static T Find<T>(Visual v, Func<T, bool> f = null) where T : Visual => v.GetVisualDescendants().OfType<T>().FirstOrDefault(x => f?.Invoke(x) != false);
    static void Click(Window win, Visual v) { if (v == null) throw new Exception("nothing to click"); var p = v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), win).Value; win.MouseMove(p, RawInputModifiers.None); win.MouseDown(p, MouseButton.Left, RawInputModifiers.None); win.MouseUp(p, MouseButton.Left, RawInputModifiers.None); Pump(0.3); }
    static void Press(Key k, RawInputModifiers m = 0, string text = null) { w.KeyPress(k, m, k switch { Key.Escape => PhysicalKey.Escape, Key.Enter => PhysicalKey.Enter, Key.Space => PhysicalKey.Space, Key.Down => PhysicalKey.ArrowDown, Key.Back => PhysicalKey.Backspace, Key.A => PhysicalKey.A, Key.OemComma => PhysicalKey.Comma, _ => PhysicalKey.None }, text); Pump(0.25); }
    static ListBox List => Find<ListBox>(w);
    static Item Named(string n) => w.Items.First(i => i.Name.Contains(n));
    static void Pick(params Item[] items) { List.SelectedItems.Clear(); foreach (var i in items) List.SelectedItems.Add(i); Pump(0.3); }
    static ToggleButton TileOf(Visual v, string id) => Find<ToggleButton>(v, t => t.Classes.Contains("tile") && t.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == Formats.ById(id).Title));
    static bool HasKeyboard<T>() => w.FocusManager.GetFocusedElement() is T;

    static void ListAndPanel()
    {
        Pump(10, () => w.GetVisualDescendants().OfType<ItemRow>().Count(r => ((Item)r.DataContext).Thumb != null) >= 6); Shot("02-list");
        Check("previews in the visible rows", w.GetVisualDescendants().OfType<ItemRow>().Count(r => ((Item)r.DataContext).Thumb != null) >= 6);
        Pick(Named("Tatil")); Shot("03-video"); Click(w, TileOf(w, "gif")); Check("a tile sets the target", Named("Tatil").Target == Formats.Gif); Click(w, TileOf(w, "mp4"));
        Pick(w.Items.Where(i => i.Kind == Kind.Image).ToArray()); Click(w, TileOf(w, "jpg")); Shot("04-images"); Pick(Named("sayfalar")); Shot("05-pdf"); Pick(Named("şarkı")); Shot("06-audio"); Pick(Named("tablo")); Shot("07-data");
        // a typed value counts even if the next thing is a click on a button; the same quality again changes nothing
        Pick(Named("ton")); var field = Find<TextBox>(w, t => t.Classes.Contains("field")); field.Focus(); Pump(0.1); w.KeyTextInput("0:01"); Shot("07b-field"); Click(w, Find<ToggleButton>(w, t => t.Classes.Contains("tile"))); Check("typed trim counts when a button is clicked next", Named("ton").Opt.TrimStart == 1, Named("ton").Opt.TrimStart);
        Named("ton").State = State.Done; Click(w, Find<ToggleButton>(w, t => t.Classes.Contains("seg") && t.IsChecked == true)); Check("same quality again keeps the result", Named("ton").IsDone); Named("ton").Reset(); Named("ton").Opt.TrimStart = 0;
        // sizes: nothing important below 28 points, nothing to read below 12 (11 in badges)
        List.SelectedItems.Clear(); Pump(0.3);
        var small = w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.GetType() == typeof(Button) && b.TemplatedParent == null && (b.Bounds.Width < 28 || b.Bounds.Height < 28)).Select(b => $"{ToolTip.GetTip(b)} {b.Bounds.Width:0}×{b.Bounds.Height:0}").ToList(); Check("everything clickable is at least 28 × 28", small.Count == 0, string.Join(" | ", small));
        var tiny = w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.FontSize < 12).Select(t => t.Text + " " + t.FontSize).Distinct().ToList(); Check("no text below 12", tiny.Count == 0, string.Join(" | ", tiny));
        foreach (var (name, width, height) in new[] { ("08-smallest", w.MinWidth, w.MinHeight), ("08-macbook", 1440d, 790d) }) { w.Width = width; w.Height = height; Pick(Named("Tatil")); Shot(name); var cut = w.GetVisualDescendants().OfType<ItemRow>().Where(r => r.IsEffectivelyVisible).Select(r => r.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == ((Item)r.DataContext).Name)).Where(t => t.Bounds.Width < 80 && t.Text.Length > 11).Select(t => $"{t.Text} {t.Bounds.Width:0}").ToList(); Check($"names can be read at {width}×{height}", cut.Count == 0, string.Join(" | ", cut)); }
        w.Items.Clear(); w.Width = 1280; w.Height = 800; Pump(0.3); w.Close(); w = new MainWindow(); w.Show(); Shot("01-empty");
        foreach (var g in w.GetVisualDescendants().OfType<GlyphIcon>().Select(i => i.Glyph).Where(g => !string.IsNullOrEmpty(g)).Distinct()) if (!GlyphIcon.Known(g)) Check("icon " + ((int)g[0]).ToString("X"), false);
    }

    static void EditCard()
    {
        var vid = Named("Tatil"); w.OpenEditor(vid); var ed = w.Editor; var sw = System.Diagnostics.Stopwatch.StartNew(); Check("edit: first picture", Pump(20, () => ed.HasPicture), sw.ElapsedMilliseconds + " ms"); Shot("09-edit");
        var bar = Find<RangeBar>(ed); var o = bar.TranslatePoint(new Point(7, 16), w).Value; double len = bar.Bounds.Width - 14; w.MouseDown(o, MouseButton.Left, RawInputModifiers.None); w.MouseMove(new Point(o.X + len / 4, o.Y), RawInputModifiers.LeftMouseButton); w.MouseUp(new Point(o.X + len / 4, o.Y), MouseButton.Left, RawInputModifiers.None); Pump(1);
        Press(Key.Space, text: " "); Check("edit: Space plays", ed.IsPlaying); var pos = ed.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text is "0:01" or "0:02" && t.FontSize == 13); Pump(5, () => pos.Text == "0:02"); Shot("10-edit-playing"); Check("edit: position moves", Fmt.ParseTime(pos.Text) >= 2, pos.Text); Check("edit: stops at the end by itself", Pump(15, () => !ed.IsPlaying));
        Press(Key.Enter); Check("edit: Return applies the dragged start", Math.Abs(vid.Opt.TrimStart - 1) < 0.11 && vid.Opt.TrimEnd == 0 && vid.IsEdited, vid.EditSummary);
        w.OpenEditor(vid); Pump(0.3); Press(Key.Escape); Check("edit: Esc closes it", Find<EditView>(w) == null);
        var song = Named("şarkı"); song.Edit = new Edit { VolumeDb = 6, FadeOut = 2 }; w.OpenEditor(song); Shot("11-edit-audio");
        // an open drop-down list gets Esc first, the card stays
        var combo = Find<ComboBox>(w.Editor); combo.Focus(); combo.IsDropDownOpen = true; Pump(0.3); Press(Key.Escape); bool kept = Find<EditView>(w) != null; combo.IsDropDownOpen = false; Pump(0.2); Press(Key.Escape); Check("Esc closes an open list before the card", kept && Find<EditView>(w) == null);
    }

    static void Cards()
    {
        Press(Key.OemComma, cmd); Shot("12-settings"); Press(Key.Escape); w.ShowHelp(); Shot("13-help"); Press(Key.Escape);
        var ask = w.Ask(Loc.T("main.closeRunning"), Loc.T("mac.quit.stop"), Loc.T("mac.quit.keep"), danger: true); Shot("14-question"); Press(Key.Enter); Check("Return doesn't stop a conversion", !ask.IsCompleted); Press(Key.Escape); Check("Esc keeps it going", ask.IsCompleted && !ask.Result);
        ask = w.Ask(Loc.T("mac.update.allow"), Loc.T("update.update")); Shot("14b-update-question"); Press(Key.Enter); Check("Return presses the button of a harmless question", ask.IsCompleted && ask.Result);
        w.ShowHelp(); Press(Key.Escape); Check("after a card the list has the keyboard again", HasKeyboard<ListBoxItem>());
    }

    static void Converting()
    {
        var vid = Named("Tatil"); var song = Named("şarkı"); song.Edit = new Edit { VolumeDb = 6, FadeOut = 2 };
        Program.S.OutputMode = 2; Program.S.CustomDir = _results; Pick(vid, song, Named("foto"), Named("saydam"), Named("tablo"), Named("dikey")); foreach (var i in w.Items.Where(i => i.Kind == Kind.Image)) i.Target = Formats.Webp; Named("dikey").Target = Formats.Webm;
        w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); Pump(0.7, () => w.Items.Any(i => i.IsRunning && i.Progress > 0.05)); Shot("15-converting"); Check("converted with Return", Pump(90, () => !w.Running), w.Items.Count(i => i.IsDone)); Shot("16-done"); Check("all six are done", w.Items.Count(i => i.IsDone) == 6, string.Join(" | ", w.Items.Where(i => i.IsError).Select(i => i.Name + " " + i.Message)));
        Press(Key.A, cmd, "a"); Check("⌘A selects all", List.SelectedItems.Count == w.Items.Count); Press(Key.Escape); Check("Esc clears the selection", List.SelectedItems.Count == 0);
        Press(Key.Down); int at = List.SelectedIndex; Press(Key.Down); Check("arrow keys move in the list", at >= 0 && List.SelectedIndex == at + 1 && List.SelectedItems.Count == 1, List.SelectedIndex);
        int before = w.Items.Count; var second = w.Items[List.SelectedIndex]; Press(Key.Back); Check("⌫ removes the row, the list keeps the keyboard", w.Items.Count == before - 1 && !w.Items.Contains(second) && HasKeyboard<ListBoxItem>());
        List.SelectedItems.Clear(); var sv = Find<ScrollViewer>(List); sv.Offset = new Vector(0, 200); Pump(0.2); w.Remove(w.Items[^1]); Pump(0.3); Check("removing a row does not make the list jump", Math.Abs(sv.Offset.Y - 200) < 70, sv.Offset.Y); sv.Offset = default; Pump(0.2);
        var rp = Find<ItemRow>(w, r => r.IsEffectivelyVisible).TranslatePoint(new Point(120, 30), w).Value; w.MouseMove(rp); w.MouseDown(rp, MouseButton.Right); w.MouseUp(rp, MouseButton.Right); Pump(0.4); Shot("17-menu"); Press(Key.Escape);
        var bad = Path.Combine(_samples, "bozuk.mp4"); File.WriteAllText(bad, "this is not a video"); w.AddPaths([bad]); Pump(5, () => w.Items.Any(i => i.Name == "bozuk.mp4")); Pick(Named("bozuk")); var it = Named("bozuk"); Press(Key.Enter); Pump(30, () => it.IsError); Check("a real error is explained", it.IsError && !string.IsNullOrWhiteSpace(it.Message), it.Message); Shot("18-error"); File.Delete(bad);
    }

    static void SmallWindow()
    {
        QuickWindow Quick(params string[] names) { var q = new QuickWindow(); q.Add(names.Select(n => Named(n).Path)); q.Show(); Pump(2); return q; }
        var q1 = Quick("Tatil"); Shot("20-quick-video", q1); var q2 = Quick("foto", "saydam", "resim.webp"); Shot("21-quick-images", q2);
        Program.S.OutputMode = 2; Program.S.CustomDir = _results; Click(q2, TileOf(q2, "pdf")); Check("small window converts", Pump(40, () => !q2.Busy)); Shot("22-quick-done", q2);
        q1.Start(Formats.Webm); Pump(0.4); q1.Close(); Check("closed while converting: goes on hidden", q1.Busy && q1.Hidden && !q1.IsVisible); Check("then a notification tells the result", Pump(90, () => !q1.Busy) && Pump(2, () => Notice.OpenCount > 0)); Notice.CloseAll(); q2.Close(); Pump(0.3);
        var q3 = Quick("Tatil", "tablo"); Shot("23-quick-nothing", q3); q3.Close();
    }

    static void Notices()
    {
        var done = new NoticeInfo { Ok = 6, Bytes = 1_900_000, Saved = Fmt.Bytes(2_300_000), Outputs = [_results] }; var n1 = Notice.Show(done, true); Pump(1.2); Shot("24-notice", n1);
        var some = new NoticeInfo { Ok = 1, Failed = 3, Bytes = 1_250_000, Outputs = [_results], Errors = [("Röportaj.mov", Loc.T("ff.err.invalid")), ("ses.mp3", Loc.T("err.noAudio")), ("c.png", "?")] }; var n2 = Notice.Show(some, true); Pump(1.2); Shot("25-notice-errors", n2);
        var n3 = Notice.ShowUpdate("0.0.9", "## New\n- **Mac version**\n- Faster GIFs\n- Smaller things", () => { }, () => { }); Pump(1.2); n3.ToggleNotes(); Shot("26-update", n3);
        var area = w.Screens.Primary.WorkingArea; Check("notifications: bottom right, on top of each other", n1.Position.Y + n1.Height <= area.Bottom + 1 && n1.Position.X + n1.Width <= area.Right + 1 && n2.Position.Y < n1.Position.Y, $"{n1.Position} {n2.Position} {n3.Position} in {area}");
        Notice.CloseAll();
    }

    /// <summary>Every menu entry has a text in the right language, no key twice, and the standard items Avalonia adds are named too.</summary>
    static void Menus()
    {
        var app = NativeMenu.GetMenu(Application.Current); if (!app.Items.OfType<NativeMenuItem>().Any(i => i.Header == "Services")) foreach (var h in new[] { "Services", "Hide Alchemy", "Hide Others", "Show All", "Quit" }) app.Add(new NativeMenuItem(h));
        App.NameSystemItems(); var win = NativeMenu.GetMenu(w); var all = new List<(string path, NativeMenuItem i)>(); void Walk(NativeMenu m, string at) { foreach (var i in m.Items.OfType<NativeMenuItem>()) { all.Add((at + i.Header, i)); if (i.Menu != null) Walk(i.Menu, at + i.Header + " > "); } } Walk(app, ""); Walk(win, "");
        Console.WriteLine("     " + string.Join(" | ", all.Select(a => a.path + (a.i.Gesture != null ? " (" + a.i.Gesture + ")" : ""))));
        Check("menus: every entry has its text", all.All(a => !string.IsNullOrWhiteSpace(a.i.Header) && !a.i.Header.Contains("mac.")));
        Check("menus: standard items are named", all.Any(a => a.i.Header == Loc.T("mac.bar.hideOthers")) && all.Any(a => a.i.Header == Loc.T("mac.bar.quit")) && (Loc.Lang == "en" || !all.Any(a => a.i.Header is "Services" or "Quit" or "Hide Others")));
        var twice = all.Where(a => a.i.Gesture != null).GroupBy(a => a.i.Gesture.ToString()).Where(g => g.Count() > 1).Select(g => g.Key).ToList(); Check("menus: no key twice", twice.Count == 0, string.Join(" ", twice));
        App.NameSystemItems(); Check("menus: naming again changes nothing", all.All(a => !string.IsNullOrEmpty(a.i.Header)));
    }
}
#endif
