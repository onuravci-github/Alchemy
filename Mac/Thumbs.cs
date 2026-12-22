using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;

namespace Alchemy;

/// <summary>
/// Small previews for the list: images, a frame of a video, an audio file's cover, the first page of a PDF. Only asked for rows that are on screen;
/// the newest request is done first. Files that are only in iCloud are left alone.
/// </summary>
public static class Thumbs
{
    const int Side = 104;
    static readonly object _lock = new();
    static readonly LinkedList<Item> _queue = new();
    static readonly ConditionalWeakTable<Item, object> _seen = new();
    static int _workers;

    public static void Request(Item it)
    {
        lock (_lock)
        {
            if (it.Thumb != null || !_seen.TryAdd(it, null)) return;
            _queue.AddFirst(it);
            if (_workers >= 2) return;
            _workers++;
        }
        Task.Run(Work);
    }

    static void Work()
    {
        while (true)
        {
            Item it;
            lock (_lock)
            {
                if (_queue.Count == 0) { _workers--; return; }
                it = _queue.First.Value; _queue.RemoveFirst();
            }
            Bitmap pic = null;
            try { if (!MacNative.IsCloudOnly(it.Path)) pic = Load(it); }
            catch (Exception e) { Ff.Log("thumbnail: " + it.Path + " " + e.Message); }
            if (pic != null) Dispatcher.UIThread.Post(() => it.Thumb = pic);
        }
    }

    static Bitmap Load(Item it)
    {
        switch (it.Kind)
        {
            case Kind.Image or Kind.Anim:
                using (var b = ImageEngine.Small(it.Path, Side)) if (b != null) return ToBitmap(b);
                return Grab(it.Path, 0, Side);
            case Kind.Video: return Grab(it.Path, Math.Min(1, (it.Info ?? Ff.Info(it.Path))?.Duration * 0.2 ?? 0), Side * 2);
            case Kind.Audio: return (it.Info ?? Ff.Info(it.Path)) is { HasCover: true } ? Grab(it.Path, 0, Side) : null;
            case Kind.Pdf: using (var b = PdfEngine.FirstPage(it.Path, Side)) return b == null ? null : ToBitmap(b);
            default: return null;
        }
    }

    public static Bitmap ToBitmap(SKBitmap b)
    {
        using var conv = b.ColorType == SKColorType.Bgra8888 ? null : b.Copy(SKColorType.Bgra8888);
        var s = conv ?? b;
        return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, s.GetPixels(), new PixelSize(s.Width, s.Height), new Vector(96, 96), s.RowBytes);
    }

    /// <summary>One frame of a video (or a cover picture) at the given second, from ffmpeg; null if there is none.</summary>
    public static Bitmap Grab(string path, double at, int width)
    {
        if (!Ff.Available) return null;
        var tmp = Temp.File("jpg");
        try
        {
            var r = Ff.RunSimple($"-hide_banner -loglevel error -nostdin -y {(at > 0 ? "-ss " + Ff.F(at) + " " : "")}-i {Ff.Q(path)} -map 0:v:0 -frames:v 1 -vf scale={width}:-2 -update 1 -q:v 4 {Ff.Q(tmp)}", 15000);
            return r.code == 0 && File.Exists(tmp) && new FileInfo(tmp).Length > 0 ? new Bitmap(tmp) : null;
        }
        catch { return null; }
        finally { Temp.Delete(tmp); }
    }
}
