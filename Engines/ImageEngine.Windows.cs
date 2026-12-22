using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace Alchemy;

/// <summary>Windows part: reading and writing with the system's codecs (WIC). The Mac counterpart is Mac\MacImage.cs.</summary>
public static partial class ImageEngine
{
    static SKBitmap LoadSystem(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            BitmapSource f = dec.Frames[0];
            // EXIF orientation
            if (f.Metadata is BitmapMetadata md)
                try
                {
                    if (md.GetQuery("System.Photo.Orientation") is ushort or)
                    {
                        var rot = or switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
                        if (rot != 0) f = new TransformedBitmap(f, new RotateTransform(rot));
                    }
                }
                catch { }
            return FromWpf(f);
        }
        catch { return null; }
    }

    static void WriteBmp(SKBitmap bmp, string path) => WriteWpf(new BmpBitmapEncoder(), bmp, path);
    static void WriteTiff(SKBitmap bmp, string path) => WriteWpf(new TiffBitmapEncoder { Compression = TiffCompressOption.Zip }, bmp, path);
    static void WriteGif(SKBitmap bmp, string path, CancellationToken ct) => WriteWpf(new GifBitmapEncoder(), bmp, path);

    static SKBitmap Resized(SKBitmap bmp, SKImageInfo to) => bmp.Resize(to, SKFilterQuality.High);
    static void DrawScaled(SKCanvas c, SKBitmap bmp, SKRect dst)
    {
        using var p = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
        c.DrawBitmap(bmp, dst, p);
    }

    static void WriteWpf(BitmapEncoder enc, SKBitmap bmp, string path)
    {
        enc.Frames.Add(BitmapFrame.Create(ToWpf(bmp)));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    public static SKBitmap FromWpf(BitmapSource src)
    {
        if (src.Format != PixelFormats.Pbgra32) src = new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        src.CopyPixels(new Int32Rect(0, 0, w, h), bmp.GetPixels(), bmp.RowBytes * h, bmp.RowBytes);
        return bmp;
    }

    public static BitmapSource ToWpf(SKBitmap bmp)
    {
        using var conv = bmp.ColorType == SKColorType.Bgra8888 && bmp.AlphaType == SKAlphaType.Premul ? null : bmp.Copy(SKColorType.Bgra8888);
        var b = conv ?? bmp;
        var src = BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Pbgra32, null, b.GetPixels(), b.RowBytes * b.Height, b.RowBytes);
        src.Freeze();
        return src;
    }
}
