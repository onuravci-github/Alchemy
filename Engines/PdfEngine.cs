using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Alchemy;

/// <summary>
/// PDF: pages to images (Windows' built-in PDF engine: PdfEngine.Windows.cs; on a Mac PDFium: Mac\MacPdf.cs), merging, splitting, text extraction, images to PDF.
/// </summary>
public static partial class PdfEngine
{
    // ---------------- page → image ----------------
    /// <summary>Writes each page to the folder as PNG/JPG. Returns: the files written.</summary>
    public static List<string> Render(string pdf, string outDir, string baseName, bool jpg, Options o, Action<double> progress, CancellationToken ct)
    {
        var list = new List<string>();
        RenderPages(pdf, o.Dpi, (i, n, bmp) =>
        {
            ct.ThrowIfCancellationRequested();
            using var b = ImageEngine.Apply(bmp, o);
            var path = Path.Combine(outDir, $"{baseName}_{i + 1:000}.{(jpg ? "jpg" : "png")}");
            if (jpg) ImageEngine.Save(b, Formats.Jpg, o, path, ct);
            else ImageEngine.Write(b, SKEncodedImageFormat.Png, 100, path);
            list.Add(path);
            progress?.Invoke((i + 1.0) / n);
        });
        return list;
    }

    // ---------------- merge / split ----------------
    public static void Merge(IEnumerable<string> pdfs, string outPath, Action<double> progress, CancellationToken ct)
    {
        var list = pdfs.ToList();
        using var outDoc = new PdfDocument();
        for (int i = 0; i < list.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var src = OpenImport(list[i]);
            foreach (var pg in src.Pages) outDoc.AddPage(pg);
            progress?.Invoke((i + 1.0) / list.Count * 0.9);
        }
        outDoc.Save(outPath);
    }

    public static List<string> Split(string pdf, string outDir, string baseName, Action<double> progress, CancellationToken ct)
    {
        var res = new List<string>();
        using var src = OpenImport(pdf);
        int n = src.PageCount;
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var d = new PdfDocument();
            d.AddPage(src.Pages[i]);
            var p = Path.Combine(outDir, $"{baseName}_{i + 1:000}.pdf");
            d.Save(p);
            res.Add(p);
            progress?.Invoke((i + 1.0) / n);
        }
        return res;
    }

    static PdfDocument OpenImport(string path)
    {
        try { return PdfReader.Open(path, PdfDocumentOpenMode.Import); }
        catch (PdfReaderException e) when (e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        { throw new UserError(Loc.F("err.pdfEncryptedNamed", Path.GetFileName(path))); }
        catch (Exception e) when (e is not UserError)
        { throw new UserError(Loc.F("err.pdfReadNamed", Path.GetFileName(path))); }
    }

    // ---------------- text ----------------
    public static void ToText(string pdf, string outPath, Action<double> progress, CancellationToken ct)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        using var w = new StreamWriter(outPath, false, new System.Text.UTF8Encoding(true));
        int n = doc.NumberOfPages, i = 0;
        bool any = false;
        foreach (var page in doc.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            string text;
            try { text = ContentOrderTextExtractor.GetText(page); } catch { text = page.Text; }
            if (!string.IsNullOrWhiteSpace(text)) any = true;
            if (i > 0) w.Write(Environment.NewLine + Environment.NewLine);
            w.Write(text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
            progress?.Invoke(++i / (double)n);
        }
        if (!any) throw new UserError(Loc.T("err.pdfNoText"));
    }

    // ---------------- image → PDF ----------------
    public static void ImagesToPdf(IEnumerable<SKBitmap> images, Options o, string outPath)
    {
        using var doc = new PdfDocument();
        foreach (var bmp in images) AddImagePage(doc, bmp, o);
        doc.Save(outPath);
    }

    public static void AddImagePage(PdfDocument doc, SKBitmap bmp, Options o)
    {
        // photos are embedded as JPG (small), transparent ones as PNG
        bool alpha = false;
        if (bmp.AlphaType != SKAlphaType.Opaque)
        {
            var span = bmp.GetPixelSpan();
            for (int i = 3; i < span.Length; i += 4 * 11) if (span[i] != 255) { alpha = true; break; }
        }
        var ms = new MemoryStream();
        using (var img = SKImage.FromBitmap(bmp))
        using (var data = img.Encode(alpha ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, new[] { 75, 85, 92, 97 }[o.Quality]))
            data.SaveTo(ms);
        ms.Position = 0;
        using var ximg = XImage.FromStream(ms);
        var page = doc.AddPage();
        double iw = bmp.Width * 72.0 / 150, ih = bmp.Height * 72.0 / 150;   // assume 150 dpi
        if (o.PdfA4)
        {
            bool land = bmp.Width > bmp.Height;
            page.Width = XUnit.FromMillimeter(land ? 297 : 210);
            page.Height = XUnit.FromMillimeter(land ? 210 : 297);
            double m = XUnit.FromMillimeter(10).Point;
            double pw = page.Width.Point - 2 * m, ph = page.Height.Point - 2 * m;
            double k = Math.Min(pw / bmp.Width, ph / bmp.Height);
            iw = bmp.Width * k; ih = bmp.Height * k;
            using var g = XGraphics.FromPdfPage(page);
            g.DrawImage(ximg, (page.Width.Point - iw) / 2, (page.Height.Point - ih) / 2, iw, ih);
        }
        else
        {
            page.Width = XUnit.FromPoint(iw); page.Height = XUnit.FromPoint(ih);
            using var g = XGraphics.FromPdfPage(page);
            g.DrawImage(ximg, 0, 0, iw, ih);
        }
    }
}
