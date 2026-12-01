using ICSharpCode.SharpZipLib.Zip;
using LstMail.Core.Diagnostics;
using LstMail.Core.Printing;
using MimeKit;

namespace LstMail.Tests;

internal static class TestHelpers
{
    public static byte[] SamplePdf() => TestPdf.Create("Testdrucker", 1, "Unit-Test");

    /// <summary>Erzeugt ein ZIP. password == null -> unverschluesselt. aesKeySize 0 = ZipCrypto.</summary>
    public static byte[] CreateZip(IEnumerable<(string Name, byte[] Content)> files, string? password, int aesKeySize = 256)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipOutputStream(ms) { IsStreamOwner = false })
        {
            zip.SetLevel(6);
            if (password != null)
                zip.Password = password;
            foreach (var (name, content) in files)
            {
                var entry = new ZipEntry(name) { DateTime = DateTime.Now, Size = content.Length };
                if (password != null)
                    entry.AESKeySize = aesKeySize;
                zip.PutNextEntry(entry);
                zip.Write(content, 0, content.Length);
                zip.CloseEntry();
            }
            zip.Finish();
        }
        return ms.ToArray();
    }

    public static MimeMessage CreateMail(string from, params (string FileName, byte[] Content, string MimeType)[] attachments)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(from));
        message.To.Add(MailboxAddress.Parse("wache@feuerwehr.example"));
        message.Subject = "Alarmierung Einsatz 4711";
        message.Date = DateTimeOffset.Now;
        var builder = new BodyBuilder { TextBody = "Alarmdepesche im Anhang." };
        foreach (var (fileName, content, mimeType) in attachments)
            builder.Attachments.Add(fileName, content, ContentType.Parse(mimeType));
        message.Body = builder.ToMessageBody();
        return message;
    }
}

internal sealed class RecordingLog : IAppLog
{
    public List<(string Level, int Id, string Message)> Entries { get; } = new();

    public void Info(int eventId, string message) => Entries.Add(("Info", eventId, message));

    public void Warning(int eventId, string message) => Entries.Add(("Warning", eventId, message));

    public void Error(int eventId, string message, Exception? exception = null) => Entries.Add(("Error", eventId, message));

    public bool Has(int id) => Entries.Any(e => e.Id == id);
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lstmail-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch
        {
            // ignorieren
        }
    }
}
