using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;

namespace LstMail.Core.Printing;

public sealed class PrinterNotFoundException : Exception
{
    public PrinterNotFoundException(string printerName)
        : base($"Der Drucker \"{printerName}\" ist nicht installiert oder für dieses Benutzerkonto nicht sichtbar.")
    {
        PrinterName = printerName;
    }

    public string PrinterName { get; }
}

/// <summary>Druckt gerenderte PDF-Seiten ohne Benutzeroberflaeche (auch aus einem Dienst).</summary>
public static class PdfPrinter
{
    public static IReadOnlyList<string> GetInstalledPrinters()
    {
        var list = new List<string>();
        foreach (string name in PrinterSettings.InstalledPrinters)
            list.Add(name);
        list.Sort(StringComparer.CurrentCultureIgnoreCase);
        return list;
    }

    public static string? GetDefaultPrinter()
    {
        var settings = new PrinterSettings();
        return settings.IsValid ? settings.PrinterName : null;
    }

    /// <summary>Rendert und druckt ein PDF auf einem Drucker.</summary>
    public static void Print(byte[] pdf, string printerName, int copies, string jobName)
    {
        using var document = PdfRasterizer.Render(pdf);
        Print(document, printerName, copies, jobName);
    }

    /// <summary>
    /// Druckt ein bereits gerendertes Dokument. Jede Seite wird unter Beibehaltung des
    /// Seitenverhaeltnisses auf den bedruckbaren Bereich eingepasst; die Ausrichtung
    /// (Hoch-/Querformat) folgt der PDF-Seite.
    /// </summary>
    public static void Print(RenderedDocument document, string printerName, int copies, string jobName)
    {
        if (document.Pages.Count == 0)
            throw new PdfRenderException("Das Dokument enthält keine Seiten.");
        copies = Math.Clamp(copies, 1, 99);

        using var printDocument = new PrintDocument();
        printDocument.PrinterSettings.PrinterName = printerName;
        if (!printDocument.PrinterSettings.IsValid)
            throw new PrinterNotFoundException(printerName);

        printDocument.DocumentName = jobName;
        printDocument.PrintController = new StandardPrintController(); // kein Statusdialog (Dienst!)
        printDocument.OriginAtMargins = false;
        printDocument.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

        // Kopien moeglichst vom Treiber erzeugen lassen (kleinerer Spool-Auftrag),
        // sonst Seiten im Auftrag wiederholen.
        var pages = new List<RenderedPage>();
        var driverCopies = copies > 1 && printDocument.PrinterSettings.MaximumCopies >= copies;
        if (driverCopies)
        {
            printDocument.PrinterSettings.Copies = (short)copies;
            printDocument.PrinterSettings.Collate = true;
            pages.AddRange(document.Pages);
        }
        else
        {
            printDocument.PrinterSettings.Copies = 1;
            for (var c = 0; c < copies; c++)
                pages.AddRange(document.Pages);
        }

        var index = 0;
        printDocument.BeginPrint += (_, _) => index = 0;
        printDocument.QueryPageSettings += (_, e) =>
        {
            if (index < pages.Count)
                e.PageSettings.Landscape = pages[index].IsLandscape;
        };
        printDocument.PrintPage += (_, e) =>
        {
            var page = pages[index];
            var graphics = e.Graphics!;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            // Bedruckbarer Bereich in 1/100 Zoll, Ursprung = linke obere Ecke des bedruckbaren Bereichs.
            var area = graphics.VisibleClipBounds;
            var pageWidth = page.WidthPoints / 72f * 100f;
            var pageHeight = page.HeightPoints / 72f * 100f;
            var scale = Math.Min(area.Width / pageWidth, area.Height / pageHeight);
            var width = pageWidth * scale;
            var height = pageHeight * scale;
            var x = area.X + (area.Width - width) / 2f;
            var y = area.Y + (area.Height - height) / 2f;
            graphics.DrawImage(page.Image, new RectangleF(x, y, width, height));

            index++;
            e.HasMorePages = index < pages.Count;
        };

        printDocument.Print();
    }
}
