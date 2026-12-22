#if MAC
using Avalonia.Media;
using SolidColorBrush = Avalonia.Media.Immutable.ImmutableSolidColorBrush;
#else
using System.Windows.Media;
#endif

namespace Alchemy;

/// <summary>Icon (Segoe icon font) and color for each kind / format, so it is clear at a glance what it is.</summary>
public static class Look
{
#if MAC
    static SolidColorBrush B(string hex) => new(Color.Parse(hex));
#else
    static SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
#endif

    public static readonly SolidColorBrush
        Video = B("#FF4D6D"), Anim = B("#FF6FD0"), Audio = B("#B57BFF"), Image = B("#36B9FF"),
        Pdf = B("#FF6A45"), Word = B("#4D8DFF"), Sheet = B("#2FCB7A"), Slides = B("#FF9A3D"),
        Text = B("#9AA3BD"), Sub = B("#FFC447"), Web = B("#3DD6C6");

    public const string GVideo = "\uE714", GAnim = "\uF4A9", GAudio = "\uEC4F", GImage = "\uEB9F", GPdf = "\uEA90",
        GWord = "\uE8A5", GSheet = "\uE80A", GSlides = "\uE786", GText = "\uE8D2", GSub = "\uED1E", GFolder = "\uE8B7",
        GCode = "\uE943", GWeb = "\uE774", GRing = "\uEA8F", GIcon = "\uE790";

    public static (string glyph, SolidColorBrush color) Of(Kind k, string ext = null) => k switch
    {
        Kind.Video => (GVideo, Video),
        Kind.Anim => (GAnim, Anim),
        Kind.Audio => (GAudio, Audio),
        Kind.Image => (GImage, Image),
        Kind.Pdf => (GPdf, Pdf),
        Kind.Word => (GWord, Word),
        Kind.Sheet => (GSheet, Sheet),
        Kind.Slides => (GSlides, Slides),
        Kind.Subtitle => (GSub, Sub),
        Kind.Text when ext == "json" => (GCode, Text),
        Kind.Text when ext is "html" or "htm" => (GWeb, Web),
        _ => (GText, Text),
    };

    public static (string glyph, SolidColorBrush color) Of(Target t) => t?.Id switch
    {
        null => ("", Text),
        "gif" or "webp-anim" or "gif-still" => (GAnim, Anim),
        "m4r" => (GRing, Audio),
        "ico" => (GIcon, Image),
        "frames-png" or "frames-jpg" or "pages-png" or "pages-jpg" => (GFolder, Image),
        "pdf" or "pdf-split" => (GPdf, Pdf),
        "docx" or "rtf" or "odt" => (GWord, Word),
        "txt" => (GText, Text),
        "html" => (GWeb, Web),
        "xlsx" or "ods" or "csv" => (GSheet, Sheet),
        "json" => (GCode, Text),
        "pptx" => (GSlides, Slides),
        "srt" or "vtt" or "ass" => (GSub, Sub),
        _ => t.Group switch
        {
            Group.Video => (GVideo, Video),
            Group.Audio => (GAudio, Audio),
            Group.Image => (GImage, Image),
            _ => (GText, Text)
        }
    };

    /// <summary>Translucent version of the color (for label backgrounds).</summary>
#if MAC
    public static SolidColorBrush Tint(SolidColorBrush b, byte alpha = 0x2E) => new(Color.FromArgb(alpha, b.Color.R, b.Color.G, b.Color.B));
#else
    public static SolidColorBrush Tint(SolidColorBrush b, byte alpha = 0x2E)
    {
        var c = b.Color; var t = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); t.Freeze(); return t;
    }
#endif
}
