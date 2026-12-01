using LstMail.Core.Alarm;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;
using LstMail.Core.Mail;
using LstMail.Core.Printing;

namespace LstMail.Tests;

public class SenderFilterTests
{
    [Theory]
    [InlineData("alarm@leitstelle.example", true)]
    [InlineData("ALARM@Leitstelle.Example", true)]
    [InlineData("other@leitstelle.example", false)]
    [InlineData("irgendwer@ils-nord.example", true)]
    [InlineData("alarm@leitstelle.example.evil", false)]
    [InlineData("", false)]
    public void Matches_addresses_and_domains(string address, bool expected)
    {
        var filter = new SenderFilter(new[] { " alarm@leitstelle.example ", "@ils-nord.example", "" });
        Assert.Equal(expected, filter.IsTrusted(address));
    }
}

public class PdfTests
{
    [Fact]
    public void Test_pdf_is_valid_and_renders()
    {
        var pdf = TestHelpers.SamplePdf();
        Assert.True(AlarmExtractor.LooksLikePdf(pdf));

        using var doc = PdfRasterizer.Render(pdf, 72);
        var page = Assert.Single(doc.Pages);
        Assert.Equal(595, page.WidthPoints, 0);
        Assert.Equal(842, page.HeightPoints, 0);
        Assert.False(page.IsLandscape);

        // Es muss schwarzer Text/Rahmen gerendert worden sein
        var dark = 0;
        for (var y = 0; y < page.Image.Height; y += 2)
        for (var x = 0; x < page.Image.Width; x += 2)
        {
            var c = page.Image.GetPixel(x, y);
            if (c.R < 80 && c.G < 80 && c.B < 80)
                dark++;
        }
        Assert.True(dark > 100, $"Zu wenige dunkle Pixel: {dark}");
    }

    [Fact]
    public void Invalid_pdf_throws()
    {
        Assert.Throws<PdfRenderException>(() => PdfRasterizer.Render("%PDF-1.4 kaputt"u8.ToArray()));
    }
}

public class ArchiverTests
{
    [Fact]
    public void Moves_only_old_pdfs_from_top_level()
    {
        using var dir = new TempDir();
        var archive = Path.Combine(dir.Path, "Archiv");
        Directory.CreateDirectory(archive);
        var now = DateTime.UtcNow;

        var old = Path.Combine(dir.Path, "alt.pdf");
        var fresh = Path.Combine(dir.Path, "neu.pdf");
        var other = Path.Combine(dir.Path, "notiz.txt");
        var inArchive = Path.Combine(archive, "schon-archiviert.pdf");
        foreach (var f in new[] { old, fresh, other, inArchive })
            File.WriteAllText(f, "x");
        File.SetLastWriteTimeUtc(old, now.AddHours(-25));
        File.SetLastWriteTimeUtc(fresh, now.AddHours(-23));
        File.SetLastWriteTimeUtc(other, now.AddHours(-100));
        File.SetLastWriteTimeUtc(inArchive, now.AddHours(-100));

        var log = new RecordingLog();
        var moved = new Archiver(log).Run(new StorageSettings
        {
            AlarmFolder = dir.Path,
            ArchiveEnabled = true,
            ArchiveAfterHours = 24,
            ArchiveFolder = archive,
        }, now);

        Assert.Equal(1, moved);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(Path.Combine(archive, "alt.pdf")));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(inArchive));
        Assert.True(log.Has(EventIds.ArchiveMoved));
    }

    [Fact]
    public void Does_nothing_when_disabled_or_same_folder()
    {
        using var dir = new TempDir();
        var f = Path.Combine(dir.Path, "alt.pdf");
        File.WriteAllText(f, "x");
        File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-5));
        var archiver = new Archiver(new RecordingLog());

        Assert.Equal(0, archiver.Run(new StorageSettings { AlarmFolder = dir.Path, ArchiveEnabled = false, ArchiveFolder = Path.Combine(dir.Path, "A") }, DateTime.UtcNow));
        Assert.Equal(0, archiver.Run(new StorageSettings { AlarmFolder = dir.Path, ArchiveEnabled = true, ArchiveFolder = dir.Path + "\\" }, DateTime.UtcNow));
        Assert.True(File.Exists(f));
    }
}

public class FileStoreTests
{
    [Fact]
    public void Saves_with_timestamp_and_unique_names()
    {
        using var dir = new TempDir();
        var doc = new AlarmDocument("Einsatz.pdf", TestHelpers.SamplePdf(), "a.zip");
        var time = new DateTime(2026, 12, 1, 14, 30, 5);
        var first = AlarmFileStore.Save(doc, dir.Path, time);
        var second = AlarmFileStore.Save(doc, dir.Path, time);
        Assert.Equal("2026-12-01_14-30-05_Einsatz.pdf", Path.GetFileName(first));
        Assert.Equal("2026-12-01_14-30-05_Einsatz_2.pdf", Path.GetFileName(second));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }
}

public class ConfigStoreTests
{
    [Fact]
    public void Roundtrip_encrypts_secrets()
    {
        using var dir = new TempDir();
        Environment.SetEnvironmentVariable("LSTMAIL_DATA", dir.Path);
        try
        {
            var file = Path.Combine(dir.Path, "config.json");
            var store = new ConfigStore(file);
            var config = new AppConfig();
            config.Mailbox.Host = "imap.example";
            config.Mailbox.UserName = "wache";
            config.Mailbox.Password = "MailPass123";
            config.Alarm.ZipPassword = "ZipPass456";
            config.Alarm.TrustedSenders = new List<string> { "alarm@leitstelle.example", " ", "ALARM@leitstelle.example" };
            config.Printers.Add(new PrinterTarget { PrinterName = "Drucker 1", Copies = 3 });
            store.Save(config);

            var json = File.ReadAllText(file);
            Assert.DoesNotContain("MailPass123", json);
            Assert.DoesNotContain("ZipPass456", json);

            var loaded = store.Load(out var warnings);
            Assert.Empty(warnings);
            Assert.Equal("MailPass123", loaded.Mailbox.Password);
            Assert.Equal("ZipPass456", loaded.Alarm.ZipPassword);
            Assert.Single(loaded.Alarm.TrustedSenders);
            Assert.Equal(3, loaded.Printers[0].Copies);
            Assert.True(loaded.IsMailConfigured);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LSTMAIL_DATA", null);
        }
    }

    [Fact]
    public void Validate_reports_missing_values()
    {
        var problems = new AppConfig().Validate();
        Assert.Contains(problems, p => p.Contains("Mailserver"));
        Assert.Contains(problems, p => p.Contains("Drucker"));
    }
}

public class AlarmProcessorTests
{
    private sealed class FakePrinter : IAlarmPrinter
    {
        public List<(string Printer, int Copies)> Jobs { get; } = new();
        public string? FailFor { get; set; }

        public IReadOnlyList<(PrinterTarget Target, Exception? Error)> Print(byte[] pdf, IReadOnlyList<PrinterTarget> targets, string jobName)
        {
            var result = new List<(PrinterTarget, Exception?)>();
            foreach (var t in targets)
            {
                if (t.PrinterName == FailFor)
                {
                    result.Add((t, new PrinterNotFoundException(t.PrinterName)));
                    continue;
                }
                Jobs.Add((t.PrinterName, t.Copies));
                result.Add((t, null));
            }
            return result;
        }
    }

    private static AppConfig Config(string folder) => new()
    {
        Alarm = new AlarmSettings { ZipPassword = "pw", TrustedSenders = new() { "alarm@leitstelle.example" }, MaxAlarmAgeMinutes = 60 },
        Printers = new()
        {
            new PrinterTarget { PrinterName = "A", Copies = 2 },
            new PrinterTarget { PrinterName = "B", Copies = 1 },
            new PrinterTarget { PrinterName = "C", Copies = 5, Enabled = false },
        },
        Storage = new StorageSettings { AlarmFolder = folder },
    };

    [Fact]
    public void Prints_on_all_enabled_printers_saves_and_deletes()
    {
        using var dir = new TempDir();
        var printer = new FakePrinter();
        var log = new RecordingLog();
        var processor = new AlarmProcessor(Config(dir.Path), log, printer);
        var zip = TestHelpers.CreateZip(new[] { ("Depesche.pdf", TestHelpers.SamplePdf()) }, "pw");
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("d.zip", zip, "application/zip"));

        var result = processor.Process(mail, DateTimeOffset.Now);

        Assert.Equal(MailDisposition.Delete, result.Disposition);
        Assert.False(result.Rejected);
        Assert.Equal(new[] { ("A", 2), ("B", 1) }, printer.Jobs);
        Assert.Single(result.SavedFiles);
        Assert.True(File.Exists(result.SavedFiles[0]));
        Assert.True(log.Has(EventIds.AlarmReceived));
        Assert.True(log.Has(EventIds.AlarmPrinted));
        Assert.True(log.Has(EventIds.AlarmSaved));
    }

    [Fact]
    public void Old_alarm_is_saved_but_not_printed()
    {
        using var dir = new TempDir();
        var printer = new FakePrinter();
        var log = new RecordingLog();
        var processor = new AlarmProcessor(Config(dir.Path), log, printer);
        var zip = TestHelpers.CreateZip(new[] { ("Depesche.pdf", TestHelpers.SamplePdf()) }, "pw");
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("d.zip", zip, "application/zip"));

        var result = processor.Process(mail, DateTimeOffset.Now.AddHours(-3));

        Assert.Empty(printer.Jobs);
        Assert.Single(result.SavedFiles);
        Assert.True(log.Has(EventIds.AlarmTooOldNotPrinted));
    }

    [Fact]
    public void Printer_failure_is_logged_as_error()
    {
        using var dir = new TempDir();
        var printer = new FakePrinter { FailFor = "B" };
        var log = new RecordingLog();
        var processor = new AlarmProcessor(Config(dir.Path), log, printer);
        var zip = TestHelpers.CreateZip(new[] { ("Depesche.pdf", TestHelpers.SamplePdf()) }, "pw");
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("d.zip", zip, "application/zip"));

        var result = processor.Process(mail, DateTimeOffset.Now);

        Assert.True(result.Printed);
        Assert.Contains(log.Entries, e => e.Level == "Error" && e.Id == EventIds.PrinterNotFound);
        Assert.Equal(MailDisposition.Delete, result.Disposition);
    }

    [Fact]
    public void Rejected_mail_is_logged_and_deleted()
    {
        using var dir = new TempDir();
        var log = new RecordingLog();
        var processor = new AlarmProcessor(Config(dir.Path), log, new FakePrinter());
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example");

        var result = processor.Process(mail, DateTimeOffset.Now);

        Assert.True(result.Rejected);
        Assert.Equal(MailDisposition.Delete, result.Disposition);
        Assert.Contains(log.Entries, e => e.Level == "Error" && e.Id == EventIds.RejectedNoZip);
    }
}
