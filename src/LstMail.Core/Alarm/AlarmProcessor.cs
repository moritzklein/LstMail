using System.Text;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;
using LstMail.Core.Mail;
using LstMail.Core.Printing;
using MimeKit;

namespace LstMail.Core.Alarm;

public enum MailDisposition
{
    /// <summary>Mail vom Server loeschen (verarbeitet oder verworfen).</summary>
    Delete,
    /// <summary>Mail auf dem Server belassen (z. B. PDF konnte nirgends gespeichert werden).</summary>
    Keep,
}

public sealed class AlarmProcessingResult
{
    public MailDisposition Disposition { get; set; }
    public bool Rejected { get; init; }
    public AlarmRejectReason? RejectReason { get; init; }
    public List<string> SavedFiles { get; } = new();
    public bool Printed { get; set; }
}

/// <summary>Abstraktion des Druckens (fuer Tests austauschbar).</summary>
public interface IAlarmPrinter
{
    /// <summary>Druckt ein PDF auf allen Zielen. Liefert je Ziel null (ok) oder den Fehler.</summary>
    IReadOnlyList<(PrinterTarget Target, Exception? Error)> Print(byte[] pdf, IReadOnlyList<PrinterTarget> targets, string jobName);
}

public sealed class GdiAlarmPrinter : IAlarmPrinter
{
    public IReadOnlyList<(PrinterTarget Target, Exception? Error)> Print(byte[] pdf, IReadOnlyList<PrinterTarget> targets, string jobName)
    {
        var results = new List<(PrinterTarget, Exception?)>();
        RenderedDocument rendered;
        try
        {
            rendered = PdfRasterizer.Render(pdf);
        }
        catch (Exception ex)
        {
            foreach (var target in targets)
                results.Add((target, ex));
            return results;
        }

        using (rendered)
        {
            foreach (var target in targets)
            {
                try
                {
                    PdfPrinter.Print(rendered, target.PrinterName, target.Copies, jobName);
                    results.Add((target, null));
                }
                catch (Exception ex)
                {
                    results.Add((target, ex));
                }
            }
        }
        return results;
    }
}

/// <summary>Verarbeitet eine Alarm-Mail: entpacken, drucken, ablegen.</summary>
public sealed class AlarmProcessor
{
    private readonly AppConfig _config;
    private readonly IAppLog _log;
    private readonly IAlarmPrinter _printer;
    private readonly Func<DateTimeOffset> _now;

    public AlarmProcessor(AppConfig config, IAppLog log, IAlarmPrinter printer, Func<DateTimeOffset>? now = null)
    {
        _config = config;
        _log = log;
        _printer = printer;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    public static string Describe(MimeMessage message)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Absender: {SenderFilter.DescribeAddresses(message.From)}");
        sb.AppendLine($"Betreff: {message.Subject}");
        if (message.Date != DateTimeOffset.MinValue)
            sb.AppendLine($"Datum: {message.Date.LocalDateTime:dd.MM.yyyy HH:mm:ss}");
        if (!string.IsNullOrEmpty(message.MessageId))
            sb.Append($"Message-ID: {message.MessageId}");
        return sb.ToString().TrimEnd();
    }

    public AlarmProcessingResult Process(MimeMessage message, DateTimeOffset? receivedAt)
    {
        var info = Describe(message);

        List<AlarmDocument> documents;
        try
        {
            documents = AlarmExtractor.Extract(message, _config.Alarm.ZipPassword);
        }
        catch (AlarmRejectedException ex)
        {
            var details = ex.InnerException != null ? "\n\nTechnische Details: " + EventLogWriter.Describe(ex.InnerException) : "";
            _log.Error(EventIdFor(ex.Reason),
                $"Alarm-Mail verworfen: {ex.Message}\nDie Mail wird vom Server gelöscht.\n\n{info}{details}");
            return new AlarmProcessingResult { Disposition = MailDisposition.Delete, Rejected = true, RejectReason = ex.Reason };
        }

        var now = _now();
        var mailTime = receivedAt ?? (message.Date != DateTimeOffset.MinValue ? message.Date : now);
        if (mailTime > now)
            mailTime = now;

        _log.Info(EventIds.AlarmReceived,
            $"Alarm-Mail empfangen: {documents.Count} Alarmdepesche(n) ({string.Join(", ", documents.Select(d => d.FileName))}).\n\n{info}");

        var result = new AlarmProcessingResult { Disposition = MailDisposition.Keep };

        // 1. Drucken (zeitkritisch, daher zuerst)
        var age = now - mailTime;
        var maxAge = _config.Alarm.MaxAlarmAgeMinutes;
        if (maxAge > 0 && age > TimeSpan.FromMinutes(maxAge))
        {
            _log.Warning(EventIds.AlarmTooOldNotPrinted,
                $"Die Alarm-Mail ist {FormatAge(age)} alt (Grenze: {maxAge} Minuten) und wird daher nicht gedruckt, aber abgelegt.\n\n{info}");
        }
        else
        {
            result.Printed = PrintAll(documents, info);
        }

        // 2. Ablegen
        foreach (var document in documents)
        {
            var saved = SaveDocument(document, mailTime.LocalDateTime, info);
            if (saved != null)
                result.SavedFiles.Add(saved);
        }

        // Mail nur loeschen, wenn jede Depesche irgendwo gesichert ist
        result.Disposition = result.SavedFiles.Count == documents.Count ? MailDisposition.Delete : MailDisposition.Keep;
        return result;
    }

    private bool PrintAll(List<AlarmDocument> documents, string info)
    {
        var targets = _config.Printers
            .Where(p => p.Enabled && !string.IsNullOrWhiteSpace(p.PrinterName))
            .Select(p => p.Clone())
            .ToList();
        if (targets.Count == 0)
        {
            _log.Warning(EventIds.NoPrinterConfigured, $"Es ist kein aktiver Drucker konfiguriert – die Alarmdepesche wird nicht gedruckt.\n\n{info}");
            return false;
        }

        var anySuccess = false;
        foreach (var document in documents)
        {
            var results = _printer.Print(document.Content, targets, $"Alarmdepesche {document.FileName}");
            var ok = results.Where(r => r.Error == null).ToList();
            var failed = results.Where(r => r.Error != null).ToList();
            anySuccess |= ok.Count > 0;

            var sb = new StringBuilder();
            foreach (var (target, _) in ok)
                sb.AppendLine($"OK      {target.PrinterName} ({target.Copies} Exemplar(e))");
            foreach (var (target, error) in failed)
                sb.AppendLine($"FEHLER  {target.PrinterName}: {error!.Message}");

            if (failed.Count == 0)
            {
                _log.Info(EventIds.AlarmPrinted, $"Alarmdepesche \"{document.FileName}\" gedruckt:\n{sb}\n{info}");
            }
            else
            {
                var id = failed.All(f => f.Error is PrinterNotFoundException) ? EventIds.PrinterNotFound : EventIds.PrintFailed;
                _log.Error(id, $"Alarmdepesche \"{document.FileName}\" konnte nicht auf allen Druckern gedruckt werden:\n{sb}\n{info}",
                    failed[0].Error);
            }
        }
        return anySuccess;
    }

    private string? SaveDocument(AlarmDocument document, DateTime alarmTimeLocal, string info)
    {
        try
        {
            var path = AlarmFileStore.Save(document, _config.Storage.AlarmFolder, alarmTimeLocal);
            _log.Info(EventIds.AlarmSaved, $"Alarmdepesche abgelegt: {path}");
            return path;
        }
        catch (Exception ex)
        {
            _log.Error(EventIds.SaveFailed,
                $"Die Alarmdepesche \"{document.FileName}\" konnte nicht im Ablageordner \"{_config.Storage.AlarmFolder}\" gespeichert werden.\n\n{info}", ex);
        }

        try
        {
            var path = AlarmFileStore.Save(document, AppPaths.FallbackFolder, alarmTimeLocal);
            _log.Warning(EventIds.AlarmSavedToFallback, $"Alarmdepesche ersatzweise in der Notablage gespeichert: {path}");
            return path;
        }
        catch (Exception ex)
        {
            _log.Error(EventIds.SaveFailed,
                $"Die Alarmdepesche \"{document.FileName}\" konnte auch nicht in der Notablage gespeichert werden. Die Mail bleibt auf dem Server.", ex);
            return null;
        }
    }

    private static int EventIdFor(AlarmRejectReason reason) => reason switch
    {
        AlarmRejectReason.NoZipAttachment => EventIds.RejectedNoZip,
        AlarmRejectReason.ZipNotEncrypted => EventIds.RejectedZipNotEncrypted,
        AlarmRejectReason.WrongPassword => EventIds.RejectedWrongPassword,
        AlarmRejectReason.NoPdfInZip => EventIds.RejectedNoPdf,
        AlarmRejectReason.InvalidZip => EventIds.RejectedInvalidZip,
        AlarmRejectReason.TooLarge => EventIds.RejectedTooLarge,
        _ => EventIds.UnexpectedError,
    };

    private static string FormatAge(TimeSpan age) =>
        age.TotalHours >= 1 ? $"{age.TotalHours:0.#} Stunden" : $"{age.TotalMinutes:0} Minuten";
}
