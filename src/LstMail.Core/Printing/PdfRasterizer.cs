using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LstMail.Core.Printing;

/// <summary>Eine gerenderte PDF-Seite.</summary>
public sealed class RenderedPage : IDisposable
{
    public RenderedPage(Bitmap image, float widthPoints, float heightPoints)
    {
        Image = image;
        WidthPoints = widthPoints;
        HeightPoints = heightPoints;
    }

    public Bitmap Image { get; }

    /// <summary>Seitenbreite in PDF-Punkten (1/72 Zoll).</summary>
    public float WidthPoints { get; }

    public float HeightPoints { get; }

    public bool IsLandscape => WidthPoints > HeightPoints;

    public void Dispose() => Image.Dispose();
}

public sealed class RenderedDocument : IDisposable
{
    public RenderedDocument(List<RenderedPage> pages) => Pages = pages;

    public List<RenderedPage> Pages { get; }

    public void Dispose()
    {
        foreach (var page in Pages)
            page.Dispose();
        Pages.Clear();
    }
}

public sealed class PdfRenderException : Exception
{
    public PdfRenderException(string message) : base(message)
    {
    }
}

/// <summary>Rendert PDF-Seiten mit PDFium in Bitmaps (fuer den Ausdruck ueber GDI+).</summary>
public static class PdfRasterizer
{
    public const int DefaultDpi = 300;
    private const int MaxPixels = 12000;

    public static RenderedDocument Render(byte[] pdf, int dpi = DefaultDpi)
    {
        PdfiumNative.EnsureInitialized();
        var pages = new List<RenderedPage>();
        var handle = GCHandle.Alloc(pdf, GCHandleType.Pinned);
        try
        {
            lock (PdfiumNative.Sync)
            {
                var document = PdfiumNative.FPDF_LoadMemDocument(handle.AddrOfPinnedObject(), pdf.Length, IntPtr.Zero);
                if (document == IntPtr.Zero)
                {
                    var error = PdfiumNative.FPDF_GetLastError();
                    throw new PdfRenderException("Das PDF konnte nicht geöffnet werden: " + PdfiumNative.DescribeError(error));
                }

                try
                {
                    var count = PdfiumNative.FPDF_GetPageCount(document);
                    if (count <= 0)
                        throw new PdfRenderException("Das PDF enthält keine Seiten.");
                    for (var i = 0; i < count; i++)
                        pages.Add(RenderPage(document, i, dpi));
                }
                finally
                {
                    PdfiumNative.FPDF_CloseDocument(document);
                }
            }
            return new RenderedDocument(pages);
        }
        catch
        {
            foreach (var page in pages)
                page.Dispose();
            throw;
        }
        finally
        {
            handle.Free();
        }
    }

    private static RenderedPage RenderPage(IntPtr document, int index, int dpi)
    {
        var page = PdfiumNative.FPDF_LoadPage(document, index);
        if (page == IntPtr.Zero)
            throw new PdfRenderException($"Seite {index + 1} konnte nicht geladen werden.");
        try
        {
            var widthPt = PdfiumNative.FPDF_GetPageWidthF(page);
            var heightPt = PdfiumNative.FPDF_GetPageHeightF(page);
            if (widthPt <= 0 || heightPt <= 0)
                throw new PdfRenderException($"Seite {index + 1} hat eine ungültige Größe.");

            // Sehr grosse Seiten (z. B. Plaene) begrenzen, damit der Speicher reicht.
            var scale = dpi / 72.0;
            var longest = Math.Max(widthPt, heightPt) * scale;
            if (longest > MaxPixels)
                scale *= MaxPixels / longest;

            var width = Math.Max(1, (int)Math.Round(widthPt * scale));
            var height = Math.Max(1, (int)Math.Round(heightPt * scale));

            var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            var horizontalDpi = (float)(width / (widthPt / 72.0));
            bitmap.SetResolution(horizontalDpi, horizontalDpi);
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
            try
            {
                var pdfBitmap = PdfiumNative.FPDFBitmap_CreateEx(width, height, PdfiumNative.FPDFBitmap_BGR, data.Scan0, data.Stride);
                if (pdfBitmap == IntPtr.Zero)
                    throw new PdfRenderException("Zu wenig Speicher zum Rendern der Seite.");
                try
                {
                    PdfiumNative.FPDFBitmap_FillRect(pdfBitmap, 0, 0, width, height, 0xFFFFFFFF);
                    PdfiumNative.FPDF_RenderPageBitmap(pdfBitmap, page, 0, 0, width, height, 0,
                        PdfiumNative.FPDF_ANNOT | PdfiumNative.FPDF_PRINTING);
                }
                finally
                {
                    PdfiumNative.FPDFBitmap_Destroy(pdfBitmap);
                }
            }
            catch
            {
                bitmap.UnlockBits(data);
                bitmap.Dispose();
                throw;
            }
            bitmap.UnlockBits(data);
            return new RenderedPage(bitmap, widthPt, heightPt);
        }
        finally
        {
            PdfiumNative.FPDF_ClosePage(page);
        }
    }

    /// <summary>Anzahl der Seiten (zur Pruefung, ob ein PDF lesbar ist).</summary>
    public static int CountPages(byte[] pdf)
    {
        using var doc = Render(pdf, 10);
        return doc.Pages.Count;
    }
}
