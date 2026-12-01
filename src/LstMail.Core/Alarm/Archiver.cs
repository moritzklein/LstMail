using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;

namespace LstMail.Core.Alarm;

/// <summary>Verschiebt aeltere Alarmdepeschen aus dem Ablageordner in das Archiv.</summary>
public sealed class Archiver
{
    private readonly IAppLog _log;
    private readonly HashSet<string> _reportedFailures = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastFolderError;

    public Archiver(IAppLog log) => _log = log;

    /// <summary>Fuehrt einen Archivierungslauf aus und liefert die Anzahl verschobener Dateien.</summary>
    public int Run(StorageSettings settings, DateTime nowUtc)
    {
        if (!settings.ArchiveEnabled || string.IsNullOrWhiteSpace(settings.ArchiveFolder) ||
            string.IsNullOrWhiteSpace(settings.AlarmFolder))
            return 0;
        if (AppConfig.PathsEqual(settings.AlarmFolder, settings.ArchiveFolder))
            return 0;
        if (!Directory.Exists(settings.AlarmFolder))
            return 0;

        var cutoff = nowUtc - TimeSpan.FromHours(settings.ArchiveAfterHours);
        string[] candidates;
        try
        {
            // Nur die oberste Ebene: der Archivordner darf ein Unterordner sein.
            candidates = Directory.GetFiles(settings.AlarmFolder, "*.pdf", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFolderError($"Der Ablageordner \"{settings.AlarmFolder}\" kann nicht gelesen werden.", ex);
            return 0;
        }

        var moved = new List<string>();
        foreach (var file in candidates)
        {
            DateTime lastWrite;
            try
            {
                lastWrite = File.GetLastWriteTimeUtc(file);
            }
            catch
            {
                continue;
            }
            if (lastWrite > cutoff)
                continue;

            try
            {
                Directory.CreateDirectory(settings.ArchiveFolder);
                var name = Path.GetFileNameWithoutExtension(file);
                var target = AlarmFileStore.GetUniquePath(settings.ArchiveFolder, name, Path.GetExtension(file));
                File.Move(file, target);
                moved.Add(Path.GetFileName(file));
                _reportedFailures.Remove(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // z. B. Datei gerade in einem Anzeigeprogramm geoeffnet -> beim naechsten Lauf erneut versuchen
                if (_reportedFailures.Add(file))
                {
                    _log.Warning(EventIds.ArchiveFailed,
                        $"Die Alarmdepesche \"{file}\" konnte nicht ins Archiv \"{settings.ArchiveFolder}\" verschoben werden. " +
                        $"Es wird später erneut versucht.\n\n{EventLogWriter.Describe(ex)}");
                }
            }
        }

        _lastFolderError = null;
        if (moved.Count > 0)
        {
            _log.Info(EventIds.ArchiveMoved,
                $"{moved.Count} Alarmdepesche(n) älter als {settings.ArchiveAfterHours} h ins Archiv \"{settings.ArchiveFolder}\" verschoben:\n" +
                string.Join("\n", moved));
        }
        return moved.Count;
    }

    private void LogFolderError(string message, Exception ex)
    {
        if (_lastFolderError == message)
            return;
        _lastFolderError = message;
        _log.Warning(EventIds.ArchiveFailed, message + "\n\n" + EventLogWriter.Describe(ex));
    }
}
