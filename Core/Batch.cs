using System.Diagnostics;

namespace Alchemy;

/// <summary>The file list's logic without any screen: what is added, which target it gets, how a batch runs. Used by every window on both systems.</summary>
public static class Batch
{
    // ================= adding files =================
    /// <summary>Goes through files and folders (with their subfolders). Files in <paramref name="known"/> are left out; unsupported ones are only counted.</summary>
    public static (List<(string path, long size, Kind kind)> found, int skipped) Scan(IEnumerable<string> input, HashSet<string> known)
    {
        var skipped = new List<string>(); var lists = new List<string>();
        var res = new List<(string path, long size, Kind kind)>();
        var opened = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Consider(string f)
        {
            // skip half-written outputs; ".simya-yaziliyor." is the marker the old Simya build used
            if (f.Contains(Runner.WritingMark) || f.Contains(".simya-yaziliyor.")) return;
            var k = Formats.KindOf(f);
            if (k == Kind.Unknown) { skipped.Add(f); return; }
            if (Playlist.Is(f))
            {
                // a list of separate videos or songs stands for them, like a folder; everything else is one video, and if it can't be one, its row tells why
                if (!opened.Add(Path.GetFullPath(f))) return;
                var files = Playlist.Separate(f);
                if (files.Count > 0) { foreach (var x in files) Consider(x); return; }
                lists.Add(f);
            }
#if MAC
            // no Office on a Mac: document types without any target are not offered at all
            if (Formats.TargetsFor(k, Path.GetExtension(f), false).Count == 0) { skipped.Add(f); return; }
#else
            if (k is Kind.Word or Kind.Slides && !OfficeEngine.Any) { skipped.Add(f); return; }
#endif
            if (known.Contains(f)) return;
            long size = 0;
            try { size = Playlist.Is(f) ? Playlist.Size(f) : new FileInfo(f).Length; } catch { }
            res.Add((f, size, k));
            known.Add(f);
        }
        foreach (var p in input)
        {
            try
            {
                if (Directory.Exists(p))
                {
#if MAC
                    if (IsPackage(p)) { skipped.Add(p); continue; }
#endif
                    foreach (var f in FilesIn(p).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) Consider(f);
                }
                else if (File.Exists(p)) Consider(p);
            }
            catch { }
        }
        if (lists.Count > 0)
        {
            // the parts of a stream come with its list, they are not files of their own
            var parts = lists.SelectMany(Playlist.Files).ToHashSet(StringComparer.OrdinalIgnoreCase);
            res.RemoveAll(r => parts.Contains(Path.GetFullPath(r.path)));
            skipped.RemoveAll(f => parts.Contains(Path.GetFullPath(f)));
        }
        return (res, skipped.Count);
    }

#if MAC
    /// <summary>Folders that Finder shows as one file (apps, photo libraries, projects): never looked into.</summary>
    static readonly HashSet<string> Packages = new(StringComparer.OrdinalIgnoreCase)
    {
        ".app", ".bundle", ".framework", ".plugin", ".photoslibrary", ".photolibrary", ".aplibrary", ".musiclibrary", ".tvlibrary", ".imovielibrary", ".theater",
        ".fcpbundle", ".band", ".logicx", ".pages", ".numbers", ".key", ".rtfd", ".xcodeproj", ".pkg", ".mpkg", ".sparsebundle", ".lrdata", ".lrlibrary", ".cocatalog",
    };
    public static bool IsPackage(string dir) => Packages.Contains(Path.GetExtension(dir.TrimEnd('/', '\\')));

    static IEnumerable<string> FilesIn(string dir)
    {
        // links are not followed: they may point outside the folder or back into it
        var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        foreach (var f in Directory.EnumerateFiles(dir, "*", opt)) yield return f;
        foreach (var d in Directory.EnumerateDirectories(dir, "*", opt))
            if (!IsPackage(d)) foreach (var f in FilesIn(d)) yield return f;
    }
#else
    static IEnumerable<string> FilesIn(string dir) => Directory.EnumerateFiles(dir, "*",
        new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System });
#endif

    public static Item NewItem(string path, long size, Kind kind, Settings s)
    {
        var it = new Item { Path = path, Size = size, Kind = kind, Opt = s.Last.Clone() };
        it.Opt.TrimStart = 0; it.Opt.TrimEnd = 0;   // trimming is per file, not remembered
        it.Target = DefaultTarget(it, s);
        return it;
    }

    public static Target DefaultTarget(Item it, Settings s)
    {
        var list = Formats.TargetsFor(it.Kind, it.Ext, OfficeEngine.Any);
        if (s.LastTarget.TryGetValue(GroupKey(it), out var id) && list.FirstOrDefault(t => t.Id == id) is Target last) return last;
        // first suggestion: video → MP4 (shrinks if already MP4), others: the first target that does not convert to the same format
        if (it.Kind == Kind.Video) return Formats.Mp4;
        return list.FirstOrDefault(t => t.Ext != it.Ext && !t.Folder) ?? list.FirstOrDefault();
    }

    /// <summary>Files sharing the same target list get the same key.</summary>
    public static string GroupKey(Item it) => it.Kind switch
    {
        Kind.Text => it.Ext == "json" ? "Text-json" : "Text",
        Kind.Sheet => it.Ext == "csv" ? "Sheet-csv" : "Sheet",
        _ => it.Kind.ToString()
    };

    /// <summary>Duration / resolution of the items (call on a background thread). <paramref name="ui"/> runs an action on the UI thread and waits for it.
    /// <paramref name="retarget"/>: an item that turns out to be of another kind also gets the target that fits it.</summary>
    public static void LoadInfo(IEnumerable<Item> items, Settings s, Action<Action> ui, bool retarget = true)
    {
        void Fix(Item it, Kind kind) { it.Kind = kind; if (retarget) it.Target = DefaultTarget(it, s); }
        Parallel.ForEach(items.Where(i => i.Kind is Kind.Video or Kind.Audio or Kind.Anim or Kind.Image),
            new ParallelOptions { MaxDegreeOfParallelism = 4 }, it =>
            {
                try
                {
#if MAC
                    if (MacNative.IsCloudOnly(it.Path)) return;   // reading it would download it from iCloud
#endif
                    if (it.Kind == Kind.Image)
                    {
                        using var codec = SkiaSharp.SKCodec.Create(it.Path);
                        if (codec != null)
                        {
                            bool swap = codec.EncodedOrigin is SkiaSharp.SKEncodedOrigin.LeftTop or SkiaSharp.SKEncodedOrigin.RightTop
                                        or SkiaSharp.SKEncodedOrigin.RightBottom or SkiaSharp.SKEncodedOrigin.LeftBottom;
                            it.Info = new MediaInfo { HasVideo = true, Width = swap ? codec.Info.Height : codec.Info.Width, Height = swap ? codec.Info.Width : codec.Info.Height };
                        }
                        return;
                    }
                    var info = Ff.Info(it.Path);
                    if (info == null) return;
                    // treat a single-frame GIF like an image
                    if (it.Kind == Kind.Anim && info.Frames == 1) ui(() => Fix(it, Kind.Image));
                    // a video mistaken for an audio file (e.g. .mp4 with audio only) or vice versa
                    if (it.Kind == Kind.Video && !info.HasVideo && info.HasAudio) ui(() => Fix(it, Kind.Audio));
                    it.Info = info;
                }
                catch (Exception e) { Ff.Log("info: " + it.Path + " " + e.Message); }
            });
    }

    // ================= conversion =================
    /// <summary>Will these files be merged into one?</summary>
    public static bool MergeActive(List<Item> run, bool mergeOn) =>
        run.Count >= 2 && run.All(i => i.Target != null && i.Target.Id == run[0].Target?.Id && GroupKey(i) == GroupKey(run[0]))
        && Formats.CanMerge(run[0].Kind, run[0].Target) && (mergeOn || Formats.MergeOnly(run[0].Target));

    /// <summary>Converts every item, several at once (limits: <see cref="Runner.Slots()"/>). Never throws; the result is on the items.</summary>
    public static async Task RunAll(Runner runner, List<Item> run, CancellationToken ct)
    {
        var (heavy, light) = runner.Slots();
        var semH = new SemaphoreSlim(heavy);
        var semL = new SemaphoreSlim(light);
        long budget = Runner.LightBudgetMb(Runner.FreeRamMb());
        var mem = new MemoryGate(budget);
        Ff.Log($"batch: {run.Count} files, concurrently {heavy} video / {light} other, memory budget {budget} MB");
        await Task.WhenAll(run.Select(async it =>
        {
            bool isHeavy = Runner.IsHeavy(it);
            var sem = isHeavy ? semH : semL;
            try { await sem.WaitAsync(ct); }
            catch (OperationCanceledException) { it.State = State.Cancelled; return; }
            IDisposable lease = null;
            try
            {
                if (!isHeavy) lease = await mem.EnterAsync(Runner.EstimateMb(it), ct);
                it.State = State.Running; it.Started = DateTime.Now;
                await Task.Run(() => runner.Run(it, ct));
                it.Progress = 1; it.Message = null; it.State = State.Done;
            }
            catch (OperationCanceledException) { it.State = State.Cancelled; }
            catch (Exception e) when (e is not UserError && ct.IsCancellationRequested) { it.State = State.Cancelled; }
            catch (Exception e) { it.Message = Why(e, it.Path); it.State = State.Error; }
            finally { lease?.Dispose(); sem.Release(); }
        }).ToList());
    }

    public static async Task RunMerge(Runner runner, List<Item> run, CancellationToken ct)
    {
        foreach (var it in run) { it.State = State.Running; it.Message = Loc.T("state.merging"); }
        try
        {
            var outPath = await Task.Run(() => runner.Merge(run, ct, v => { foreach (var it in run) it.Progress = v; }));
            var size = new FileInfo(outPath).Length;
            foreach (var it in run) { it.Outputs.Add(outPath); it.Message = null; it.Progress = 1; it.State = State.Done; }
            run[0].OutSize = size;
            for (int i = 1; i < run.Count; i++) { run[i].Message = Loc.T("state.merged"); }
        }
        catch (Exception e)
        {
            bool c = ct.IsCancellationRequested || e is OperationCanceledException;
            if (!c && e is UserError) Ff.Log("merge: " + e.Message);
            var why = c ? null : Why(e, "merge");
            foreach (var it in run) { it.Message = why; it.State = c ? State.Cancelled : State.Error; }
        }
    }

    /// <summary>The text shown on the row for an error; unexpected ones also go to the log.</summary>
    static string Why(Exception e, string what)
    {
        if (e is UserError) return e.Message;
        Ff.Log("ERROR " + what + ": " + e);
        if (e is UnauthorizedAccessException) return Loc.T("ff.err.permission");
        return e.Message.Length > 120 ? e.Message[..120] + "…" : e.Message;
    }

    static bool Over(Item i) => i.State is State.Done or State.Error or State.Cancelled;
    /// <summary>0..1 over the whole batch and the number of finished files.</summary>
    public static (double part, int done) Progress(List<Item> run) => run.Count == 0 ? (0, 0) : (run.Average(i => Over(i) ? 1 : i.Progress), run.Count(Over));

    /// <summary>"  ·  ~0:12 left" once there is enough to go by, otherwise "".</summary>
    public static string Eta(double part, double seconds) => part > 0.03 && seconds > 3 ? "  ·  " + Loc.F("status.eta", Fmt.Time(seconds / part - seconds)) : "";

    /// <summary>What a finished batch says in the status bar and the toast.</summary>
    public sealed record Summary(int Ok, int Failed, List<string> Outputs, string Status, string Toast);

    public static Summary Summarize(List<Item> run, bool cancelled, double seconds)
    {
        int ok = run.Count(i => i.IsDone), bad = run.Count(i => i.State == State.Error);
        var files = run.Where(i => i.IsDone && i.OutputFolder == null).ToList();
        long before = files.Sum(i => i.Size), after = files.Sum(i => i.OutSize);
        string saved = before > after * 1.05 && after > 0 ? "  ·  " + Loc.F("status.saved", Fmt.Bytes(before - after)) : "";
        string status = cancelled ? Loc.F("status.stopped", ok) :
            (bad > 0 ? Loc.F("status.doneWithErrors", ok, bad) : Loc.F("status.done", ok)) + $"  ·  {Fmt.Time(seconds)}" + saved;
        string toast = (bad > 0 ? Loc.F("toast.doneErrors", ok, bad) : ok == 1 ? Loc.T("toast.doneOne") : Loc.F("toast.doneMany", ok)) + saved;
        return new Summary(ok, bad, Outputs(run), status, toast);
    }

    /// <summary>Files and folders produced by the finished items, each once.</summary>
    public static List<string> Outputs(IEnumerable<Item> run) =>
        run.Where(i => i.IsDone).SelectMany(i => i.OutputFolder != null ? (IEnumerable<string>)[i.OutputFolder] : i.Outputs).Distinct().ToList();

    /// <summary>"3 video, 2 image" for the panel and the small window.</summary>
    public static string KindSummary(IEnumerable<Item> items) =>
        string.Join(", ", items.GroupBy(i => Loc.Lower(Formats.KindName(i.Kind))).Select(g => $"{g.Count()} {g.Key}"));

    /// <summary>Targets common to all files (small window; no merge-only ones).</summary>
    public static List<Target> Common(IEnumerable<Item> items)
    {
        List<Target> res = null;
        foreach (var g in items.GroupBy(GroupKey))
        {
            var f = g.First();
            var l = Formats.TargetsFor(f.Kind, f.Ext, OfficeEngine.Any, 1).Where(t => !Formats.MergeOnly(t)).ToList();
            res = res == null ? l : res.Where(t => l.Contains(t)).ToList();
        }
        return res ?? [];
    }

    /// <summary>The small window shows these first; the rest is behind "All formats".</summary>
    public static readonly HashSet<string> Popular = ["mp4", "mp4-hevc", "gif", "mp3", "m4a", "wav", "flac", "thumb", "audio-video", "png", "jpg", "webp", "pdf", "ico"];

    /// <summary>Saves an image from the clipboard as a PNG in the temp folder. These often report transparency wrongly, so it is made opaque.</summary>
    public static string SaveClipboard(SkiaSharp.SKBitmap sk)
    {
        var dir = Path.Combine(AppPaths.TempRoot, "clipboard");
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, Loc.F("name.clipboard", DateTime.Now) + ".png");
        using var flat = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(sk.Width, sk.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque));
        using (var c = new SkiaSharp.SKCanvas(flat)) { c.Clear(SkiaSharp.SKColors.White); c.DrawBitmap(sk, 0, 0); }
        ImageEngine.Write(flat, SkiaSharp.SKEncodedImageFormat.Png, 100, p);
        return p;
    }
}
