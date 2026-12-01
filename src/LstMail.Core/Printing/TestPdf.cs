using System.Globalization;
using System.Text;

namespace LstMail.Core.Printing;

/// <summary>Erzeugt eine einfache Testseite als PDF (ohne externe Bibliothek).</summary>
public static class TestPdf
{
    public static byte[] Create(string printerName, int copyInfo, string? source = null)
    {
        var lines = new List<(string Font, int Size, string Text)>
        {
            ("F1", 30, "TESTDRUCK"),
            ("F1", 20, "KEIN EINSATZ"),
            ("F2", 12, ""),
            ("F2", 12, "LstMail - Leitstellen-Mail"),
            ("F2", 12, ""),
            ("F2", 12, $"Drucker:   {printerName}"),
            ("F2", 12, $"Exemplare: {copyInfo}"),
            ("F2", 12, $"Datum:     {DateTime.Now:dd.MM.yyyy HH:mm:ss}"),
            ("F2", 12, $"Rechner:   {Environment.MachineName}"),
            ("F2", 12, $"Konto:     {Environment.UserDomainName}\\{Environment.UserName}"),
            ("F2", 12, $"Version:   {AppPaths.ProductVersion}"),
        };
        if (!string.IsNullOrEmpty(source))
            lines.Add(("F2", 12, $"Ausgelöst: {source}"));
        lines.Add(("F2", 12, ""));
        lines.Add(("F2", 12, "Wenn Sie diese Seite lesen können, funktioniert der Ausdruck"));
        lines.Add(("F2", 12, "der Alarmdepeschen auf diesem Drucker."));
        lines.Add(("F2", 12, ""));
        lines.Add(("F2", 10, "Umlaute: ÄÖÜ äöü ß"));
        return Build(lines);
    }

    private static byte[] Build(List<(string Font, int Size, string Text)> lines)
    {
        var content = new StringBuilder();
        // Rahmen und diagonale Markierung, damit die Testseite eindeutig erkennbar ist
        content.Append("2 w 0 0 0 RG 28 28 539 786 re S\n");
        content.Append("0.85 g 28 740 539 74 re f 0 g\n");
        var y = 770.0;
        var first = true;
        foreach (var (font, size, text) in lines)
        {
            content.Append(CultureInfo.InvariantCulture, $"BT /{font} {size} Tf 50 {y:0.##} Td ({Escape(text)}) Tj ET\n");
            y -= first ? 40 : size * 1.6;
            first = false;
        }

        var latin1 = Encoding.Latin1;
        var stream = latin1.GetBytes(content.ToString());

        var objects = new List<byte[]>
        {
            latin1.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            latin1.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            latin1.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] " +
                            "/Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 6 0 R >>"),
            latin1.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            latin1.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Concat(latin1.GetBytes($"<< /Length {stream.Length} >>\nstream\n"), stream, latin1.GetBytes("\nendstream")),
        };

        using var output = new MemoryStream();
        void Write(string s)
        {
            var b = latin1.GetBytes(s);
            output.Write(b, 0, b.Length);
        }

        Write("%PDF-1.4\n%âãÏÓ\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            Write($"{i + 1} 0 obj\n");
            output.Write(objects[i], 0, objects[i].Length);
            Write("\nendobj\n");
        }
        var xref = output.Position;
        Write($"xref\n0 {objects.Count + 1}\n");
        Write("0000000000 65535 f \n");
        foreach (var offset in offsets)
            Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    private static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case '(':
                case ')':
                case '\\':
                    sb.Append('\\').Append(c);
                    break;
                default:
                    sb.Append(c <= 'ÿ' ? c : '?');
                    break;
            }
        }
        return sb.ToString();
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var pos = 0;
        foreach (var p in parts)
        {
            Buffer.BlockCopy(p, 0, result, pos, p.Length);
            pos += p.Length;
        }
        return result;
    }
}
