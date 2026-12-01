using System.Diagnostics;

namespace LstMail.Core.Diagnostics;

/// <summary>Ereignis-IDs im Windows-Ereignisprotokoll (Anwendung, Quelle "LstMail").</summary>
public static class EventIds
{
    // 1xxx Dienst und Verbindung
    public const int ServiceStarted = 1000;
    public const int ServiceStopped = 1001;
    public const int ConfigurationLoaded = 1002;
    public const int NotConfigured = 1003;
    public const int ConfigurationChanged = 1004;
    public const int ConfigurationError = 1005;
    public const int MailboxConnected = 1100;
    public const int MailboxConnectionFailed = 1101;
    public const int MailboxAuthenticationFailed = 1102;
    public const int MailboxConnectionRestored = 1103;
    public const int MailboxInitialized = 1104;
    public const int MailboxResynchronized = 1105;
    public const int MailDeleteFailed = 1110;

    // 2xxx Alarmverarbeitung
    public const int AlarmReceived = 2000;
    public const int AlarmSaved = 2001;
    public const int AlarmPrinted = 2002;
    public const int AlarmMailDeleted = 2003;
    public const int AlarmTooOldNotPrinted = 2004;
    public const int AlarmSavedToFallback = 2005;
    public const int ForeignSenderIgnored = 2100;
    public const int ForeignSenderDeleted = 2101;

    // 3xxx Fehler bei Alarm-Mails
    public const int RejectedNoZip = 3000;
    public const int RejectedZipNotEncrypted = 3001;
    public const int RejectedWrongPassword = 3002;
    public const int RejectedNoPdf = 3003;
    public const int RejectedInvalidZip = 3004;
    public const int RejectedTooLarge = 3005;
    public const int PrintFailed = 3100;
    public const int PrinterNotFound = 3101;
    public const int NoPrinterConfigured = 3102;
    public const int SaveFailed = 3200;

    // 4xxx Archiv
    public const int ArchiveMoved = 4000;
    public const int ArchiveFailed = 4001;

    // 5xxx Energie
    public const int StandbyPreventionEnabled = 5000;
    public const int StandbyPreventionDisabled = 5001;
    public const int StandbyPreventionFailed = 5002;

    // 6xxx Tests
    public const int TestPrint = 6000;

    // 9xxx Unerwartete Fehler
    public const int UnexpectedError = 9000;
}

public interface IAppLog
{
    void Info(int eventId, string message);
    void Warning(int eventId, string message);
    void Error(int eventId, string message, Exception? exception = null);
}

/// <summary>Schreibt in das Windows-Ereignisprotokoll (und optional zusaetzlich auf die Konsole).</summary>
public sealed class EventLogWriter : IAppLog
{
    private const int MaxMessageLength = 30000;
    private readonly string _source;
    private readonly bool _echoToConsole;
    private bool _eventLogBroken;

    public EventLogWriter(string source = AppPaths.EventSource, bool echoToConsole = false)
    {
        _source = source;
        _echoToConsole = echoToConsole;
    }

    public void Info(int eventId, string message) => Write(EventLogEntryType.Information, eventId, message);

    public void Warning(int eventId, string message) => Write(EventLogEntryType.Warning, eventId, message);

    public void Error(int eventId, string message, Exception? exception = null)
    {
        if (exception != null)
            message += Environment.NewLine + Environment.NewLine + "Details: " + Describe(exception);
        Write(EventLogEntryType.Error, eventId, message);
    }

    public static string Describe(Exception exception)
    {
        var parts = new List<string>();
        for (var ex = exception; ex != null; ex = ex.InnerException)
            parts.Add($"{ex.GetType().Name}: {ex.Message}");
        return string.Join(" --> ", parts);
    }

    private void Write(EventLogEntryType type, int eventId, string message)
    {
        if (message.Length > MaxMessageLength)
            message = message[..MaxMessageLength] + " ...";

        if (_echoToConsole)
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} [{type}] {eventId}: {message}");

        if (_eventLogBroken)
            return;
        try
        {
            EventLog.WriteEntry(_source, message, type, eventId);
        }
        catch (Exception ex)
        {
            // Quelle nicht registriert und keine Rechte zum Anlegen: nur einmal melden.
            _eventLogBroken = true;
            if (_echoToConsole)
                Console.WriteLine($"Ereignisprotokoll nicht verfügbar: {ex.Message}");
        }
    }
}

/// <summary>Begrenzt wiederholte, gleichartige Fehlermeldungen im Ereignisprotokoll.</summary>
public sealed class ErrorThrottle
{
    private readonly TimeSpan _interval;
    private string? _lastKey;
    private DateTime _lastLoggedUtc = DateTime.MinValue;

    public ErrorThrottle(TimeSpan interval) => _interval = interval;

    public bool IsFailing => _lastKey != null;

    /// <summary>True, wenn der Fehler protokolliert werden soll.</summary>
    public bool ShouldLog(string key, DateTime nowUtc)
    {
        if (key != _lastKey || nowUtc - _lastLoggedUtc >= _interval)
        {
            _lastKey = key;
            _lastLoggedUtc = nowUtc;
            return true;
        }
        return false;
    }

    /// <summary>Setzt den Zustand zurueck. Liefert true, wenn vorher ein Fehler bestand.</summary>
    public bool Reset()
    {
        var wasFailing = _lastKey != null;
        _lastKey = null;
        _lastLoggedUtc = DateTime.MinValue;
        return wasFailing;
    }
}
