using System.Runtime.InteropServices;

namespace LstMail.Core.Printing;

/// <summary>Minimale P/Invoke-Anbindung an PDFium (pdfium.dll aus bblanchon.PDFium.Win32).</summary>
internal static partial class PdfiumNative
{
    private const string Lib = "pdfium";

    public const int FPDF_ANNOT = 0x01;
    public const int FPDF_PRINTING = 0x800;
    public const int FPDFBitmap_BGR = 2;
    public const int FPDFBitmap_BGRx = 3;

    /// <summary>PDFium ist nicht threadsicher: alle Aufrufe muessen unter diesem Lock erfolgen.</summary>
    public static readonly Lock Sync = new();

    private static bool _initialized;

    public static void EnsureInitialized()
    {
        lock (Sync)
        {
            if (_initialized)
                return;
            FPDF_InitLibrary();
            _initialized = true;
        }
    }

    [LibraryImport(Lib)]
    private static partial void FPDF_InitLibrary();

    [LibraryImport(Lib)]
    public static partial IntPtr FPDF_LoadMemDocument(IntPtr dataBuf, int size, IntPtr password);

    [LibraryImport(Lib)]
    public static partial uint FPDF_GetLastError();

    [LibraryImport(Lib)]
    public static partial void FPDF_CloseDocument(IntPtr document);

    [LibraryImport(Lib)]
    public static partial int FPDF_GetPageCount(IntPtr document);

    [LibraryImport(Lib)]
    public static partial IntPtr FPDF_LoadPage(IntPtr document, int pageIndex);

    [LibraryImport(Lib)]
    public static partial void FPDF_ClosePage(IntPtr page);

    [LibraryImport(Lib)]
    public static partial float FPDF_GetPageWidthF(IntPtr page);

    [LibraryImport(Lib)]
    public static partial float FPDF_GetPageHeightF(IntPtr page);

    [LibraryImport(Lib)]
    public static partial IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr firstScan, int stride);

    [LibraryImport(Lib)]
    public static partial int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);

    [LibraryImport(Lib)]
    public static partial void FPDFBitmap_Destroy(IntPtr bitmap);

    [LibraryImport(Lib)]
    public static partial void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY,
        int sizeX, int sizeY, int rotate, int flags);

    public static string DescribeError(uint code) => code switch
    {
        0 => "Kein Fehler",
        1 => "Unbekannter Fehler",
        2 => "Datei nicht gefunden oder nicht lesbar",
        3 => "Datei ist kein gültiges PDF oder beschädigt",
        4 => "PDF ist passwortgeschützt",
        5 => "Nicht unterstütztes Sicherheitsschema",
        6 => "Seitenfehler",
        _ => $"Fehlercode {code}",
    };
}
