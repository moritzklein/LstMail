using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LstMail.Core.Configuration;

/// <summary>Lesen und Schreiben der Konfiguration (%ProgramData%\LstMail\config.json).</summary>
public sealed class ConfigStore
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public ConfigStore(string? configFile = null)
    {
        ConfigFile = configFile ?? AppPaths.ConfigFile;
    }

    public string ConfigFile { get; }

    public bool Exists => File.Exists(ConfigFile);

    /// <summary>
    /// Laedt die Konfiguration. Fehlt die Datei, wird eine Standardkonfiguration geliefert.
    /// <paramref name="warnings"/> enthaelt z. B. nicht entschluesselbare Passwoerter.
    /// </summary>
    public AppConfig Load(out List<string> warnings)
    {
        warnings = new List<string>();
        if (!File.Exists(ConfigFile))
            return new AppConfig();

        var json = File.ReadAllText(ConfigFile);
        var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
        config.Mailbox ??= new MailboxSettings();
        config.Alarm ??= new AlarmSettings();
        config.Alarm.TrustedSenders ??= new List<string>();
        config.Printers ??= new List<PrinterTarget>();
        config.Storage ??= new StorageSettings();
        config.General ??= new GeneralSettings();

        if (SecretProtector.TryUnprotect(config.Mailbox.PasswordEncrypted, out var mailPassword))
            config.Mailbox.Password = mailPassword;
        else
            warnings.Add("Das Postfach-Passwort konnte nicht entschlüsselt werden (Konfiguration von einem anderen PC?). Bitte neu eingeben.");

        if (SecretProtector.TryUnprotect(config.Alarm.ZipPasswordEncrypted, out var zipPassword))
            config.Alarm.ZipPassword = zipPassword;
        else
            warnings.Add("Das ZIP-Passwort konnte nicht entschlüsselt werden (Konfiguration von einem anderen PC?). Bitte neu eingeben.");

        return config;
    }

    public AppConfig Load() => Load(out _);

    /// <summary>Speichert die Konfiguration atomar; Passwoerter werden per DPAPI verschluesselt.</summary>
    public void Save(AppConfig config)
    {
        var directory = Path.GetDirectoryName(ConfigFile)!;
        EnsureSecureDirectory(directory);

        config.Mailbox.PasswordEncrypted = SecretProtector.Protect(config.Mailbox.Password);
        config.Alarm.ZipPasswordEncrypted = SecretProtector.Protect(config.Alarm.ZipPassword);
        config.Alarm.TrustedSenders = config.Alarm.TrustedSenders
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var json = JsonSerializer.Serialize(config, JsonOptions);
        var tempFile = ConfigFile + ".tmp";
        File.WriteAllText(tempFile, json);
        File.Move(tempFile, ConfigFile, overwrite: true);
    }

    /// <summary>
    /// Legt das Datenverzeichnis an und beschraenkt den Zugriff auf SYSTEM und Administratoren
    /// (optional zusaetzlich auf ein abweichendes Dienstkonto).
    /// </summary>
    public static void EnsureSecureDirectory(string directory, string? additionalAccount = null)
    {
        var info = Directory.CreateDirectory(directory);
        if (Environment.GetEnvironmentVariable("LSTMAIL_DATA") is { Length: > 0 })
            return; // Testmodus: keine ACL-Aenderung

        try
        {
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            if (!string.IsNullOrWhiteSpace(additionalAccount))
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    new NTAccount(additionalAccount),
                    FileSystemRights.Modify, inherit, PropagationFlags.None, AccessControlType.Allow));
            }
            info.SetAccessControl(security);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or PrivilegeNotHeldException or IdentityNotMappedException or InvalidOperationException)
        {
            // Ohne Administratorrechte (z. B. Entwicklung) bleibt die geerbte ACL bestehen.
        }
    }
}
