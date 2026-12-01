using System.Text;
using ICSharpCode.SharpZipLib.Checksum;
using ICSharpCode.SharpZipLib.Zip;
using MimeKit;

namespace LstMail.Core.Alarm;

public enum AlarmRejectReason
{
    NoZipAttachment,
    ZipNotEncrypted,
    WrongPassword,
    NoPdfInZip,
    InvalidZip,
    TooLarge,
}

public sealed class AlarmRejectedException : Exception
{
    public AlarmRejectedException(AlarmRejectReason reason, string message, Exception? inner = null)
        : base(message, inner)
    {
        Reason = reason;
    }

    public AlarmRejectReason Reason { get; }
}

/// <summary>Eine aus dem ZIP entpackte Alarmdepesche (PDF).</summary>
public sealed record AlarmDocument(string FileName, byte[] Content, string SourceZip);

/// <summary>Findet ZIP-Anhaenge in einer Mail und entpackt die darin enthaltenen PDF-Dateien.</summary>
public static class AlarmExtractor
{
    public const long MaxEntrySize = 50L * 1024 * 1024;
    public const long MaxTotalSize = 200L * 1024 * 1024;

    private static readonly string[] ZipMimeTypes =
    {
        "application/zip",
        "application/x-zip",
        "application/x-zip-compressed",
    };

    public static IReadOnlyList<MimePart> FindZipAttachments(MimeMessage message) =>
        message.BodyParts.OfType<MimePart>().Where(IsZip).ToList();

    private static bool IsZip(MimePart part)
    {
        var fileName = part.FileName ?? part.ContentType?.Name;
        if (!string.IsNullOrEmpty(fileName) && fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return true;
        var mimeType = part.ContentType?.MimeType;
        return mimeType != null && ZipMimeTypes.Contains(mimeType, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Entpackt alle PDFs aus allen ZIP-Anhaengen der Mail.
    /// </summary>
    /// <exception cref="AlarmRejectedException">Mail ist keine gueltige Alarm-Mail.</exception>
    public static List<AlarmDocument> Extract(MimeMessage message, string password)
    {
        var zips = FindZipAttachments(message);
        if (zips.Count == 0)
        {
            throw new AlarmRejectedException(AlarmRejectReason.NoZipAttachment,
                "Die Mail enthält keinen ZIP-Anhang.");
        }

        var documents = new List<AlarmDocument>();
        foreach (var part in zips)
        {
            var zipName = part.FileName ?? part.ContentType?.Name ?? "anhang.zip";
            using var buffer = new MemoryStream();
            if (part.Content == null)
            {
                throw new AlarmRejectedException(AlarmRejectReason.InvalidZip,
                    $"Der Anhang \"{zipName}\" ist leer.");
            }
            part.Content.DecodeTo(buffer);
            buffer.Position = 0;
            documents.AddRange(ExtractZip(buffer, zipName, password));
        }

        if (documents.Count == 0)
        {
            throw new AlarmRejectedException(AlarmRejectReason.NoPdfInZip,
                "Der ZIP-Anhang enthält keine PDF-Datei.");
        }
        return documents;
    }

    /// <summary>Entpackt die PDFs aus einem passwortgeschuetzten ZIP.</summary>
    public static List<AlarmDocument> ExtractZip(Stream zipStream, string zipName, string password)
    {
        ZipFile zip;
        try
        {
            zip = new ZipFile(zipStream, leaveOpen: true);
        }
        catch (Exception ex) when (ex is ZipException or IOException or ArgumentException)
        {
            throw new AlarmRejectedException(AlarmRejectReason.InvalidZip,
                $"Der Anhang \"{zipName}\" ist keine gültige ZIP-Datei.", ex);
        }

        using (zip)
        {
            var files = zip.Cast<ZipEntry>().Where(e => e.IsFile).ToList();
            if (files.Count == 0)
            {
                throw new AlarmRejectedException(AlarmRejectReason.NoPdfInZip,
                    $"Die ZIP-Datei \"{zipName}\" ist leer.");
            }

            var unencrypted = files.Where(e => !e.IsCrypted).Select(e => e.Name).ToList();
            if (unencrypted.Count > 0)
            {
                throw new AlarmRejectedException(AlarmRejectReason.ZipNotEncrypted,
                    $"Die ZIP-Datei \"{zipName}\" ist nicht passwortgeschützt (unverschlüsselt: {string.Join(", ", unencrypted)}). " +
                    "Aus Sicherheitsgründen werden nur passwortgeschützte Alarmdepeschen verarbeitet.");
            }

            var pdfEntries = files.Where(e => e.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToList();
            if (pdfEntries.Count == 0)
            {
                throw new AlarmRejectedException(AlarmRejectReason.NoPdfInZip,
                    $"Die ZIP-Datei \"{zipName}\" enthält keine PDF-Datei (Inhalt: {string.Join(", ", files.Select(f => f.Name))}).");
            }

            zip.Password = password;
            var result = new List<AlarmDocument>();
            long total = 0;
            foreach (var entry in pdfEntries)
            {
                if (entry.Size > MaxEntrySize)
                {
                    throw new AlarmRejectedException(AlarmRejectReason.TooLarge,
                        $"Die Datei \"{entry.Name}\" ist zu groß ({entry.Size / 1024 / 1024} MB).");
                }

                byte[] content;
                try
                {
                    content = ReadEntry(zip, entry);
                }
                catch (AlarmRejectedException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is ZipException or IOException or InvalidDataException or ICSharpCode.SharpZipLib.SharpZipBaseException)
                {
                    throw new AlarmRejectedException(AlarmRejectReason.WrongPassword,
                        $"Die ZIP-Datei \"{zipName}\" konnte nicht entschlüsselt werden – ZIP-Passwort falsch?", ex);
                }

                total += content.Length;
                if (total > MaxTotalSize)
                {
                    throw new AlarmRejectedException(AlarmRejectReason.TooLarge,
                        $"Der Inhalt der ZIP-Datei \"{zipName}\" ist zu groß.");
                }

                if (!LooksLikePdf(content))
                {
                    // Bei ZipCrypto kann ein falsches Passwort in seltenen Faellen die Pruefung
                    // bestehen und liefert dann "Datenmuell".
                    throw new AlarmRejectedException(AlarmRejectReason.WrongPassword,
                        $"Die Datei \"{entry.Name}\" in \"{zipName}\" ist nach dem Entpacken kein gültiges PDF – ZIP-Passwort falsch?");
                }

                result.Add(new AlarmDocument(SanitizeFileName(Path.GetFileName(entry.Name)), content, zipName));
            }
            return result;
        }
    }

    private static byte[] ReadEntry(ZipFile zip, ZipEntry entry)
    {
        using var input = zip.GetInputStream(entry);
        using var output = new MemoryStream(entry.Size > 0 ? (int)Math.Min(entry.Size, MaxEntrySize) : 64 * 1024);
        var buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            output.Write(buffer, 0, read);
            if (output.Length > MaxEntrySize)
            {
                throw new AlarmRejectedException(AlarmRejectReason.TooLarge,
                    $"Die Datei \"{entry.Name}\" ist zu groß.");
            }
        }
        var data = output.ToArray();

        // CRC pruefen (bei AES-verschluesselten Eintraegen nach AE-2 ist keine CRC vorhanden).
        if (entry.HasCrc && entry.AESKeySize == 0)
        {
            var crc = new Crc32();
            crc.Update(new ArraySegment<byte>(data));
            if (crc.Value != entry.Crc)
                throw new ZipException("CRC-Prüfsumme stimmt nicht.");
        }
        return data;
    }

    public static bool LooksLikePdf(byte[] content)
    {
        var limit = Math.Min(content.Length, 1024);
        var header = Encoding.ASCII.GetBytes("%PDF-");
        for (var i = 0; i + header.Length <= limit; i++)
        {
            if (content.AsSpan(i, header.Length).SequenceEqual(header))
                return true;
        }
        return false;
    }

    public static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            name = "Alarmdepesche.pdf";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(invalid.Contains(c) ? '_' : c);
        var result = sb.ToString().Trim().TrimStart('.');
        if (result.Length == 0)
            result = "Alarmdepesche.pdf";
        if (result.Length > 120)
            result = result[..(120 - 4)] + ".pdf";
        return result;
    }
}
