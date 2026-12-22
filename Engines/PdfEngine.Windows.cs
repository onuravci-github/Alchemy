using SkiaSharp;

namespace Alchemy;

public static partial class PdfEngine
{
    /// <summary>Renders page by page with Windows.Data.Pdf; hands an SKBitmap per page to the callback (the callback takes ownership).</summary>
    public static void RenderPages(string pdf, int dpi, Action<int, int, SKBitmap> page)
    {
        var file = Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(pdf)).AsTask().GetAwaiter().GetResult();
        Windows.Data.Pdf.PdfDocument doc;
        try { doc = Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file).AsTask().GetAwaiter().GetResult(); }
        catch (Exception e) when (e.HResult == unchecked((int)0x8007052B) || e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        { throw new UserError(Loc.T("err.pdfEncrypted")); }
        catch { throw new UserError(Loc.T("err.pdfOpen")); }
        int n = (int)doc.PageCount;
        for (uint i = 0; i < n; i++)
        {
            using var p = doc.GetPage(i);
            double scale = Math.Max(0.25, dpi / 96.0);
            uint w = (uint)Math.Max(1, Math.Round(p.Size.Width * scale));
            uint h = (uint)Math.Max(1, Math.Round(p.Size.Height * scale));
            // limit for very large pages (posters)
            if (w * (ulong)h > 120_000_000) { double k = Math.Sqrt(120_000_000.0 / (w * (ulong)h)); w = (uint)(w * k); h = (uint)(h * k); }
            using var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var opt = new Windows.Data.Pdf.PdfPageRenderOptions
            {
                DestinationWidth = w, DestinationHeight = h,
                BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
            };
            p.RenderToStreamAsync(ms, opt).AsTask().GetAwaiter().GetResult();
            using var s = ms.AsStreamForRead();
            var bytes = new MemoryStream();
            s.CopyTo(bytes);
            var bmp = SKBitmap.Decode(bytes.ToArray()) ?? throw new UserError(Loc.T("err.pageRender"));
            page((int)i, n, bmp);
        }
    }
}
