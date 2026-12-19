using System.Diagnostics;

namespace Alchemy;

/// <summary>Routes each job to the right engine, determines the output path, and runs the queue in parallel.</summary>
public sealed class Runner
{
    readonly Settings S;
    public Runner(Settings s) { S = s; }

    // ---------------- output path ----------------
    public string OutDir(string src)
    {
        var dir = Path.GetDirectoryName(src);
        switch (S.OutputMode)
        {
            case 1: dir = Path.Combine(dir, SubFolder); break;
            case 2 when !string.IsNullOrWhiteSpace(S.CustomDir): dir = S.CustomDir; break;
        }
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Folder name for the "Save to subfolder" option (a brand name; does not change with language).</summary>
    public const string SubFolder = AppPaths.Name;

    /// <summary>To avoid leaving partial files, output is first written with this marker and moved to its real name when done.</summary>
    public const string WritingMark = ".alchemy-writing.";

    /// <summary>Is ffmpeg needed for this job?</summary>
    public static bool NeedsFfmpeg(Item it, Target t) =>
        it.Kind is Kind.Video or Kind.Audio or Kind.Anim or Kind.Subtitle
        || t.Group is Group.Video or Group.Audio
        || t.Id is "avif" or "jxl"
        || it.Kind == Kind.Image && !ImageEngine.NativeExt(it.Ext);

    static readonly object _nameLock = new();
    static readonly HashSet<string> _reserved = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reserves a non-colliding file name (so jobs running at the same time do not get the same name).</summary>
    public string Unique(string dir, string baseName, string ext, string src)
    {
        lock (_nameLock)
        {
            string p = Path.Combine(dir, baseName + "." + ext);
            bool same = string.Equals(Path.GetFullPath(p), Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase);
            if (S.Overwrite && !same && !_reserved.Contains(p)) { _reserved.Add(p); return p; }
            for (int i = 1; File.Exists(p) || Directory.Exists(p) || _reserved.Contains(p) || same; i++)
            {
                p = Path.Combine(dir, $"{baseName} ({i}).{ext}");
                same = false;
            }
            _reserved.Add(p);
            return p;
        }
    }

    public string UniqueDir(string dir, string name)
    {
        lock (_nameLock)
        {
            string p = Path.Combine(dir, name);
            for (int i = 1; Directory.Exists(p) || File.Exists(p) || _reserved.Contains(p); i++) p = Path.Combine(dir, $"{name} ({i})");
            _reserved.Add(p);
            Directory.CreateDirectory(p);
            return p;
        }
    }

    static void Release(string p) { lock (_nameLock) _reserved.Remove(p); }

    // ---------------- single file ----------------
    public void Run(Item it, CancellationToken ct)
    {
        var t = it.Target ?? throw new UserError(Loc.T("err.noTarget"));
        if (NeedsFfmpeg(it, t)) Ff.Require(ct, m => it.Message = m);
        Action<double> prog = v => it.Progress = v;
        var dir = OutDir(it.Path);
        string outPath = null;
        try
        {
            if (t.Folder)
            {
                string label = t.Id is "frames-png" or "frames-jpg" ? Loc.T("name.frames") : Loc.T("name.pages");
                var folder = UniqueDir(dir, Loc.F("name.folderPattern", it.Base, label));
                it.OutputFolder = folder;
                List<string> files = t.Id switch
                {
                    "frames-png" or "frames-jpg" => Frames(it, t, folder, prog, ct),
                    "pages-png" or "pages-jpg" => Pages(it, t, folder, prog, ct),
                    "pdf-split" => PdfEngine.Split(it.Path, folder, it.Base, prog, ct),
                    _ => throw new UserError(Loc.T("err.unsupported"))
                };
                it.Outputs.AddRange(files);
                if (files.Count == 0) throw new UserError(Loc.T("err.noFiles"));
                it.OutSize = files.Sum(f => new FileInfo(f).Length);
                Release(folder);
                return;
            }

            outPath = Unique(dir, it.Base, t.Ext, it.Path);
            var tmp = outPath + WritingMark + t.Ext;   // temporary name first, to avoid leaving a partial file
            List<string> extra = null;
            switch (it.Kind)
            {
                case Kind.Video or Kind.Audio or Kind.Subtitle:
                    MediaEngine.Convert(it, t, tmp, prog, ct); break;
                case Kind.Anim:
                    if (t.Group == Group.Image && t.Id != "frames-png") ImageEngine.Convert(it, t, tmp, prog, ct);
                    else MediaEngine.Convert(it, t, tmp, prog, ct);
                    break;
                case Kind.Image:
                    ImageEngine.Convert(it, t, tmp, prog, ct); break;
                case Kind.Pdf:
                    if (t.Id == "txt") PdfEngine.ToText(it.Path, tmp, prog, ct);
                    else if (t.Id == "docx") { it.Message = Loc.T("state.withWord"); OfficeEngine.WordConvert(it.Path, t, tmp, ct); }
                    else throw new UserError(Loc.T("err.singlePdf"));
                    break;
                case Kind.Word:
                    it.Message = Loc.T("state.withWord"); OfficeEngine.WordConvert(it.Path, t, tmp, ct); break;
                case Kind.Slides:
                    it.Message = Loc.T("state.withPowerPoint"); OfficeEngine.PowerPointConvert(it.Path, t, tmp, ct); break;
                case Kind.Sheet:
                    if (t.Id == "json" && it.Ext == "csv") DataEngine.CsvToJson(it.Path, tmp);
                    else
                    {
                        it.Message = Loc.T("state.withExcel");
                        var outs = OfficeEngine.ExcelConvert(it.Path, t, tmp, ct);
                        if (outs.Count > 1 || outs.Count == 1 && outs[0] != tmp)
                        {
                            // multi-sheet: each sheet is a separate file, already named like "name - Sheet1.csv" (with the temp prefix) → fix up
                            extra = outs.Select(o => FixTempName(o, outPath, tmp)).ToList();
                        }
                    }
                    break;
                case Kind.Text:
                    if (it.Ext == "json" && t.Id == "csv") DataEngine.JsonToCsv(it.Path, tmp);
                    else if (it.Ext == "json" && t.Id == "xlsx")
                    {
                        var csv = Temp.File("csv");
                        try { DataEngine.JsonToCsv(it.Path, csv); OfficeEngine.ExcelConvert(csv, t, tmp, ct); }
                        finally { Temp.Delete(csv); }
                    }
                    else if (it.Ext == "json" && t.Id == "txt") File.Copy(it.Path, tmp, true);
                    else
                    {
                        it.Message = Loc.T("state.withWord");
                        // plain-text files (.txt .md .log .json…) are opened from a UTF-8 copy so Word does not ask about encoding
                        string src = it.Path;
                        string tmpIn = null;
                        if (it.Ext is not ("html" or "htm" or "xml"))
                        {
                            tmpIn = Temp.File("txt");
                            File.WriteAllText(tmpIn, DataEngine.ReadText(it.Path), new System.Text.UTF8Encoding(true));
                            src = tmpIn;
                        }
                        try { OfficeEngine.WordConvert(src, t, tmp, ct); }
                        finally { if (tmpIn != null) Temp.Delete(tmpIn); }
                    }
                    break;
                default: throw new UserError(Loc.T("err.unsupportedType"));
            }
            ct.ThrowIfCancellationRequested();
            if (extra != null)
            {
                it.Outputs.AddRange(extra);
                it.OutSize = extra.Sum(f => File.Exists(f) ? new FileInfo(f).Length : 0);
                Temp.Delete(tmp);
                Release(outPath);
                return;
            }
            if (!File.Exists(tmp) || new FileInfo(tmp).Length == 0) throw new UserError(Loc.T("err.noOutput"));
            if (File.Exists(outPath)) File.Delete(outPath);   // can only happen when "overwrite" is enabled
            File.Move(tmp, outPath);
            it.Outputs.Add(outPath);
            it.OutSize = new FileInfo(outPath).Length;
            if (S.KeepDates) CopyDates(it.Path, outPath);
        }
        catch
        {
            if (outPath != null)
            {
                Temp.Delete(outPath + WritingMark + t.Ext);
                Release(outPath);
            }
            if (it.OutputFolder != null && Directory.Exists(it.OutputFolder) && !Directory.EnumerateFileSystemEntries(it.OutputFolder).Any())
                Temp.Delete(it.OutputFolder);
            throw;
        }
        finally { if (outPath != null) Release(outPath); }
    }

    static string FixTempName(string produced, string outPath, string tmp)
    {
        // With multiple sheets, ExcelConvert produces "<tmp name> - Sheet.csv" → "<name> - Sheet.csv"
        var tmpBase = Path.GetFileNameWithoutExtension(tmp);
        var name = Path.GetFileName(produced);
        if (!name.StartsWith(tmpBase)) return produced;
        var real = Path.GetFileNameWithoutExtension(outPath) + name[tmpBase.Length..];
        var dest = Path.Combine(Path.GetDirectoryName(produced), real);
        for (int i = 1; File.Exists(dest); i++) dest = Path.Combine(Path.GetDirectoryName(produced), Path.GetFileNameWithoutExtension(real) + $" ({i})" + Path.GetExtension(real));
        File.Move(produced, dest);
        return dest;
    }

    static void CopyDates(string src, string dst)
    {
        try
        {
            File.SetCreationTime(dst, File.GetCreationTime(src));
            File.SetLastWriteTime(dst, File.GetLastWriteTime(src));
        }
        catch { }
    }

    List<string> Frames(Item it, Target t, string folder, Action<double> prog, CancellationToken ct)
    {
        var pattern = Path.Combine(folder, it.Base + "_%05d." + t.Ext);
        MediaEngine.Convert(it, t, pattern, prog, ct);
        return Directory.GetFiles(folder).OrderBy(f => f).ToList();
    }

    List<string> Pages(Item it, Target t, string folder, Action<double> prog, CancellationToken ct)
    {
        bool jpg = t.Id == "pages-jpg";
        if (it.Kind == Kind.Pdf) return PdfEngine.Render(it.Path, folder, it.Base, jpg, it.Opt, prog, ct);
        // presentation / document: to PDF first, then pages
        var pdf = Temp.File("pdf");
        try
        {
            it.Message = Loc.T("state.withOffice");
            if (it.Kind == Kind.Slides) OfficeEngine.PowerPointConvert(it.Path, Formats.Pdf, pdf, ct);
            else OfficeEngine.WordConvert(it.Path, Formats.Pdf, pdf, ct);
            it.Message = null;
            return PdfEngine.Render(pdf, folder, it.Base, jpg, it.Opt, prog, ct);
        }
        finally { Temp.Delete(pdf); }
    }

    // ---------------- merging ----------------
    public string Merge(List<Item> items, CancellationToken ct, Action<double> prog)
    {
        var first = items[0];
        var t = first.Target;
        var dir = OutDir(first.Path);
        if (items.Any(i => NeedsFfmpeg(i, t))) Ff.Require(ct, m => { foreach (var i in items) i.Message = m ?? Loc.T("state.merging"); });
        var outPath = Unique(dir, Loc.F("name.mergedPattern", first.Base), t.Ext, first.Path);
        var tmp = outPath + WritingMark + t.Ext;
        var temps = new List<string>();
        try
        {
            switch (first.Kind)
            {
                case Kind.Image when t.Id == "pdf":
                    {
                        using var doc = new PdfSharp.Pdf.PdfDocument();
                        for (int i = 0; i < items.Count; i++)
                        {
                            ct.ThrowIfCancellationRequested();
                            using var b = ImageEngine.Apply(ImageEngine.Load(items[i].Path, ct), items[i].Opt);
                            PdfEngine.AddImagePage(doc, b, items[i].Opt);
                            prog((i + 1.0) / items.Count * 0.95);
                        }
                        doc.Save(tmp);
                        break;
                    }
                case Kind.Image:   // slayt videosu, hareketli GIF / WEBP
                    {
                        int maxW = 0, maxH = 0;
                        for (int i = 0; i < items.Count; i++)
                        {
                            var (p, w, h) = ImageEngine.ToTempPng(items[i], ct);
                            temps.Add(p); maxW = Math.Max(maxW, w); maxH = Math.Max(maxH, h);
                            prog((i + 1.0) / items.Count * 0.3);
                        }
                        // frame: video fits 1920x1080 (or the largest image); GIF is smaller
                        int capW = t.Id == "slideshow" ? 1920 : new[] { 480, 640, 800, 1024 }[first.Opt.Quality];
                        int capH = t.Id == "slideshow" ? 1080 : capW;
                        var (W, H) = Fit(maxW, maxH, capW, capH);
                        if (t.Id == "slideshow") { W = Math.Max(W, 2) / 2 * 2; H = Math.Max(H, 2) / 2 * 2; }
                        MediaEngine.Slideshow(temps, first.Opt, t, tmp, W, H, v => prog(0.3 + v * 0.7), ct);
                        break;
                    }
                case Kind.Pdf:
                    PdfEngine.Merge(items.Select(i => i.Path), tmp, prog, ct); break;
                default:
                    MediaEngine.Merge(items, t, tmp, prog, ct); break;
            }
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(tmp)) throw new UserError(Loc.T("err.noOutput"));
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tmp, outPath);
            return outPath;
        }
        catch { Temp.Delete(tmp); throw; }
        finally
        {
            foreach (var p in temps) Temp.Delete(p);
            Release(outPath);
        }
    }

    static (int, int) Fit(int w, int h, int capW, int capH)
    {
        if (w <= 0 || h <= 0) return (capW, capH);
        double k = Math.Min(1, Math.Min((double)capW / w, (double)capH / h));
        return ((int)(w * k), (int)(h * k));
    }

    // ---------------- queue ----------------
    /// <summary>
    /// Separate concurrency limits for heavy (video) and light (image/audio/document) jobs.
    /// Based on CPU count and currently free RAM: large images and video encoders can hold hundreds of MB,
    /// and 12 light jobs running at once used to reach 2 GB.
    /// </summary>
    public (int heavy, int light) Slots() => Slots(Environment.ProcessorCount, FreeRamMb(), Ff.Nvenc && S.UseGpu, S.Parallel);

    /// <summary>
    /// Estimated RAM per video job (MB; in a separate ffmpeg process): H.265 1080p ~1.2 GB on CPU, ~0.9 GB on GPU (measured).
    /// Light jobs are additionally limited by image size through <see cref="MemoryGate"/>.
    /// </summary>
    public const int HeavyCpuMb = 1200, HeavyGpuMb = 900, LightMb = 150, MaxLight = 6, MaxHeavy = 3;

    public static (int heavy, int light) Slots(int cores, long freeMb, bool gpu, int userParallel)
    {
        // use half of the free RAM; at least 1 job always runs
        long budget = Math.Max(0, freeMb / 2);
        int heavyMb = gpu ? HeavyGpuMb : HeavyCpuMb;
        // x264/x265 already use all cores: at most 2 videos on CPU, 3 on GPU
        int heavyCpu = gpu ? MaxHeavy : Math.Clamp(cores / 12, 1, 2);
        int lightCpu = Math.Clamp(cores / 2, 1, MaxLight);
        int heavy = (int)Math.Clamp(Math.Min(heavyCpu, budget / heavyMb), 1, MaxHeavy);
        int light = (int)Math.Clamp(Math.Min(lightCpu, (budget - heavy * heavyMb) / LightMb), 1, MaxLight);
        if (userParallel > 0) return (Math.Min(userParallel, Math.Max(heavy, 1)), userParallel);
        return (heavy, light);
    }

    /// <summary>Memory usable in-process (image/PDF) at once: a quarter of the free RAM, 256 MB–1 GB.</summary>
    public static long LightBudgetMb(long freeMb) => Math.Clamp(freeMb / 4, 256, 1024);

    /// <summary>Estimated in-process memory for a light job (MB): decoded image + editing + encoding.</summary>
    public static long EstimateMb(Item it)
    {
        const long baseMb = 40;
        if (it.Kind is Kind.Image or Kind.Anim && it.Info is { Width: > 0, Height: > 0 } i)
            return baseMb + (long)i.Width * i.Height * 4 * 5 / 2 / 1048576;              // ~2.5 copies of RGBA
        if (it.Kind == Kind.Image) return baseMb + 120;                                    // size unknown (e.g. SVG/HEIC)
        if (it.Target?.Id is "pages-png" or "pages-jpg")
        {
            long side = (long)(11.7 * Math.Max(96, it.Opt.Dpi)), area = side * side * 7 / 10;
            return baseMb + area * 4 * 3 / 1048576;
        }
        return baseMb;
    }

    /// <summary>Available physical memory (MB).</summary>
    public static long FreeRamMb()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? (long)(m.ullAvailPhys / 1048576) : 2048;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    public static bool IsHeavy(Item it) => it.Kind is Kind.Video || it.Kind == Kind.Anim && it.Target?.Group == Group.Video
                                           || it.Target?.Id is "avif" or "audio-video";

    public static void OpenFolder(string path)
    {
        try
        {
            if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (Directory.Exists(path)) Process.Start("explorer.exe", $"\"{path}\"");
        }
        catch { }
    }

    public static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
    }
}
