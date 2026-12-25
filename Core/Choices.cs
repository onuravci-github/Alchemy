namespace Alchemy;

/// <summary>Which options the panel shows for the files and targets in it (the same rules on both systems).</summary>
public sealed class OptionPlan
{
    public bool Quality, VideoOut, EncVideo, Timed, AudioOut, VideoAudio, ImageOut, Frames, Pages, ImagePdf, Slides;
    public bool Any => Quality || VideoOut || Timed || AudioOut || ImageOut || Frames || Pages;

    static bool Encoded(Target t) => t.Id is "mp4" or "mp4-hevc" or "mkv" or "mov" or "webm" or "avi" or "wmv" or "ts" or "m3u8";

    public static OptionPlan For(List<Item> scope)
    {
        var ts = scope.Where(i => i.Target != null).Select(i => (i.Kind, t: i.Target)).ToList();
        bool Has(Func<Kind, Target, bool> f) => ts.Any(x => f(x.Kind, x.t));
        return new OptionPlan
        {
            Quality = Has((k, t) => t.UsesQuality && !(t.Id is "thumb")),
            VideoOut = Has((k, t) => t.Group == Group.Video && k is Kind.Video or Kind.Anim or Kind.Audio && t.Id != "audio-video"),
            EncVideo = Has((k, t) => k is Kind.Video or Kind.Anim && Encoded(t)),
            Timed = Has((k, t) => k is Kind.Video or Kind.Audio or Kind.Anim && (t.Group is Group.Video or Group.Audio || t.Id.StartsWith("frames"))),
            AudioOut = Has((k, t) => t.Group == Group.Audio || t.Id == "audio-video"),
            VideoAudio = Has((k, t) => k == Kind.Video && Encoded(t)),
            ImageOut = Has((k, t) => k is Kind.Image or Kind.Anim && t.Group is Group.Image or Group.Document || t.Id is "pages-png" or "pages-jpg" || k == Kind.Image && t.Group == Group.Video),
            Frames = Has((k, t) => t.Id.StartsWith("frames")),
            Pages = Has((k, t) => t.Id is "pages-png" or "pages-jpg"),
            ImagePdf = Has((k, t) => k == Kind.Image && t.Id == "pdf"),
            Slides = Has((k, t) => k == Kind.Image && t.Id is "slideshow" or "webp-anim" or "gif-still") && scope.Count > 1,
        };
    }
}

/// <summary>The lists behind the drop-downs of the panel and the edit window: (text, value).</summary>
public static class Choices
{
    public static (string, int)[] Heights => [(Loc.T("opt.original"), 0), ("4K · 2160p", 2160), ("1440p", 1440), ("1080p", 1080), ("720p", 720), ("480p", 480), ("360p", 360)];
    public static (string, int)[] Fps => [(Loc.T("opt.original"), 0), ("60 fps", 60), ("30 fps", 30), ("25 fps", 25), ("24 fps", 24), ("15 fps", 15), ("10 fps", 10)];
    public static (string, double)[] SizeLimits => [(Loc.T("opt.off"), 0), ("8 MB · Discord", 8), ("10 MB", 10), ("16 MB · WhatsApp", 16), ("25 MB · " + Loc.T("opt.email"), 25), ("50 MB", 50), ("100 MB", 100), ("500 MB", 500)];
    public static (string, double)[] Speeds => [("0.25×", 0.25), ("0.5×", 0.5), ("0.75×", 0.75), (Loc.T("opt.normal"), 1), ("1.25×", 1.25), ("1.5×", 1.5), ("2×", 2), ("4×", 4)];
    public static (string, string)[] ImageSizes => [(Loc.T("opt.original"), ""), (Fmt.Pct(0.75), "75%"), (Fmt.Pct(0.5), "50%"), (Fmt.Pct(0.25), "25%"),
        .. new[] { 3840, 2560, 1920, 1280, 1024, 800, 512, 256 }.Select(n => (Loc.F("opt.longEdge", n), n.ToString()))];
    public static (string, double)[] SlideSeconds => new[] { 0.5, 1, 2, 3, 5, 8 }.Select(v => (Loc.F("opt.sec", v), v)).ToArray();
    public static (string, double)[] FrameRates => [(Loc.T("opt.everyFrame"), 0), (Loc.F("opt.perSec", 10), 10), (Loc.F("opt.perSec", 5), 5), (Loc.F("opt.perSec", 2), 2), (Loc.F("opt.perSec", 1), 1),
        (Loc.F("opt.everyNSec", 2), 0.5), (Loc.F("opt.everyNSec", 5), 0.2), (Loc.F("opt.everyNSec", 10), 0.1)];
    public static (string, int)[] Dpis => [(Loc.T("opt.dpi96"), 96), (Loc.T("opt.dpi150"), 150), (Loc.T("opt.dpi200"), 200), (Loc.T("opt.dpi300"), 300), (Loc.T("opt.dpi600"), 600)];

    // edit window
    public static (string, object)[] Fades => new double[] { 0, 0.5, 1, 2, 3, 5 }.Select(f => (f == 0 ? Loc.T("opt.off") : Loc.F("opt.sec", f), (object)f)).ToArray();
    public static (string, object)[] GifColors => new[] { 0, 256, 128, 64, 32 }.Select(c => (c == 0 ? Loc.T("edit.auto") : Loc.F("edit.colors", c), (object)c)).ToArray();
    public static (string, object)[] GifFps => new[] { 0, 30, 25, 20, 15, 12, 10, 8, 5 }.Select(c => (c == 0 ? Loc.T("edit.auto") : c + " fps", (object)c)).ToArray();
    public static (string, object)[] GifWidths => new[] { 0, 1280, 960, 800, 640, 480, 400, 320, 240 }.Select(c => (c == 0 ? Loc.T("edit.auto") : c + " px", (object)c)).ToArray();

    /// <summary>"Unchanged" or "+6 dB  (200%)".</summary>
    public static string Volume(double db) => db == 0 ? Loc.T("edit.volume.same")
        : (db > 0 ? "+" : "−") + Math.Abs(db).ToString("0.#", Loc.Culture) + " dB  (" + Fmt.Pct(Edit.DbToPct(db) / 100) + ")";
}
