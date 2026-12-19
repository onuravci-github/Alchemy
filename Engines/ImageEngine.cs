using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace Alchemy;

/// <summary>Image reading / editing / writing. Skia fast path; WIC for TIFF; ffmpeg for AVIF/HEIC/JXL/PSD….</summary>
public static class ImageEngine
{
    static string Q(string p) => "\"" + p + "\"";

    /// <summary>Extensions readable without ffmpeg (Skia, SVG, Windows WIC).</summary>
    public static bool NativeExt(string ext) => ext is "png" or "jpg" or "jpeg" or "jfif" or "jpe" or "webp" or "gif" or "bmp" or "dib"
        or "ico" or "cur" or "apng" or "svg" or "tif" or "tiff";

    // ---------------- reading ----------------
    public static SKBitmap Load(string path, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (ext == "svg") return LoadSvg(path);
        if (ext is "png" or "jpg" or "jpeg" or "jfif" or "jpe" or "webp" or "gif" or "bmp" or "dib" or "ico" or "cur" or "apng")
        {
            var b = LoadSkia(path);
            if (b != null) return b;
        }
        if (ext is "tif" or "tiff" or "heic" or "heif" or "avif" or "jxl" or "jxr" or "wdp")
        {
            var b = LoadWic(path);
            if (b != null) return b;
        }
        return LoadFfmpeg(path, ct) ?? throw new UserError(Loc.T("err.imageRead"));
    }

    static SKBitmap LoadSkia(string path)
    {
        using var codec = SKCodec.Create(path);
        if (codec == null) return null;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bmp = new SKBitmap(info);
        var r = codec.GetPixels(info, bmp.GetPixels());
        if (r is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) { bmp.Dispose(); return null; }
        return Orient(bmp, codec.EncodedOrigin);
    }

    /// <summary>Applies EXIF orientation (so phone photos are not sideways).</summary>
    static SKBitmap Orient(SKBitmap src, SKEncodedOrigin o)
    {
        if (o is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return src;
        bool swap = o is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var dst = new SKBitmap(swap ? src.Height : src.Width, swap ? src.Width : src.Height, src.ColorType, src.AlphaType);
        using (var c = new SKCanvas(dst))
        {
            float W = dst.Width, H = dst.Height;
            // x' = sx*x + kx*y + tx ;  y' = ky*x + sy*y + ty
            SKMatrix m = o switch
            {
                SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, W, 0, 1, 0, 0, 0, 1),
                SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, W, 0, -1, H, 0, 0, 1),
                SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, H, 0, 0, 1),
                SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
                SKEncodedOrigin.RightTop => new SKMatrix(0, -1, W, 1, 0, 0, 0, 0, 1),
                SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, W, -1, 0, H, 0, 0, 1),
                SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, H, 0, 0, 1),
                _ => SKMatrix.Identity
            };
            c.SetMatrix(m);
            c.DrawBitmap(src, 0, 0);
        }
        src.Dispose();
        return dst;
    }

    static SKBitmap LoadSvg(string path)
    {
        using var svg = new Svg.Skia.SKSvg();
        var pic = svg.Load(path) ?? throw new UserError(Loc.T("err.svgRead"));
        var r = pic.CullRect;
        float w = r.Width > 0 ? r.Width : 512, h = r.Height > 0 ? r.Height : 512;
        float k = Math.Max(w, h) < 1024 ? 1024 / Math.Max(w, h) : 1;   // render small SVGs sharply
        var bmp = new SKBitmap((int)Math.Ceiling(w * k), (int)Math.Ceiling(h * k), SKColorType.Rgba8888, SKAlphaType.Premul);
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        c.Scale(k);
        c.Translate(-r.Left, -r.Top);
        c.DrawPicture(pic);
        return bmp;
    }

    static SKBitmap LoadWic(string path)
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

    static SKBitmap LoadFfmpeg(string path, CancellationToken ct)
    {
        var tmp = Temp.File("png");
        try
        {
            Ff.Run($"-i {Q(path)} -frames:v 1 -pix_fmt rgba {Q(tmp)}", 0, null, ct);
            return LoadSkia(tmp);
        }
        catch (UserError) { return null; }
        finally { Temp.Delete(tmp); }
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

    // ---------------- editing ----------------
    public static SKBitmap Apply(SKBitmap bmp, Options o)
    {
        if (o.Rotate % 360 != 0 || o.FlipH)
        {
            bool swap = o.Rotate % 180 == 90;
            var dst = new SKBitmap(swap ? bmp.Height : bmp.Width, swap ? bmp.Width : bmp.Height, bmp.ColorType, bmp.AlphaType);
            using (var c = new SKCanvas(dst))
            {
                c.Translate(dst.Width / 2f, dst.Height / 2f);
                c.RotateDegrees(o.Rotate);
                if (o.FlipH) c.Scale(-1, 1);
                c.Translate(-bmp.Width / 2f, -bmp.Height / 2f);
                c.DrawBitmap(bmp, 0, 0);
            }
            bmp.Dispose(); bmp = dst;
        }
        var (w, h) = TargetSize(bmp.Width, bmp.Height, o.ImageSize);
        if (w != bmp.Width || h != bmp.Height)
        {
            var r = bmp.Resize(new SKImageInfo(w, h, bmp.ColorType, bmp.AlphaType), SKFilterQuality.High);
            if (r != null) { bmp.Dispose(); bmp = r; }
        }
        if (o.Grayscale)
        {
            var dst = new SKBitmap(bmp.Info);
            using (var c = new SKCanvas(dst))
            using (var p = new SKPaint { ColorFilter = SKColorFilter.CreateColorMatrix([
                       0.2126f, 0.7152f, 0.0722f, 0, 0,
                       0.2126f, 0.7152f, 0.0722f, 0, 0,
                       0.2126f, 0.7152f, 0.0722f, 0, 0,
                       0, 0, 0, 1, 0]) })
                c.DrawBitmap(bmp, 0, 0, p);
            bmp.Dispose(); bmp = dst;
        }
        return bmp;
    }

    /// <summary>"" original · "50%" percent · "1920" long edge (never upscales).</summary>
    public static (int w, int h) TargetSize(int w, int h, string spec)
    {
        spec = (spec ?? "").Trim();
        if (spec == "") return (w, h);
        double k = 1;
        if (spec.EndsWith('%') && double.TryParse(spec.TrimEnd('%'), out var pct) && pct > 0) k = pct / 100;
        else if (int.TryParse(spec, out var side) && side > 0) k = Math.Min(1, (double)side / Math.Max(w, h));
        return (Math.Max(1, (int)Math.Round(w * k)), Math.Max(1, (int)Math.Round(h * k)));
    }

    static bool HasAlpha(SKBitmap b)
    {
        if (b.AlphaType == SKAlphaType.Opaque) return false;
        var span = b.GetPixelSpan();
        int bpp = b.BytesPerPixel;
        if (bpp != 4) return false;
        int aOff = b.ColorType is SKColorType.Rgba8888 or SKColorType.Bgra8888 ? 3 : 3;
        for (int i = aOff; i < span.Length; i += 4 * 7) if (span[i] != 255) return true;
        return false;
    }

    static SKBitmap Flatten(SKBitmap b, SKColor bg)
    {
        var dst = new SKBitmap(new SKImageInfo(b.Width, b.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var c = new SKCanvas(dst);
        c.Clear(bg);
        c.DrawBitmap(b, 0, 0);
        return dst;
    }

    // ---------------- writing ----------------
    public static void Convert(Item it, Target t, string outPath, Action<double> progress, CancellationToken ct)
    {
        // Apply disposes the input itself when needed: no extra copy (~48 MB for a 12 MP image)
        var bmp = Load(it.Path, ct);
        progress?.Invoke(0.3);
        try { ct.ThrowIfCancellationRequested(); bmp = Apply(bmp, it.Opt); }
        catch { bmp.Dispose(); throw; }
        try
        {
            Save(bmp, t, it.Opt, outPath, ct);
        }
        finally { bmp.Dispose(); }
    }

    public static void Save(SKBitmap bmp, Target t, Options o, string outPath, CancellationToken ct)
    {
        switch (t.Id)
        {
            case "png":
                Write(bmp, SKEncodedImageFormat.Png, 100, outPath); break;
            case "jpg" or "thumb":
                using (var flat = Flatten(bmp, SKColors.White)) Write(flat, SKEncodedImageFormat.Jpeg, new[] { 70, 82, 90, 96 }[o.Quality], outPath);
                break;
            case "webp":
                Write(bmp, SKEncodedImageFormat.Webp, new[] { 70, 80, 90, 100 }[o.Quality], outPath); break;
            case "bmp":
                using (var flat = Flatten(bmp, SKColors.White)) WriteWpf(new BmpBitmapEncoder(), flat, outPath);
                break;
            case "tiff":
                WriteWpf(new TiffBitmapEncoder { Compression = TiffCompressOption.Zip }, bmp, outPath); break;
            case "gif-still" or "gif":
                WriteWpf(new GifBitmapEncoder(), bmp, outPath); break;
            case "ico":
                WriteIco(bmp, outPath); break;
            case "avif" or "jxl":
                {
                    var tmp = Temp.File("png");
                    try
                    {
                        Write(bmp, SKEncodedImageFormat.Png, 100, tmp);
                        bool alpha = HasAlpha(bmp);
                        string args = t.Id == "avif"
                            ? $"-i {Q(tmp)} -c:v libaom-av1 -still-picture 1 -cpu-used 6 -row-mt 1 -crf {new[] { 40, 32, 26, 18 }[o.Quality]} -pix_fmt {(alpha ? "yuva420p" : "yuv420p")} -vf \"pad=ceil(iw/2)*2:ceil(ih/2)*2\" {Q(outPath)}"
                            : $"-i {Q(tmp)} -c:v libjxl -distance {new[] { "3", "2", "1", "0.3" }[o.Quality]} -effort 7 {Q(outPath)}";
                        Ff.Run(args, 0, null, ct);
                    }
                    finally { Temp.Delete(tmp); }
                    break;
                }
            case "pdf":
                PdfEngine.ImagesToPdf([bmp], o, outPath); break;
            default:
                throw new UserError(Loc.T("err.imageUnsupported"));
        }
    }

    /// <summary>Encodes straight to the file without copying pixels (SKImage.FromBitmap used to copy a mutable bitmap).</summary>
    public static void Write(SKBitmap bmp, SKEncodedImageFormat fmt, int q, string path)
    {
        bool ok;
        using (var fs = File.Create(path))
        using (var ws = new SKManagedWStream(fs))
        using (var pm = bmp.PeekPixels())
            ok = pm != null && pm.Encode(ws, fmt, q);
        if (!ok) { try { File.Delete(path); } catch { } throw new UserError(Loc.T("err.imageEncode")); }
    }

    static void WriteWpf(BitmapEncoder enc, SKBitmap bmp, string path)
    {
        enc.Frames.Add(BitmapFrame.Create(ToWpf(bmp)));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>Multi-size Windows icon (PNG entries; readable by every Windows since Vista).</summary>
    public static void WriteIco(SKBitmap bmp, string path)
    {
        int side = Math.Max(bmp.Width, bmp.Height);
        var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 }.Where(s => s <= Math.Max(side, 16)).ToList();
        var pngs = new List<byte[]>();
        foreach (var s in sizes)
        {
            using var sq = new SKBitmap(new SKImageInfo(s, s, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var c = new SKCanvas(sq))
            {
                c.Clear(SKColors.Transparent);
                float k = (float)s / side;
                var dst = SKRect.Create((s - bmp.Width * k) / 2, (s - bmp.Height * k) / 2, bmp.Width * k, bmp.Height * k);
                using var p = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
                c.DrawBitmap(bmp, dst, p);
            }
            using var img = SKImage.FromBitmap(sq);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            pngs.Add(data.ToArray());
        }
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Count);
        int offset = 6 + 16 * sizes.Count;
        for (int i = 0; i < sizes.Count; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
    }

    /// <summary>Writes an image (with its edits applied) to a temporary PNG; for slideshow/GIF merging.</summary>
    public static (string path, int w, int h) ToTempPng(Item it, CancellationToken ct)
    {
        using var b = Apply(Load(it.Path, ct), it.Opt);
        var p = Temp.File("png");
        Write(b, SKEncodedImageFormat.Png, 100, p);
        return (p, b.Width, b.Height);
    }
}

/// <summary>Temporary files: %TEMP%\Creaps.Alchemy\work (deleted on exit)</summary>
public static class Temp
{
    public static readonly string Dir = Path.Combine(AppPaths.TempRoot, "work");
    public static string File(string ext)
    {
        Directory.CreateDirectory(Dir);
        return Path.Combine(Dir, Guid.NewGuid().ToString("N") + "." + ext);
    }
    public static string Folder()
    {
        var d = Path.Combine(Dir, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }
    public static void Delete(string p)
    {
        try { if (System.IO.File.Exists(p)) System.IO.File.Delete(p); else if (Directory.Exists(p)) Directory.Delete(p, true); } catch { }
    }
    public static void Clean()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { }
    }
}
