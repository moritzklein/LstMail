// Hilfsprogramm fuer den Ende-zu-Ende-Test von LstMail.
//
//   MailFactory config <datenverzeichnis> <pop3-port> <ablageordner>
//       schreibt eine Testkonfiguration (POP3 auf 127.0.0.1, ohne Drucker) ueber den echten ConfigStore
//   MailFactory mail <maildir> <art> [dateiname]
//       erzeugt eine Test-Mail (.eml). Arten: alarm, nozip, unencrypted, wrongpw, foreign, old
//
// Alle Zugangsdaten hier sind erfunden und nur fuer den lokalen Testserver gedacht.
using ICSharpCode.SharpZipLib.Zip;
using LstMail.Core.Configuration;
using LstMail.Core.Printing;
using MimeKit;

const string TrustedSender = "alarmierung@ils-test.example";
const string ZipPassword = "Zip-Test-2026";

if (args.Length < 2)
{
    Console.Error.WriteLine("Aufruf: MailFactory config <datenverzeichnis> <port> <ablage> | mail <maildir> <art> [datei]");
    return 2;
}

switch (args[0])
{
    case "config":
        return WriteConfig(args[1], int.Parse(args[2]), args[3]);
    case "mail":
        return WriteMail(args[1], args[2], args.Length > 3 ? args[3] : null);
    default:
        Console.Error.WriteLine($"Unbekannter Befehl {args[0]}");
        return 2;
}

static int WriteConfig(string dataDir, int port, string alarmFolder)
{
    Environment.SetEnvironmentVariable("LSTMAIL_DATA", dataDir);
    var config = new AppConfig();
    config.Mailbox.Protocol = MailProtocol.Pop3;
    config.Mailbox.Host = "127.0.0.1";
    config.Mailbox.Port = port;
    config.Mailbox.Security = MailSecurity.None;
    config.Mailbox.UserName = "test";
    config.Mailbox.Password = "test";
    config.Mailbox.PollIntervalSeconds = 10;
    config.Alarm.TrustedSenders = new List<string> { TrustedSender };
    config.Alarm.ZipPassword = ZipPassword;
    config.Alarm.MaxAlarmAgeMinutes = 60;
    config.Storage.AlarmFolder = alarmFolder;
    config.Storage.ArchiveEnabled = true;
    config.Storage.ArchiveAfterHours = 12;
    config.Storage.ArchiveFolder = Path.Combine(alarmFolder, "Archiv");
    config.General.PreventStandby = false;
    new ConfigStore(Path.Combine(dataDir, "config.json")).Save(config);
    Console.WriteLine($"Testkonfiguration geschrieben: {dataDir}");
    return 0;
}

static int WriteMail(string dir, string kind, string? fileName)
{
    var message = new MimeMessage();
    message.To.Add(MailboxAddress.Parse("test@localhost"));
    message.Date = DateTimeOffset.Now;
    var body = new BodyBuilder { TextBody = $"Test-Alarmierung fuer LstMail ({kind})" };
    var trusted = new MailboxAddress("ILS Test", TrustedSender);

    switch (kind)
    {
        case "alarm":
            message.From.Add(trusted);
            message.Subject = "ALARM Einsatz 4711 - B3 Brand Wohnhaus";
            body.Attachments.Add("Alarm_4711.zip", Zip(ZipPassword, kind), new ContentType("application", "zip"));
            break;
        case "nozip":
            message.From.Add(trusted);
            message.Subject = "ALARM ohne Anhang";
            break;
        case "unencrypted":
            message.From.Add(trusted);
            message.Subject = "ALARM mit unverschluesseltem ZIP";
            body.Attachments.Add("Alarm.zip", Zip(null, kind), new ContentType("application", "zip"));
            break;
        case "wrongpw":
            message.From.Add(trusted);
            message.Subject = "ALARM mit falschem ZIP-Passwort";
            body.Attachments.Add("Alarm.zip", Zip("ein-anderes-passwort", kind), new ContentType("application", "zip"));
            break;
        case "foreign":
            message.From.Add(new MailboxAddress("Werbung", "newsletter@spam.example"));
            message.Subject = "Newsletter";
            body.Attachments.Add("Alarm.zip", Zip(ZipPassword, kind), new ContentType("application", "zip"));
            break;
        case "old":
            message.From.Add(trusted);
            message.Subject = "Bereits vorhandene Mail vor der Erstverbindung";
            body.Attachments.Add("Alt.zip", Zip(ZipPassword, kind), new ContentType("application", "zip"));
            break;
        default:
            Console.Error.WriteLine($"Unbekannte Mail-Art {kind}");
            return 2;
    }

    message.Body = body.ToMessageBody();
    Directory.CreateDirectory(dir);
    fileName ??= $"{DateTime.Now:HHmmssfff}-{kind}.eml";
    var temp = Path.Combine(dir, fileName + ".tmp");
    message.WriteTo(temp);
    File.Move(temp, Path.Combine(dir, fileName), overwrite: true);
    Console.WriteLine($"{fileName}: {message.Subject}");
    return 0;
}

static byte[] Zip(string? password, string kind)
{
    var pdf = TestPdf.Create("ALARMDEPESCHE (Test)", 1, "E2E-Test " + kind);
    using var ms = new MemoryStream();
    using (var zip = new ZipOutputStream(ms) { IsStreamOwner = false })
    {
        if (password != null)
            zip.Password = password;
        var entry = new ZipEntry("Einsatz_4711.pdf") { DateTime = DateTime.Now, Size = pdf.Length };
        if (password != null)
            entry.AESKeySize = 256;
        zip.PutNextEntry(entry);
        zip.Write(pdf, 0, pdf.Length);
        zip.CloseEntry();
        zip.Finish();
    }
    return ms.ToArray();
}
