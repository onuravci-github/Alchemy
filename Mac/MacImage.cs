using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace Alchemy;

/// <summary>
/// Mac part of the image engine: reading with ImageIO (HEIC, TIFF, AVIF, JPEG XL… whatever this macOS knows), writing BMP and TIFF by hand, GIF with ffmpeg.
/// The Windows counterpart is Engines\ImageEngine.Windows.cs.
/// </summary>
public static unsafe partial class ImageEngine
{
    static SKBitmap LoadSystem(string path) => ImageIo(path, 0);

    /// <summary>Kinds of files for which ImageIO once didn't answer: until the next start ffmpeg reads them right away.</summary>
    static readonly HashSet<string> _silent = new(StringComparer.OrdinalIgnoreCase);

    public static List<string> Silent { get { lock (_silent) return _silent.ToList(); } }

    /// <summary>ImageIO with a time limit (longer for a file that is still in iCloud). Null: use another way.</summary>
    static SKBitmap ImageIo(string path, int side)
    {
        if (!OperatingSystem.IsMacOS()) return null;
        var ext = Path.GetExtension(path);
        lock (_silent) if (_silent.Contains(ext)) return null;
        bool cloud = MacNative.IsCloudOnly(path);
        var b = Limit.Call("ImageIO " + ext, cloud ? 600 : side > 0 ? 15 : 60, () => ImageIoNow(path, side), x => x?.Dispose(), out bool tooLong);
        if (tooLong && !cloud) lock (_silent) _silent.Add(ext);
        return b;
    }

    /// <summary>A small version for the list (at most <paramref name="side"/> px); null if ImageIO can't read it.</summary>
    public static SKBitmap Small(string path, int side)
    {
        if (ImageIo(path, side) is SKBitmap b) return b;
        SKBitmap full = null;
        try
        {
            full = Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase) ? LoadSvg(path) : LoadSkia(path);
            if (full == null) return null;
            var (w, h) = TargetSize(full.Width, full.Height, side.ToString());
            return Resized(full, new SKImageInfo(w, h, full.ColorType, full.AlphaType));
        }
        catch { return null; }
        finally { full?.Dispose(); }
    }

    // ---------------- ImageIO ----------------
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics",
        IO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    [DllImport(CF)] static extern IntPtr CFURLCreateFromFileSystemRepresentation(IntPtr alloc, byte[] path, nint length, byte isDirectory);
    [DllImport(CF)] static extern IntPtr CFDictionaryCreate(IntPtr alloc, IntPtr* keys, IntPtr* values, nint count, IntPtr keyCallbacks, IntPtr valueCallbacks);
    [DllImport(CF)] static extern IntPtr CFNumberCreate(IntPtr alloc, nint type, int* value);
    [DllImport(CF)] static extern void CFRelease(IntPtr obj);
    [DllImport(IO)] static extern IntPtr CGImageSourceCreateWithURL(IntPtr url, IntPtr options);
    [DllImport(IO)] static extern nuint CGImageSourceGetPrimaryImageIndex(IntPtr source);
    [DllImport(IO)] static extern IntPtr CGImageSourceCreateThumbnailAtIndex(IntPtr source, nuint index, IntPtr options);
    [DllImport(CG)] static extern nuint CGImageGetWidth(IntPtr image);
    [DllImport(CG)] static extern nuint CGImageGetHeight(IntPtr image);
    [DllImport(CG)] static extern IntPtr CGColorSpaceCreateWithName(IntPtr name);
    [DllImport(CG)] static extern IntPtr CGBitmapContextCreate(IntPtr data, nuint width, nuint height, nuint bitsPerComponent, nuint bytesPerRow, IntPtr colorSpace, uint info);
    [DllImport(CG)] static extern void CGContextDrawImage(IntPtr context, CGRect rect, IntPtr image);
    [StructLayout(LayoutKind.Sequential)] struct CGRect { public double X, Y, W, H; }

    static IntPtr Symbol(string lib, string name) => NativeLibrary.GetExport(NativeLibrary.Load(lib), name);
    /// <summary>A constant such as kCFBooleanTrue: the exported symbol holds the object's address.</summary>
    static IntPtr Constant(string lib, string name) => Marshal.ReadIntPtr(Symbol(lib, name));

    /// <summary>The image with its rotation applied, in sRGB. <paramref name="side"/> = 0: full size.</summary>
    static SKBitmap ImageIoNow(string path, int side)
    {
        var own = new List<IntPtr>();
        IntPtr Own(IntPtr p) { if (p != IntPtr.Zero) own.Add(p); return p; }
        try
        {
            var bytes = Encoding.UTF8.GetBytes(path);
            var url = Own(CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, bytes, bytes.Length, 0));
            var src = url == IntPtr.Zero ? url : Own(CGImageSourceCreateWithURL(url, IntPtr.Zero));
            if (src == IntPtr.Zero) return null;
            // "thumbnail" without a size limit is the whole image, but with the camera's rotation already applied
            var yes = Constant(CF, "kCFBooleanTrue");
            var keys = stackalloc IntPtr[] { Constant(IO, "kCGImageSourceCreateThumbnailFromImageAlways"), Constant(IO, "kCGImageSourceCreateThumbnailWithTransform"), Constant(IO, "kCGImageSourceThumbnailMaxPixelSize") };
            var values = stackalloc IntPtr[] { yes, yes, side > 0 ? Own(CFNumberCreate(IntPtr.Zero, 9 /* int */, &side)) : IntPtr.Zero };
            var options = Own(CFDictionaryCreate(IntPtr.Zero, keys, values, side > 0 ? 3 : 2, Symbol(CF, "kCFTypeDictionaryKeyCallBacks"), Symbol(CF, "kCFTypeDictionaryValueCallBacks")));
            var img = Own(CGImageSourceCreateThumbnailAtIndex(src, CGImageSourceGetPrimaryImageIndex(src), options));
            if (img == IntPtr.Zero) return null;
            int w = (int)CGImageGetWidth(img), h = (int)CGImageGetHeight(img);
            if (w < 1 || h < 1) return null;
            var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            bmp.Erase(SKColors.Transparent);
            var space = Own(CGColorSpaceCreateWithName(Constant(CG, "kCGColorSpaceSRGB")));
            var ctx = Own(CGBitmapContextCreate(bmp.GetPixels(), (nuint)w, (nuint)h, 8, (nuint)bmp.RowBytes, space, 1u /* premultiplied, alpha last */ | 4u << 12 /* R,G,B,A in memory */));
            if (ctx == IntPtr.Zero) { bmp.Dispose(); return null; }
            CGContextDrawImage(ctx, new CGRect { W = w, H = h }, img);
            return bmp;
        }
        catch (Exception e) { Ff.Log("ImageIO: " + path + " " + e.Message); return null; }
        finally { for (int i = own.Count - 1; i >= 0; i--) CFRelease(own[i]); }
    }

    // ---------------- scaling ----------------
    /// <summary>Strong shrinking needs mipmaps (otherwise fine detail flickers); near the original size a cubic filter is sharper.</summary>
    static SKSamplingOptions Sampling(double scale) => scale < 0.6 ? new(SKFilterMode.Linear, SKMipmapMode.Linear) : new(SKCubicResampler.Mitchell);
    static SKBitmap Resized(SKBitmap bmp, SKImageInfo to) => bmp.Resize(to, Sampling((double)to.Width / bmp.Width));
    static void DrawScaled(SKCanvas c, SKBitmap bmp, SKRect dst)
    {
        using var img = SKImage.FromBitmap(bmp);
        using var p = new SKPaint { IsAntialias = true };
        c.DrawImage(img, dst, Sampling(dst.Width / bmp.Width), p);
    }

    // ---------------- writing ----------------
    /// <summary>24-bit BMP (the bitmap is opaque RGBA).</summary>
    static void WriteBmp(SKBitmap bmp, string path)
    {
        int w = bmp.Width, h = bmp.Height, stride = (w * 3 + 3) / 4 * 4;
        using var o = new BinaryWriter(File.Create(path));
        o.Write((byte)'B'); o.Write((byte)'M'); o.Write(54 + stride * h); o.Write(0); o.Write(54);
        o.Write(40); o.Write(w); o.Write(h); o.Write((short)1); o.Write((short)24); o.Write(0); o.Write(stride * h); o.Write(3780); o.Write(3780); o.Write(0); o.Write(0);
        var row = new byte[stride];
        for (int y = h - 1; y >= 0; y--)
        {
            var src = Row(bmp, y);
            for (int x = 0; x < w; x++) { row[x * 3] = src[x * 4 + 2]; row[x * 3 + 1] = src[x * 4 + 1]; row[x * 3 + 2] = src[x * 4]; }
            o.Write(row);
        }
    }

    static ReadOnlySpan<byte> Row(SKBitmap b, int y) => new((byte*)b.GetPixels() + (long)y * b.RowBytes, b.Width * 4);

    /// <summary>TIFF, compressed without loss (ZIP); transparency is kept.</summary>
    static void WriteTiff(SKBitmap bmp, string path)
    {
        using var straight = new SKBitmap(new SKImageInfo(bmp.Width, bmp.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var pm = bmp.PeekPixels())
            if (pm == null || !pm.ReadPixels(straight.Info, straight.GetPixels(), straight.RowBytes)) throw new UserError(Loc.T("err.imageEncode"));
        int w = bmp.Width, h = bmp.Height, n = HasAlpha(bmp) ? 4 : 3;
        const int StripRows = 256;
        using var fs = File.Create(path);
        using var o = new BinaryWriter(fs);
        o.Write((byte)'I'); o.Write((byte)'I'); o.Write((short)42); o.Write(0);   // the directory's place is filled in at the end
        var offsets = new List<int>(); var sizes = new List<int>();
        var line = new byte[w * n];
        for (int y0 = 0; y0 < h; y0 += StripRows)
        {
            long at = fs.Position;
            using (var z = new ZLibStream(fs, CompressionLevel.Optimal, leaveOpen: true))
                for (int y = y0; y < Math.Min(h, y0 + StripRows); y++)
                {
                    var src = Row(straight, y);
                    for (int x = 0; x < w; x++) for (int c = 0; c < n; c++) line[x * n + c] = (byte)(src[x * 4 + c] - (x > 0 ? src[x * 4 - 4 + c] : 0));   // difference to the pixel on the left
                    z.Write(line);
                }
            offsets.Add((int)at); sizes.Add((int)(fs.Position - at));
        }
        int Put(Action w1) { if (fs.Position % 2 == 1) o.Write((byte)0); int at = (int)fs.Position; w1(); return at; }
        int bits = Put(() => { for (int i = 0; i < n; i++) o.Write((short)8); });
        int dpi = Put(() => { o.Write(96); o.Write(1); });
        int offs = offsets.Count == 1 ? offsets[0] : Put(() => offsets.ForEach(o.Write)), lens = sizes.Count == 1 ? sizes[0] : Put(() => sizes.ForEach(o.Write));
        const short Short = 3, Long = 4, Rational = 5;
        var tags = new List<(short tag, short type, int count, int value)>
        {
            (256, Long, 1, w), (257, Long, 1, h), (258, Short, n, bits), (259, Short, 1, 8 /* ZIP */), (262, Short, 1, 2 /* RGB */), (273, Long, offsets.Count, offs), (277, Short, 1, n),
            (278, Long, 1, StripRows), (279, Long, sizes.Count, lens), (282, Rational, 1, dpi), (283, Rational, 1, dpi), (296, Short, 1, 2 /* inch */), (317, Short, 1, 2 /* differences */),
        };
        if (n == 4) tags.Add((338, Short, 1, 2 /* transparency, not premultiplied */));
        int dir = Put(() =>
        {
            o.Write((short)tags.Count);
            foreach (var (tag, type, count, value) in tags) { o.Write(tag); o.Write(type); o.Write(count); o.Write(value); }
            o.Write(0);
        });
        fs.Position = 4; o.Write(dir);
    }

    static void WriteGif(SKBitmap bmp, string path, CancellationToken ct)
    {
        var tmp = Temp.File("png");
        try
        {
            Write(bmp, SKEncodedImageFormat.Png, 100, tmp);
            Ff.Run($"-i {Q(tmp)} -filter_complex \"[0:v]format=rgba,split[a][b];[a]palettegen=reserve_transparent={(HasAlpha(bmp) ? 1 : 0)}[p];[b][p]paletteuse=dither=sierra2_4a\" -frames:v 1 {Q(path)}", 0, null, ct);
        }
        finally { Temp.Delete(tmp); }
    }
}
