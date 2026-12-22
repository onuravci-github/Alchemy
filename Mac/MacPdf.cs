using System.Runtime.InteropServices;
using SkiaSharp;

namespace Alchemy;

/// <summary>PDF pages to images with PDFium (the PDF engine of Chrome). The Windows counterpart uses the system's engine: Engines\PdfEngine.Windows.cs.</summary>
public static partial class PdfEngine
{
    const string Lib = "pdfium";
    [DllImport(Lib)] static extern void FPDF_InitLibrary();
    [DllImport(Lib)] static extern IntPtr FPDF_LoadDocument([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr password);
    [DllImport(Lib)] static extern CULong FPDF_GetLastError();
    [DllImport(Lib)] static extern int FPDF_GetPageCount(IntPtr doc);
    [DllImport(Lib)] static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
    [DllImport(Lib)] static extern float FPDF_GetPageWidthF(IntPtr page);
    [DllImport(Lib)] static extern float FPDF_GetPageHeightF(IntPtr page);
    [DllImport(Lib)] static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr firstScan, int stride);
    [DllImport(Lib)] static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    [DllImport(Lib)] static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int width, int height, int rotate, int flags);
    [DllImport(Lib)] static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Lib)] static extern void FPDF_CloseDocument(IntPtr doc);

    static readonly object _pdfium = new();   // PDFium works on one thread at a time
    static bool _ready;

    /// <summary>Renders page by page; hands an SKBitmap per page to the callback (the callback takes ownership).</summary>
    public static void RenderPages(string pdf, int dpi, Action<int, int, SKBitmap> page)
    {
        IntPtr doc; int n;
        lock (_pdfium)
        {
            if (!_ready) { FPDF_InitLibrary(); _ready = true; }
            doc = FPDF_LoadDocument(Path.GetFullPath(pdf), IntPtr.Zero);
            if (doc == IntPtr.Zero) throw new UserError(Loc.T(FPDF_GetLastError().Value == 4 /* password */ ? "err.pdfEncrypted" : "err.pdfOpen"));
            n = FPDF_GetPageCount(doc);
        }
        try { for (int i = 0; i < n; i++) page(i, n, RenderPage(doc, i, dpi / 72.0, 0)); }
        finally { lock (_pdfium) FPDF_CloseDocument(doc); }
    }

    /// <summary>The first page, small, for the list; null if it can't be drawn.</summary>
    public static SKBitmap FirstPage(string pdf, int side)
    {
        lock (_pdfium)
        {
            if (!_ready) { FPDF_InitLibrary(); _ready = true; }
            var doc = FPDF_LoadDocument(Path.GetFullPath(pdf), IntPtr.Zero);
            if (doc == IntPtr.Zero) return null;
            try { return FPDF_GetPageCount(doc) > 0 ? RenderPage(doc, 0, 0, side) : null; }
            catch (UserError) { return null; }
            finally { FPDF_CloseDocument(doc); }
        }
    }

    static SKBitmap RenderPage(IntPtr doc, int index, double scale, int side)
    {
        lock (_pdfium)
        {
            var p = FPDF_LoadPage(doc, index);
            if (p == IntPtr.Zero) throw new UserError(Loc.T("err.pageRender"));
            try
            {
                double pw = FPDF_GetPageWidthF(p), ph = FPDF_GetPageHeightF(p);
                if (side > 0) scale = side / Math.Max(1, Math.Max(pw, ph));
                // limit for very large pages (posters)
                if (pw * scale * ph * scale > 120_000_000) scale = Math.Sqrt(120_000_000 / (pw * ph));
                int w = (int)Math.Max(1, Math.Round(pw * scale)), h = (int)Math.Max(1, Math.Round(ph * scale));
                var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
                bmp.Erase(SKColors.White);
                var target = FPDFBitmap_CreateEx(w, h, 4 /* BGRA */, bmp.GetPixels(), bmp.RowBytes);
                if (target == IntPtr.Zero) { bmp.Dispose(); throw new UserError(Loc.T("err.pageRender")); }
                try { FPDF_RenderPageBitmap(target, p, 0, 0, w, h, 0, 1 /* notes and form fields too */); }
                finally { FPDFBitmap_Destroy(target); }
                return bmp;
            }
            finally { FPDF_ClosePage(p); }
        }
    }
}
