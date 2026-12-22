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
///   --selftest=folder [--part=video|audio|image|doc|unit] [--nogpu]   makes sample files and really converts them to every target
///   --shots=folder                                                     opens every screen with sample files and saves pictures
/// Both need CREAPS_DATA_DIR (a sandbox for settings) and take --lang=en|tr.
/// </summary>
static class MacTests
{
    static int _fail, _ok; static readonly object _lock = new();
    static void Check(string name, bool ok, object info = null) { lock (_lock) { if (ok) _ok++; else _fail++; Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (info == null ? "" : "  [" + info + "]")); } }

    public static bool TryRun(string[] args, out int code)
    {
        code = 0; string V(string k) => args.FirstOrDefault(a => a.StartsWith(k))?[k.Length..];
        string self = V("--selftest="), shots = V("--shots=");
        if (self == null && shots == null) return false;
        Console.OutputEncoding = Encoding.UTF8;
        if (!AppPaths.IsOverride) { Console.WriteLine("CREAPS_DATA_DIR must be set"); code = 2; return true; }
        Loc.Init(V("--lang=") ?? "en"); Program.S = new Settings { UseGpu = !args.Contains("--nogpu"), Sound = false }; Settings.NoSave = true;
        var dir = Path.GetFullPath(self ?? shots); var part = V("--part=");
        try { if (self != null) Engine(dir, part).GetAwaiter().GetResult(); else Shots(dir); } catch (Exception x) { Check("no exception", false, x); }
        Temp.Clean();
        Console.WriteLine($"{_ok} passed, {_fail} failed"); code = _fail == 0 ? 0 : 1;
        return true;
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

    static async Task Engine(string dir, string part)
    {
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) throw new InvalidOperationException("The sandbox must be new or empty: " + dir);
        bool Want(string p) => part == null || part == p;
        string d = Path.Combine(dir, "in"), outDir = Path.Combine(dir, "out"); Directory.CreateDirectory(d); Directory.CreateDirectory(outDir);
        Program.S.OutputMode = 2; Program.S.CustomDir = outDir;
        Console.WriteLine($"ffmpeg: {Ff.FFmpeg}  VideoToolbox: h264={Ff.VideoToolbox} hevc={Ff.VideoToolboxHevc}  encoders: {Ff.Encoders.Count}  free memory: {Runner.FreeRamMb()} MB  slots: {new Runner(Program.S).Slots()}");
        Check("ffmpeg found", Ff.Available);
        if (Want("unit")) Unit(Path.Combine(dir, "unit"));
        if (Want("video")) MakeVideos(d);
        if (Want("audio")) MakeAudio(d);
        if (Want("image")) MakeImages(d);
        if (Want("doc")) MakeDocs(d);

        // every file to every target it is offered
        var (found, skipped) = Batch.Scan([d], new());
        if (Want("doc")) Check("scan: photo library is left alone", !found.Any(f => f.path.Contains("gizli")), found.Count);
        var jobs = found.SelectMany(f => Formats.TargetsFor(f.kind, Path.GetExtension(f.path), false).Where(t => !Formats.MergeOnly(t)).Select(t => (name: $"{Path.GetFileName(f.path)} → {t.Id}", it: Make(f.path, t)))).ToList();
        string File_(string n) => found.FirstOrDefault(f => f.path.EndsWith(n)).path;
        if (File_("Tatil videosu.mp4") is string vid)
        {
            void J(string n, Item it) => jobs.Add((n, it));
            J("target size 1 MB", Make(vid, Formats.Mp4, o => o.SizeLimitMb = 1)); J("trim 1–3 s at 2×", Make(vid, Formats.Mp4, o => { o.TrimStart = 1; o.TrimEnd = 3; o.Speed = 2; }));
            J("rotate + 480p + mirror", Make(vid, Formats.Mp4Hevc, o => { o.Rotate = 90; o.VideoHeight = 480; o.FlipH = true; }));
            J("edit: trim, +6 dB, fades", Make(vid, Formats.Mp4, o => { o.TrimStart = 1; o.TrimEnd = 4; }, e => { e.VolumeDb = 6; e.FadeIn = 0.5; e.FadeOut = 1; }));
            J("edit: gif 32 colours, 8 fps, 240 px", Make(vid, Formats.Gif, o => o.TrimEnd = 2, e => { e.GifColors = 32; e.GifFps = 8; e.GifWidth = 240; e.GifDither = false; }));
            J("edit: mp3 −10 dB, even volume", Make(vid, Formats.Mp3, o => o.TrimEnd = 2.5, e => { e.VolumeDb = -10; e.Normalize = true; }));
            // names a Mac allows: a percent sign (looks like a pattern to ffmpeg) and, on a Mac, quotes and backslashes
            var odd = Path.Combine(dir, OperatingSystem.IsWindows() ? "100%d ' ödev.mp4" : "100%d \"tırnak\" \\ ödev\\.mp4"); File.Copy(vid, odd);
            J("odd name: frames", Make(odd, Formats.FramesJpg)); J("odd name: cover", Make(odd, Formats.Thumb)); J("odd name: mp3", Make(odd, Formats.Mp3)); J("odd name: mkv", Make(odd, Formats.Mkv));
        }
        if (File_("saydam.png") is string png) { jobs.Add(("50% + grey + 90°", Make(png, Formats.Webp, o => { o.ImageSize = "50%"; o.Grayscale = true; o.Rotate = 90; }))); jobs.Add(("A4 page", Make(png, Formats.Pdf, o => o.PdfA4 = true))); }
        await Batch.RunAll(new Runner(Program.S), jobs.Select(j => j.it).ToList(), default);
        foreach (var (name, it) in jobs)
            try
            {
                if (it.Target.Id == "txt" && it.Name.StartsWith("sayfalar")) { Check(name + " (pictures only: a clear message)", it.IsError && it.Message == Loc.T("err.pdfNoText"), it.Message); continue; }
                if (!it.IsDone) { Check(name, false, it.StateText); continue; }
                foreach (var o in it.OutputFolder != null ? Directory.GetFiles(it.OutputFolder).Take(3) : it.Outputs) Verify(o);
                Check(name, true, (it.OutputFolder != null ? it.Outputs.Count + " files, " : "") + it.Result);
            }
            catch (Exception e) { Check(name, false, e.Message); }
        Check("nothing half-written is left", !Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories).Any(f => f.Contains(Runner.WritingMark)));

        async Task Merge(string name, Target t, Func<string, bool> pick, Action<Options> opt = null)
        {
            var run = found.Where(f => pick(f.path)).Select(f => Make(f.path, t, opt)).ToList(); if (run.Count < 2) return;
            Check("merge offered: " + name, Batch.MergeActive(run, true));
            await Batch.RunMerge(new Runner(Program.S), run, default);
            try { if (!run[0].IsDone) throw new Exception(run[0].StateText); Verify(run[0].Outputs[0]); Check("merge " + name, true, Path.GetFileName(run[0].Outputs[0]) + " " + Fmt.Bytes(run[0].OutSize)); } catch (Exception e) { Check("merge " + name, false, e.Message); }
        }
        bool K(string f, Kind k) => Formats.KindOf(f) == k;
        await Merge("videos → mp4", Formats.Mp4, f => K(f, Kind.Video)); await Merge("videos → gif", Formats.Gif, f => K(f, Kind.Video)); await Merge("sounds → mp3", Formats.Mp3, f => K(f, Kind.Audio));
        await Merge("images → pdf", Formats.Pdf, f => K(f, Kind.Image)); await Merge("images → slideshow", Formats.Slideshow, f => K(f, Kind.Image), o => o.SlideSec = 1); await Merge("images → gif", Formats.GifStill, f => K(f, Kind.Image));
        await Merge("images → webp", Formats.WebpAnim, f => K(f, Kind.Image)); await Merge("pdfs → pdf", Formats.Pdf, f => K(f, Kind.Pdf));

        if (Want("image")) Pixels(d, dir);
        if (Want("doc")) Pdf(d);
        if (Want("video") && File_("Tatil videosu.mp4") is string v2) { Stop(v2); Preview(v2); if (Program.S.UseGpu) Hardware(v2); }
        if (OperatingSystem.IsMacOS() && Want("unit")) Mac(dir);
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

    /// <summary>Only on a real Mac: the system calls.</summary>
    static void Mac(string dir)
    {
        var png = Path.Combine(dir, "mac.png"); using (var b = new SKBitmap(400, 300)) { using (var c = new SKCanvas(b)) { c.Clear(SKColors.Blue); using var red = new SKPaint { Color = SKColors.Red }; c.DrawRect(0, 0, 200, 300, red); } ImageEngine.Write(b, SKEncodedImageFormat.Png, 100, png); }
        foreach (var (ext, fmt) in new[] { ("heic", "heic"), ("tiff", "tiff"), ("jp2", "jp2") })
        {
            var f = Path.Combine(dir, "mac." + ext); var r = Files.Tool("/usr/bin/sips", 30000, "-s", "format", fmt, png, "--out", f).GetAwaiter().GetResult();
            if (!File.Exists(f)) { Console.WriteLine($"SKIP  sips could not write {ext}: {r.output}"); continue; }
            using var b = ImageEngine.Load(f); var (l, rr) = (b.GetPixel(20, 20), b.GetPixel(380, 280)); Check("reads " + ext, b.Width == 400 && b.Height == 300 && l.Red > 200 && l.Blue < 60 && rr.Blue > 200 && rr.Red < 60, $"{b.Width}×{b.Height} {l} {rr}");
            using var s = ImageEngine.Small(f, 100); Check("small " + ext, s?.Width == 100, s?.Width);
        }
        // our own TIFF and BMP, read by the system
        foreach (var t in new[] { Formats.Tiff, Formats.Bmp }) { var f = Path.Combine(dir, "ours." + t.Ext); using var b = ImageEngine.Load(png); ImageEngine.Save(b, t, new Options(), f, default); var r = Files.Tool("/usr/bin/sips", 30000, "-g", "pixelWidth", "-g", "pixelHeight", "-g", "hasAlpha", f).GetAwaiter().GetResult(); Check("macOS opens our " + t.Ext, r.exit == 0 && r.output.Contains("pixelWidth: 400"), r.output.Replace("\n", " ")); }
        using (MacNative.KeepAwake()) { var pm = Files.Tool("/usr/bin/pmset", 20000, "-g", "assertions").GetAwaiter().GetResult(); Check("stays awake while converting", pm.output.Contains("Alchemy: converting files"), pm.output.Length); }
        Check("may sleep again afterwards", !Files.Tool("/usr/bin/pmset", 20000, "-g", "assertions").GetAwaiter().GetResult().output.Contains("Alchemy: converting files"));
        // the update helper: marks the download, survives, and brings the old version back when the new one can't be put in place
        var app = Path.Combine(dir, "Mark me.app", "Contents"); Directory.CreateDirectory(app); File.WriteAllText(Path.Combine(app, "x"), "x"); MacNative.MarkDownloaded(Path.GetDirectoryName(app)); Check("download is marked", Files.Tool("/usr/bin/xattr", 20000, "-p", "com.apple.quarantine", Path.Combine(app, "x")).GetAwaiter().GetResult().output.StartsWith("0181;"));
        var done = Path.Combine(dir, "detached"); MacNative.SpawnDetached("/bin/sh", "-c", "ps -o pgid= -p $$ > \"$1\"; echo $$ >> \"$1\"", "t", done); for (int i = 0; i < 40 && (!File.Exists(done) || File.ReadAllLines(done).Length < 2); i++) Thread.Sleep(100); var ids = File.Exists(done) ? File.ReadAllLines(done) : []; Check("helper has a session of its own", ids.Length == 2 && ids[0].Trim() == ids[1].Trim(), string.Join("/", ids));
        Check("free memory", MacNative.FreeMemoryMb() is > 50 and < 2_000_000, MacNative.FreeMemoryMb()); Check("a local file is not in the cloud", !MacNative.IsCloudOnly(png));
        var lint = Files.Tool("/usr/bin/plutil", 20000, ["-lint", .. Finder.Set(true) ? Directory.GetFiles(AppPaths.Services, "*", SearchOption.AllDirectories) : []]).GetAwaiter().GetResult(); Check("quick action: plutil accepts it", lint.exit == 0, lint.output.Trim().Replace("\n", " "));
    }

    // ================= pictures =================
    /// <summary>Runs the app's real message loop (timers included) for a while, or until the condition holds.</summary>
    static bool Pump(double seconds, Func<bool> until = null)
    {
        bool hit = false; var frame = new DispatcherFrame(); var end = DateTime.Now.AddSeconds(seconds);
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Normal, (_, _) => { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); if (until?.Invoke() == true) hit = true; if (hit || DateTime.Now > end) frame.Continue = false; });
        t.Start(); Dispatcher.UIThread.PushFrame(frame); t.Stop(); return hit;
    }

    static void Shots(string dir)
    {
        Directory.CreateDirectory(dir); var d = Path.Combine(AppPaths.Data, "Örnekler"); if (Directory.Exists(d)) Directory.Delete(d, true); Directory.CreateDirectory(d); MakeVideos(d); MakeAudio(d); MakeImages(d); MakeDocs(d);
        Ff.Encoders = Ff.Encoders.Where(e => e != "libjxl").ToHashSet();   // like the ffmpeg in the Mac package
        AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var outDir = Path.Combine(AppPaths.Data, "Sonuçlar"); Directory.CreateDirectory(outDir);
        void Shot(string name, Window of)
        {
            Pump(0.5); using var b = of.CaptureRenderedFrame(); Check("picture " + name, b != null);
#pragma warning disable CS0618
            b?.Save(Path.Combine(dir, name + ".png"));
#pragma warning restore CS0618
        }
        T Find<T>(Visual w, Func<T, bool> f = null) where T : Visual => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => f?.Invoke(x) != false);
        void Click(Window w, Visual v) { if (v == null) throw new Exception("nothing to click"); var p = v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), w).Value; w.MouseMove(p, RawInputModifiers.None); w.MouseDown(p, MouseButton.Left, RawInputModifiers.None); w.MouseUp(p, MouseButton.Left, RawInputModifiers.None); Pump(0.3); }
        var cmd = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

        var w = new MainWindow(); w.Show(); Shot("01-empty", w);
        w.AddPaths([d]); Check("files added", Pump(20, () => w.Items.Count >= 14 && w.Items.Where(i => i.Kind is Kind.Video or Kind.Audio).All(i => i.Info != null)), w.Items.Count); Pump(2.5); Shot("02-list", w);
        Check("previews in the visible rows", w.GetVisualDescendants().OfType<ItemRow>().Select(r => (Item)r.DataContext).Count(i => i.Thumb != null) >= 6);
        ListBox list = Find<ListBox>(w); Item Named(string n) => w.Items.First(i => i.Name.Contains(n)); void Pick(params Item[] items) { list.SelectedItems.Clear(); foreach (var i in items) list.SelectedItems.Add(i); Pump(0.3); }
        void Tile(string id) => Click(w, Find<ToggleButton>(w, t => t.Classes.Contains("tile") && t.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == Formats.ById(id).Title)));
        Pick(Named("Tatil")); Shot("03-video", w); Tile("gif"); Check("a tile sets the target", Named("Tatil").Target == Formats.Gif); Tile("mp4");
        Pick(w.Items.Where(i => i.Kind == Kind.Image).ToArray()); Tile("jpg"); Shot("04-images", w); Pick(Named("sayfalar")); Shot("05-pdf", w); Pick(Named("şarkı")); Shot("06-audio", w); Pick(Named("tablo")); Shot("07-data", w);

        // a typed value counts even if the next thing is a click on a button; the same quality again changes nothing
        Pick(Named("ton")); var field = Find<TextBox>(w, t => t.Classes.Contains("field")); field.Focus(); Pump(0.1); w.KeyTextInput("0:01"); Click(w, Find<ToggleButton>(w, t => t.Classes.Contains("tile"))); Check("typed trim counts when a button is clicked next", Named("ton").Opt.TrimStart == 1, Named("ton").Opt.TrimStart);
        Named("ton").State = State.Done; Click(w, Find<ToggleButton>(w, t => t.Classes.Contains("seg") && t.IsChecked == true)); Check("same quality again keeps the result", Named("ton").IsDone); Named("ton").Reset(); Named("ton").Opt.TrimStart = 0;
        // edit: play, drag the handle, volume, apply
        var vid = Named("Tatil"); list.SelectedItems.Clear(); w.OpenEditor(vid); var ed = w.Editor; var sw = System.Diagnostics.Stopwatch.StartNew(); Check("edit: first picture", Pump(20, () => ed.HasPicture), sw.ElapsedMilliseconds + " ms"); Shot("08-edit", w);
        var bar = Find<RangeBar>(ed); var o = bar.TranslatePoint(new Point(7, 15), w).Value; double len = bar.Bounds.Width - 14; w.MouseDown(o, MouseButton.Left, RawInputModifiers.None); w.MouseMove(new Point(o.X + len / 4, o.Y), RawInputModifiers.LeftMouseButton); w.MouseUp(new Point(o.X + len / 4, o.Y), MouseButton.Left, RawInputModifiers.None); Pump(1);
        w.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " "); Check("edit: Space plays", ed.IsPlaying); Pump(1.6); double moved = 0; var pos = ed.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text is "0:02" or "0:01" or "0:03"); moved = Fmt.ParseTime(pos.Text); Shot("09-edit-playing", w); Check("edit: position moves", moved >= 1, pos.Text); Check("edit: stops at the end by itself", Pump(8, () => !ed.IsPlaying));
        w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); Pump(0.3); Check("edit: Return applies the dragged start is applied", Math.Abs(vid.Opt.TrimStart - 1) < 0.11 && vid.Opt.TrimEnd == 0 && vid.IsEdited, vid.EditSummary);
        w.OpenEditor(vid); Pump(0.3); w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(0.2); Check("edit: Esc closes it", Find<EditView>(w) == null);
        var song = Named("şarkı"); song.Edit = new Edit { VolumeDb = 6, FadeOut = 2 }; w.OpenEditor(song); Shot("10-edit-audio", w); w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(0.2);

        w.ShowSettings(); Shot("11-settings", w); w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); w.ShowHelp(); Shot("12-help", w); w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        _ = w.Ask(Loc.T("main.closeRunning"), Loc.T("mac.quit.stop")); Shot("13-question", w); w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(0.2);

        // convert the list with the button, then an error
        Program.S.OutputMode = 2; Program.S.CustomDir = outDir; Pick(vid, song, Named("foto"), Named("saydam"), Named("tablo"), Named("dikey")); foreach (var i in w.Items.Where(i => i.Kind == Kind.Image)) i.Target = Formats.Webp; Named("dikey").Target = Formats.Webm;
        w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); Pump(0.7, () => w.Items.Any(i => i.IsRunning && i.Progress > 0.05)); Shot("14-converting", w); Check("converted with Return", Pump(60, () => !w.Running), w.Items.Count(i => i.IsDone)); Shot("15-done", w); Check("all six are done", w.Items.Count(i => i.IsDone) == 6);
        w.KeyPress(Key.A, cmd, PhysicalKey.A, "a"); Pump(0.2); Check("⌘A selects all", list.SelectedItems.Count == w.Items.Count); w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(0.2); Check("Esc clears the selection", list.SelectedItems.Count == 0);
        w.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null); Pump(0.2); int at = list.SelectedIndex; w.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null); Pump(0.2); Check("arrow keys move in the list", at >= 0 && list.SelectedIndex == at + 1 && list.SelectedItems.Count == 1, list.SelectedIndex);
        int before = w.Items.Count; int row2 = list.SelectedIndex; var second = w.Items[row2]; w.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null); Pump(0.3); Check("⌫ removes the row, the list keeps the keyboard", w.Items.Count == before - 1 && !w.Items.Contains(second) && w.FocusManager.GetFocusedElement() is ListBoxItem);
        list.SelectedItems.Clear(); var sv = Find<ScrollViewer>(list); sv.Offset = new Vector(0, 200); Pump(0.2); w.Remove(w.Items[^1]); Pump(0.3); Check("removing a row does not make the list jump", Math.Abs(sv.Offset.Y - 200) < 70, sv.Offset.Y); sv.Offset = default; Pump(0.2);
        w.ShowHelp(); Pump(0.2); w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(0.2); Check("after a card the list has the keyboard again", w.FocusManager.GetFocusedElement() is ListBoxItem);
        var rp = Find<ItemRow>(w, r => r.IsEffectivelyVisible).TranslatePoint(new Point(120, 30), w).Value; w.MouseMove(rp); w.MouseDown(rp, MouseButton.Right); w.MouseUp(rp, MouseButton.Right); Pump(0.4); Shot("24-menu", w); w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(0.2); list.SelectedItems.Clear(); w.Items.Insert(row2, second); Pump(0.2);

        // small window
        QuickWindow Quick(params string[] names) { var q = new QuickWindow(); q.Add(names.Select(n => Named(n).Path)); q.Show(); Pump(2); return q; }
        var q1 = Quick("Tatil"); Shot("16-quick-video", q1); var q2 = Quick("foto", "saydam", "resim.webp"); Shot("17-quick-images", q2); var pngs = Find<ToggleButton>(q2, t => t.Classes.Contains("tile") && t.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "PDF")); Click(q2, pngs); Check("small window converts", Pump(20, () => !q2.Busy)); Shot("18-quick-done", q2);
        q1.Start(Formats.Webm); Pump(0.4); q1.Close(); Check("closed while converting: goes on hidden", q1.Busy && q1.Hidden && !q1.IsVisible); Check("then a notification tells the result", Pump(60, () => !q1.Busy) && Pump(2, () => Notice.OpenCount > 0)); Notice.CloseAll(); q2.Close(); Pump(0.3);
        var q3 = Quick("Tatil", "tablo"); Shot("19-quick-nothing", q3); q3.Close();

        // notifications
        var done = NoticeInfo.From(w.Items.Where(i => i.IsDone)); var n1 = Notice.Show(done, true); Pump(1.2); Shot("20-notice", n1);
        var one = new NoticeInfo { Ok = 1, Failed = 3, Bytes = 1_250_000, Outputs = [outDir], Errors = [("Röportaj.mov", Loc.T("ff.err.invalid")), ("ses.mp3", Loc.T("err.noAudio")), ("c.png", "?")] }; var n2 = Notice.Show(one, true); Pump(1.2); Shot("21-notice-errors", n2);
        var n3 = Notice.ShowUpdate("0.0.9", "## New\n- **Mac version**\n- Faster GIFs\n- Smaller things", () => { }, () => { }); Pump(1.2); n3.ToggleNotes(); Shot("22-update", n3); Notice.CloseAll();
        Check("a real error is explained", ErrorRow(w, d)); Shot("23-error", w);
        foreach (var win in new Window[] { w }) foreach (var g in win.GetVisualDescendants().OfType<GlyphIcon>().Select(i => i.Glyph).Where(g => !string.IsNullOrEmpty(g)).Distinct()) if (!GlyphIcon.Known(g)) Check("icon " + ((int)g[0]).ToString("X"), false);
        Ff.Encoders = null;
    }

    static bool ErrorRow(MainWindow w, string d)
    {
        var bad = Path.Combine(d, "bozuk.mp4"); File.WriteAllText(bad, "this is not a video"); w.AddPaths([bad]); Pump(2); var it = w.Items.FirstOrDefault(i => i.Name == "bozuk.mp4"); if (it == null) return false;
        w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); Pump(20, () => it.IsError); return it.IsError && !string.IsNullOrWhiteSpace(it.Message);
    }
}
#endif
