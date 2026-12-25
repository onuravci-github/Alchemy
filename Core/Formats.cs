namespace Alchemy;

/// <summary>Kind of the input file.</summary>
public enum Kind { Video, Audio, Image, Anim, Pdf, Word, Sheet, Slides, Text, Subtitle, Unknown }

/// <summary>Target group (sections of the format tiles).</summary>
public enum Group { Video, Audio, Image, Document, Other }

/// <summary>A target format: file extension + how it is produced.</summary>
public sealed class Target
{
    public string Id { get; init; }          // unique key, e.g. "mp4", "mp4-hevc", "frames-png"
    public string Ext { get; init; }         // output extension
    public string RawTitle { get; init; }    // display name if missing from the language file
    /// <summary>Short name shown on the tile (language file: target.&lt;id&gt;).</summary>
    public string Title => Loc.Has("target." + Id) ? Loc.T("target." + Id) : RawTitle;
    /// <summary>Hint (language file: target.&lt;id&gt;.hint).</summary>
    public string Hint => Loc.T("target." + Id + ".hint");
    public Group Group { get; init; }
    /// <summary>Output is a folder rather than a single file (frames, PDF pages…).</summary>
    public bool Folder { get; init; }
    public bool UsesQuality { get; init; } = true;

    public override string ToString() => Title;
}

public static class Formats
{
    static readonly Dictionary<string, Kind> ByExt = new(StringComparer.OrdinalIgnoreCase);

    static Formats()
    {
        void Add(Kind k, string list) { foreach (var e in list.Split(' ')) ByExt[e] = k; }
        Add(Kind.Video, "mp4 m4v mkv mov avi webm wmv flv mpg mpeg mpe m2v ts mts m2ts 3gp 3g2 ogv vob asf divx f4v rm rmvb m3u8");
        Add(Kind.Audio, "mp3 wav flac ogg oga opus m4a aac wma aiff aif aifc ac3 eac3 amr ape wv mka mp2 m4r caf dts au mid midi");
        Add(Kind.Image, "png jpg jpeg jfif jpe webp bmp dib tif tiff ico cur avif heic heif jxl tga psd dds exr hdr jp2 j2k pcx ppm pgm pbm qoi svg");
        Add(Kind.Anim, "gif apng");
        Add(Kind.Pdf, "pdf");
        Add(Kind.Word, "doc docx docm rtf odt dot dotx wpd");
        Add(Kind.Sheet, "xls xlsx xlsm xlsb ods csv");
        Add(Kind.Slides, "ppt pptx pptm pps ppsx odp");
        Add(Kind.Text, "txt md markdown log json xml html htm");
        Add(Kind.Subtitle, "srt vtt ass ssa sub");
    }

    public static Kind KindOf(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.');
        return ByExt.TryGetValue(ext, out var k) ? k : Kind.Unknown;
    }

    public static string KindName(Kind k) => k == Kind.Unknown ? "?" : Loc.T("kind." + k.ToString().ToLowerInvariant());

    public static string GroupName(Group g) => Loc.T("group." + g.ToString().ToLowerInvariant());

    // ---------- targets ----------
    static Target T(string id, string ext, string title, Group g, string hint, bool folder = false, bool q = true) =>
        new() { Id = id, Ext = ext, RawTitle = title, Group = g, Folder = folder, UsesQuality = q };   // hint: moved to the language file (target.<id>.hint)

    public static readonly Target
        Mp4 = T("mp4", "mp4", "MP4", Group.Video, "Video that plays everywhere (H.264)."),
        Mp4Hevc = T("mp4-hevc", "mp4", "MP4 · H.265", Group.Video, "Half the size at the same quality (HEVC)."),
        Mkv = T("mkv", "mkv", "MKV", Group.Video, "Video for desktop players."),
        Mov = T("mov", "mov", "MOV", Group.Video, "Apple / iPhone video."),
        Webm = T("webm", "webm", "WEBM", Group.Video, "Video for the web (VP9)."),
        Avi = T("avi", "avi", "AVI", Group.Video, "Video for old devices."),
        Wmv = T("wmv", "wmv", "WMV", Group.Video, "Old Windows video."),
        Ts = T("ts", "ts", "TS", Group.Video, "Broadcast video (MPEG-TS)."),
        Hls = T("m3u8", "m3u8", "M3U8", Group.Video, "Streaming video: a list and its parts (HLS).", folder: true),
        Gif = T("gif", "gif", "GIF", Group.Video, "Looping animated image."),
        WebpAnim = T("webp-anim", "webp", "WEBP · animated", Group.Video, "Animated image much smaller than GIF."),
        Slideshow = T("slideshow", "mp4", "MP4 · slideshow", Group.Video, "Makes a video from images."),
        AudioVideo = T("audio-video", "mp4", "MP4 · waveform", Group.Video, "Turns audio into a video with a waveform."),

        Mp3 = T("mp3", "mp3", "MP3", Group.Audio, "Audio that plays everywhere."),
        Wav = T("wav", "wav", "WAV", Group.Audio, "Uncompressed audio.", q: false),
        Flac = T("flac", "flac", "FLAC", Group.Audio, "Lossless audio, smaller than WAV.", q: false),
        M4a = T("m4a", "m4a", "M4A", Group.Audio, "Small, good-quality audio (AAC)."),
        Ogg = T("ogg", "ogg", "OGG", Group.Audio, "Audio for games (Vorbis)."),
        Opus = T("opus", "opus", "OPUS", Group.Audio, "Very small audio."),
        Aac = T("aac", "aac", "AAC", Group.Audio, "Plain AAC audio."),
        Wma = T("wma", "wma", "WMA", Group.Audio, "Windows Media audio."),
        Aiff = T("aiff", "aiff", "AIFF", Group.Audio, "Apple uncompressed audio.", q: false),
        M4r = T("m4r", "m4r", "M4R · ringtone", Group.Audio, "iPhone ringtone (first 40 s)."),

        Png = T("png", "png", "PNG", Group.Image, "Lossless image, keeps transparency.", q: false),
        Jpg = T("jpg", "jpg", "JPG", Group.Image, "Most common image, small size."),
        Webp = T("webp", "webp", "WEBP", Group.Image, "Modern, very small image."),
        Avif = T("avif", "avif", "AVIF", Group.Image, "Newest generation, smallest image."),
        Jxl = T("jxl", "jxl", "JPEG XL", Group.Image, "Next-generation quality image."),
        Bmp = T("bmp", "bmp", "BMP", Group.Image, "Uncompressed Windows image.", q: false),
        Tiff = T("tiff", "tiff", "TIFF", Group.Image, "For print and scanning.", q: false),
        GifStill = T("gif-still", "gif", "GIF", Group.Image, "Makes a GIF (animated if there are several images).", q: false),
        Ico = T("ico", "ico", "ICO", Group.Image, "Windows icon (16–256 px).", q: false),
        FramesPng = T("frames-png", "png", "Frames · PNG", Group.Image, "Extracts video frames as images.", folder: true, q: false),
        FramesJpg = T("frames-jpg", "jpg", "Frames · JPG", Group.Image, "Extracts video frames as JPG.", folder: true),
        Thumb = T("thumb", "jpg", "Cover image", Group.Image, "A single frame from the middle of the video."),
        PagesPng = T("pages-png", "png", "Pages · PNG", Group.Image, "Each page as a separate image.", folder: true, q: false),
        PagesJpg = T("pages-jpg", "jpg", "Pages · JPG", Group.Image, "Each page as a separate JPG.", folder: true),

        Pdf = T("pdf", "pdf", "PDF", Group.Document, "Document that looks the same everywhere.", q: false),
        PdfSplit = T("pdf-split", "pdf", "PDF · split", Group.Document, "Makes each page a separate PDF.", folder: true, q: false),
        Docx = T("docx", "docx", "Word", Group.Document, "Document editable in Word.", q: false),
        Rtf = T("rtf", "rtf", "RTF", Group.Document, "Opens in any word processor.", q: false),
        Odt = T("odt", "odt", "ODT", Group.Document, "LibreOffice document.", q: false),
        Html = T("html", "html", "HTML", Group.Document, "Web page.", q: false),
        Txt = T("txt", "txt", "TXT", Group.Document, "Plain text.", q: false),
        Xlsx = T("xlsx", "xlsx", "Excel", Group.Document, "Excel spreadsheet.", q: false),
        Ods = T("ods", "ods", "ODS", Group.Document, "LibreOffice spreadsheet.", q: false),
        Csv = T("csv", "csv", "CSV", Group.Document, "Simple table text.", q: false),
        Json = T("json", "json", "JSON", Group.Document, "Data for developers.", q: false),
        Pptx = T("pptx", "pptx", "PowerPoint", Group.Document, "PowerPoint presentation.", q: false),
        Srt = T("srt", "srt", "SRT", Group.Other, "Most common subtitle format.", q: false),
        Vtt = T("vtt", "vtt", "VTT", Group.Other, "Web subtitles.", q: false),
        Ass = T("ass", "ass", "ASS", Group.Other, "Styled subtitles.", q: false);

    public static IEnumerable<Target> All => typeof(Formats).GetFields()
        .Where(f => f.FieldType == typeof(Target)).Select(f => (Target)f.GetValue(null));

    public static Target ById(string id) => All.FirstOrDefault(t => t.Id == id);

    /// <summary>Targets offered for a file kind (most used first).</summary>
    public static List<Target> TargetsFor(Kind k, string ext, bool office, int count = 1)
    {
        ext = ext.TrimStart('.').ToLowerInvariant();
        var audio = new[] { Mp3, M4a, Wav, Flac, Ogg, Opus, Aac, Wma, Aiff, M4r };
        List<Target> l = k switch
        {
            Kind.Video => [Mp4, Mp4Hevc, Mkv, Mov, Webm, Avi, Wmv, Ts, Hls, Gif, WebpAnim, .. audio, FramesPng, FramesJpg, Thumb],
            Kind.Anim => [Mp4, Webm, WebpAnim, Gif, Mov, Png, Jpg, Webp, FramesPng],
            Kind.Audio => [.. audio, AudioVideo],
            Kind.Image => count > 1 ? [Png, Jpg, Webp, Avif, Jxl, Bmp, Tiff, GifStill, Ico, Pdf, Slideshow, WebpAnim] : [Png, Jpg, Webp, Avif, Jxl, Bmp, Tiff, GifStill, Ico, Pdf],
            Kind.Pdf => [PagesPng, PagesJpg, .. (office ? new[] { Docx } : []), Txt, PdfSplit, .. (count > 1 ? new[] { Pdf } : [])],
            Kind.Word => office ? [Pdf, Docx, Rtf, Odt, Txt, Html] : [],
            Kind.Sheet => office ? [Xlsx, Pdf, Csv, Ods, Json, Html] : ext == "csv" ? [Json] : [],
            Kind.Slides => office ? [Pdf, Pptx, PagesPng, PagesJpg] : [],
            Kind.Text => ext == "json" ? (office ? [Csv, Xlsx, Txt] : [Csv]) : office ? [Pdf, Docx, Txt, Html] : [],
            Kind.Subtitle => [Srt, Vtt, Ass],
            _ => []
        };
#if MAC
        l.RemoveAll(t => !Ff.CanWrite(t));
#endif
        // converting to the same format makes sense for media/images (shrink, resize, trim) but not for documents (except PDF merge and split)
        return l.Where(t => !(t.Ext == ext && (t.Group is Group.Document or Group.Other) && t.Id is not ("pdf" or "pdf-split"))).ToList();
    }

    /// <summary>Can the target merge several inputs into one file?</summary>
    public static bool CanMerge(Kind k, Target t) => (k, t.Id) switch
    {
        (Kind.Image, "pdf") or (Kind.Image, "gif-still") or (Kind.Image, "slideshow") or (Kind.Image, "webp-anim") => true,
        (Kind.Pdf, "pdf") => true,
        (Kind.Video or Kind.Anim, "mp4" or "mp4-hevc" or "mkv" or "mov" or "webm" or "ts" or "gif") => true,
        (Kind.Audio or Kind.Video, "mp3" or "m4a" or "wav" or "flac" or "ogg" or "opus") => true,
        _ => false
    };

    /// <summary>Targets that require merging (converting one by one makes no sense).</summary>
    public static bool MergeOnly(Target t) => t.Id == "slideshow";

    public static bool Is(this Target t, params Target[] any) => any.Contains(t);
}
