using System.Text.Json.Serialization;

namespace LstMail.Core.Configuration;

public enum MailProtocol
{
    Imap,
    Pop3,
}

public enum MailSecurity
{
    /// <summary>SSL/TLS direkt beim Verbindungsaufbau (IMAPS 993, POP3S 995).</summary>
    SslOnConnect,
    /// <summary>Unverschluesselt verbinden, dann per STARTTLS verschluesseln (143/110).</summary>
    StartTls,
    /// <summary>MailKit entscheidet anhand des Ports.</summary>
    Auto,
    /// <summary>Keine Verschluesselung (nicht empfohlen).</summary>
    None,
}

public sealed class MailboxSettings
{
    public MailProtocol Protocol { get; set; } = MailProtocol.Imap;
    public string Host { get; set; } = "";
    public int Port { get; set; } = 993;
    public MailSecurity Security { get; set; } = MailSecurity.SslOnConnect;
    public string UserName { get; set; } = "";

    /// <summary>Klartext-Passwort, nur im Speicher. Auf der Platte steht <see cref="PasswordEncrypted"/>.</summary>
    [JsonIgnore]
    public string Password { get; set; } = "";

    public string? PasswordEncrypted { get; set; }

    /// <summary>IMAP-Ordner, der ueberwacht wird.</summary>
    public string Folder { get; set; } = "INBOX";

    /// <summary>IMAP IDLE (Push) verwenden, sofern der Server es unterstuetzt.</summary>
    public bool UseIdle { get; set; } = true;

    /// <summary>Abrufintervall in Sekunden fuer POP3 bzw. IMAP ohne IDLE.</summary>
    public int PollIntervalSeconds { get; set; } = 30;

    /// <summary>Ungueltige/selbstsignierte Serverzertifikate akzeptieren (nur fuer interne Server).</summary>
    public bool AcceptInvalidCertificates { get; set; }

    public static int DefaultPort(MailProtocol protocol, MailSecurity security) => (protocol, security) switch
    {
        (MailProtocol.Imap, MailSecurity.SslOnConnect) => 993,
        (MailProtocol.Imap, _) => 143,
        (MailProtocol.Pop3, MailSecurity.SslOnConnect) => 995,
        (MailProtocol.Pop3, _) => 110,
        _ => 993,
    };
}

public sealed class AlarmSettings
{
    /// <summary>Vertrauenswuerdige Absender: vollstaendige Adresse oder "@domain.de".</summary>
    public List<string> TrustedSenders { get; set; } = new();

    [JsonIgnore]
    public string ZipPassword { get; set; } = "";

    public string? ZipPasswordEncrypted { get; set; }

    /// <summary>
    /// Alarm-Mails, die aelter sind (z. B. nach PC-Neustart), werden abgelegt, aber nicht gedruckt.
    /// 0 = immer drucken.
    /// </summary>
    public int MaxAlarmAgeMinutes { get; set; } = 60;

    /// <summary>Mails von nicht vertrauenswuerdigen Absendern loeschen (sonst bleiben sie unberuehrt).</summary>
    public bool DeleteForeignMails { get; set; }
}

public sealed class PrinterTarget
{
    public bool Enabled { get; set; } = true;
    public string PrinterName { get; set; } = "";
    public int Copies { get; set; } = 1;

    public PrinterTarget Clone() => new() { Enabled = Enabled, PrinterName = PrinterName, Copies = Copies };
}

public sealed class StorageSettings
{
    public string AlarmFolder { get; set; } = AppPaths.DefaultAlarmFolder;
    public bool ArchiveEnabled { get; set; } = true;
    public int ArchiveAfterHours { get; set; } = 24;
    public string ArchiveFolder { get; set; } = Path.Combine(AppPaths.DefaultAlarmFolder, "Archiv");
}

public sealed class GeneralSettings
{
    /// <summary>Standby/Ruhezustand des PCs verhindern, damit Alarm-Mails jederzeit empfangen werden.</summary>
    public bool PreventStandby { get; set; } = true;
}

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 1;
    public MailboxSettings Mailbox { get; set; } = new();
    public AlarmSettings Alarm { get; set; } = new();
    public List<PrinterTarget> Printers { get; set; } = new();
    public StorageSettings Storage { get; set; } = new();
    public GeneralSettings General { get; set; } = new();

    /// <summary>Mindestangaben fuer den Mail-Empfang vorhanden?</summary>
    [JsonIgnore]
    public bool IsMailConfigured =>
        !string.IsNullOrWhiteSpace(Mailbox.Host) &&
        !string.IsNullOrWhiteSpace(Mailbox.UserName) &&
        Alarm.TrustedSenders.Any(s => !string.IsNullOrWhiteSpace(s));

    /// <summary>Prueft die Konfiguration und liefert eine Liste von Problemen (leer = ok).</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Mailbox.Host)) problems.Add("Kein Mailserver angegeben.");
        if (Mailbox.Port is < 1 or > 65535) problems.Add("Ungültiger Port.");
        if (string.IsNullOrWhiteSpace(Mailbox.UserName)) problems.Add("Kein Benutzername für das Postfach angegeben.");
        if (string.IsNullOrEmpty(Mailbox.Password)) problems.Add("Kein Passwort für das Postfach angegeben.");
        if (!Alarm.TrustedSenders.Any(s => !string.IsNullOrWhiteSpace(s)))
            problems.Add("Keine vertrauenswürdige Absender-Adresse angegeben.");
        if (string.IsNullOrEmpty(Alarm.ZipPassword)) problems.Add("Kein ZIP-Passwort angegeben.");
        if (string.IsNullOrWhiteSpace(Storage.AlarmFolder)) problems.Add("Kein Ablageordner angegeben.");
        if (Storage.ArchiveEnabled)
        {
            if (string.IsNullOrWhiteSpace(Storage.ArchiveFolder))
                problems.Add("Kein Archivordner angegeben.");
            else if (PathsEqual(Storage.ArchiveFolder, Storage.AlarmFolder))
                problems.Add("Archivordner und Ablageordner dürfen nicht identisch sein.");
            if (Storage.ArchiveAfterHours < 1) problems.Add("Ungültige Archivierungsdauer.");
        }
        if (!Printers.Any(p => p.Enabled && !string.IsNullOrWhiteSpace(p.PrinterName)))
            problems.Add("Kein aktiver Drucker konfiguriert.");
        if (Printers.Any(p => p.Copies is < 1 or > 99))
            problems.Add("Die Anzahl der Ausdrucke muss zwischen 1 und 99 liegen.");
        return problems;
    }

    internal static bool PathsEqual(string a, string b)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
