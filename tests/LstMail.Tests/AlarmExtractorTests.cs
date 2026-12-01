using LstMail.Core.Alarm;

namespace LstMail.Tests;

public class AlarmExtractorTests
{
    private const string Password = "Geheim!2026";

    [Theory]
    [InlineData(256)]
    [InlineData(128)]
    [InlineData(0)] // ZipCrypto
    public void Extracts_pdf_from_encrypted_zip(int aesKeySize)
    {
        var pdf = TestHelpers.SamplePdf();
        var zip = TestHelpers.CreateZip(new[] { ("Einsatz 4711.pdf", pdf) }, Password, aesKeySize);
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("depesche.zip", zip, "application/zip"));

        var docs = AlarmExtractor.Extract(mail, Password);

        var doc = Assert.Single(docs);
        Assert.Equal("Einsatz 4711.pdf", doc.FileName);
        Assert.Equal(pdf, doc.Content);
    }

    [Fact]
    public void Detects_zip_by_extension_with_octet_stream()
    {
        var zip = TestHelpers.CreateZip(new[] { ("a.pdf", TestHelpers.SamplePdf()) }, Password);
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("ALARM.ZIP", zip, "application/octet-stream"));
        Assert.Single(AlarmExtractor.Extract(mail, Password));
    }

    [Fact]
    public void Rejects_mail_without_zip()
    {
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("depesche.pdf", TestHelpers.SamplePdf(), "application/pdf"));
        var ex = Assert.Throws<AlarmRejectedException>(() => AlarmExtractor.Extract(mail, Password));
        Assert.Equal(AlarmRejectReason.NoZipAttachment, ex.Reason);
    }

    [Fact]
    public void Rejects_unencrypted_zip()
    {
        var zip = TestHelpers.CreateZip(new[] { ("a.pdf", TestHelpers.SamplePdf()) }, password: null);
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("depesche.zip", zip, "application/zip"));
        var ex = Assert.Throws<AlarmRejectedException>(() => AlarmExtractor.Extract(mail, Password));
        Assert.Equal(AlarmRejectReason.ZipNotEncrypted, ex.Reason);
    }

    [Theory]
    [InlineData(256)]
    [InlineData(0)]
    public void Rejects_wrong_password(int aesKeySize)
    {
        var zip = TestHelpers.CreateZip(new[] { ("a.pdf", TestHelpers.SamplePdf()) }, Password, aesKeySize);
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("depesche.zip", zip, "application/zip"));
        var ex = Assert.Throws<AlarmRejectedException>(() => AlarmExtractor.Extract(mail, "falsch"));
        Assert.Equal(AlarmRejectReason.WrongPassword, ex.Reason);
    }

    [Fact]
    public void Rejects_zip_without_pdf()
    {
        var zip = TestHelpers.CreateZip(new[] { ("info.txt", "hallo"u8.ToArray()) }, Password);
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("depesche.zip", zip, "application/zip"));
        var ex = Assert.Throws<AlarmRejectedException>(() => AlarmExtractor.Extract(mail, Password));
        Assert.Equal(AlarmRejectReason.NoPdfInZip, ex.Reason);
    }

    [Fact]
    public void Rejects_corrupt_zip()
    {
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("depesche.zip", "kein zip"u8.ToArray(), "application/zip"));
        var ex = Assert.Throws<AlarmRejectedException>(() => AlarmExtractor.Extract(mail, Password));
        Assert.Equal(AlarmRejectReason.InvalidZip, ex.Reason);
    }

    [Fact]
    public void Extracts_multiple_pdfs_and_sanitizes_names()
    {
        var zip = TestHelpers.CreateZip(new[]
        {
            ("sub/../Depesche:1.pdf", TestHelpers.SamplePdf()),
            ("Karte.PDF", TestHelpers.SamplePdf()),
        }, Password);
        var mail = TestHelpers.CreateMail("alarm@leitstelle.example", ("depesche.zip", zip, "application/zip"));
        var docs = AlarmExtractor.Extract(mail, Password);
        Assert.Equal(2, docs.Count);
        Assert.DoesNotContain(docs, d => d.FileName.Contains(':') || d.FileName.Contains('/'));
    }
}
