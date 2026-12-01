namespace LstMail.Core;

/// <summary>Zentrale Namen und Pfade der Anwendung.</summary>
public static class AppPaths
{
    public const string ServiceName = "LstMail";
    public const string ServiceDisplayName = "LstMail - Leitstellen-Mail";
    public const string EventSource = "LstMail";
    public const string EventLogName = "Application";
    public const string PipeName = "LstMail.Control";

    /// <summary>
    /// Datenverzeichnis (Konfiguration, Status). Standard: %ProgramData%\LstMail.
    /// Kann fuer Tests ueber die Umgebungsvariable LSTMAIL_DATA umgelenkt werden.
    /// </summary>
    public static string DataDirectory
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable("LSTMAIL_DATA");
            if (!string.IsNullOrWhiteSpace(overridePath))
                return overridePath;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "LstMail");
        }
    }

    public static string ConfigFile => Path.Combine(DataDirectory, "config.json");
    public static string StateFile => Path.Combine(DataDirectory, "state.json");

    /// <summary>Ablage, falls der konfigurierte Ablageordner nicht erreichbar ist.</summary>
    public static string FallbackFolder => Path.Combine(DataDirectory, "Notablage");

    /// <summary>Temporaerer Austauschordner fuer Testdrucke zwischen Konfig-Tool und Dienst.</summary>
    public static string TestFolder => Path.Combine(DataDirectory, "Test");

    public static string DefaultAlarmFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "Alarmdepeschen");

    public static string ProductVersion =>
        typeof(AppPaths).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion.Split('+')[0]
        ?? typeof(AppPaths).Assembly.GetName().Version?.ToString() ?? "?";
}
