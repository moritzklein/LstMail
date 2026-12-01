using LstMail.Core.Configuration;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MimeKit;
using MimeKit.Utils;

namespace LstMail.Core.Mail;

public sealed class MailPreview
{
    public string FromAddress { get; init; } = "";
    public string FromDisplay { get; init; } = "";
    public string Subject { get; init; } = "";
    public DateTimeOffset? Date { get; init; }
    public bool? HasZip { get; init; }
    public bool Trusted { get; init; }
}

public sealed class MailTestResult
{
    public bool Success { get; set; }
    public List<string> Log { get; } = new();
    public List<MailPreview> RecentMessages { get; } = new();
}

/// <summary>Testet die Postfach-Verbindung und zeigt die letzten Nachrichten an.</summary>
public static class MailConnectionTester
{
    public static async Task<MailTestResult> TestAsync(MailboxSettings settings, IEnumerable<string> trustedSenders,
        CancellationToken ct, int previewCount = 15)
    {
        var result = new MailTestResult();
        var filter = new SenderFilter(trustedSenders);
        try
        {
            result.Log.Add($"Verbinde mit {settings.Host}:{settings.Port} ({settings.Protocol}, {settings.Security}) ...");
            if (settings.Protocol == MailProtocol.Imap)
                await TestImapAsync(settings, filter, result, previewCount, ct).ConfigureAwait(false);
            else
                await TestPop3Async(settings, filter, result, previewCount, ct).ConfigureAwait(false);
            result.Success = true;
            result.Log.Add("Test erfolgreich.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            result.Log.Add("Test abgebrochen.");
        }
        catch (Exception ex)
        {
            result.Log.Add("FEHLER: " + MailConnector.Explain(ex));
            result.Log.Add("Technische Details: " + Diagnostics.EventLogWriter.Describe(ex));
        }
        return result;
    }

    private static async Task TestImapAsync(MailboxSettings settings, SenderFilter filter, MailTestResult result, int previewCount, CancellationToken ct)
    {
        using var client = await MailConnector.ConnectImapAsync(settings, ct).ConfigureAwait(false);
        result.Log.Add("Verbindung und Anmeldung erfolgreich.");
        result.Log.Add(client.Capabilities.HasFlag(ImapCapabilities.Idle)
            ? "Der Server unterstützt IMAP IDLE (Push) – Alarm-Mails werden sofort erkannt."
            : "Der Server unterstützt KEIN IMAP IDLE – das Postfach wird im eingestellten Intervall abgefragt.");
        result.Log.Add(client.Capabilities.HasFlag(ImapCapabilities.UidPlus)
            ? "UIDPLUS wird unterstützt (gezieltes Löschen einzelner Mails)."
            : "UIDPLUS wird nicht unterstützt – beim Löschen werden alle als gelöscht markierten Mails des Ordners entfernt.");

        IMailFolder folder = string.IsNullOrWhiteSpace(settings.Folder) || settings.Folder.Trim().Equals("INBOX", StringComparison.OrdinalIgnoreCase)
            ? client.Inbox
            : await client.GetFolderAsync(settings.Folder.Trim(), ct).ConfigureAwait(false);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct).ConfigureAwait(false);
        result.Log.Add($"Ordner \"{folder.FullName}\" geöffnet: {folder.Count} Nachricht(en).");

        if (folder.Count > 0)
        {
            var start = Math.Max(0, folder.Count - previewCount);
            var summaries = await folder.FetchAsync(start, -1,
                MessageSummaryItems.Envelope | MessageSummaryItems.InternalDate | MessageSummaryItems.BodyStructure, ct).ConfigureAwait(false);
            foreach (var s in summaries.Reverse())
            {
                var mailbox = s.Envelope?.From?.Mailboxes.FirstOrDefault();
                var hasZip = s.BodyParts?.Any(p =>
                    (p.FileName ?? p.ContentType?.Name ?? "").EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.ContentType?.MimeType, "application/zip", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.ContentType?.MimeType, "application/x-zip-compressed", StringComparison.OrdinalIgnoreCase));
                result.RecentMessages.Add(new MailPreview
                {
                    FromAddress = mailbox?.Address ?? "",
                    FromDisplay = SenderFilter.DescribeAddresses(s.Envelope?.From),
                    Subject = s.Envelope?.Subject ?? "",
                    Date = s.InternalDate ?? s.Envelope?.Date,
                    HasZip = hasZip,
                    Trusted = filter.IsTrusted(s.Envelope?.From),
                });
            }
        }
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
    }

    private static async Task TestPop3Async(MailboxSettings settings, SenderFilter filter, MailTestResult result, int previewCount, CancellationToken ct)
    {
        using var client = await MailConnector.ConnectPop3Async(settings, ct).ConfigureAwait(false);
        result.Log.Add("Verbindung und Anmeldung erfolgreich.");
        result.Log.Add(client.Capabilities.HasFlag(Pop3Capabilities.UIDL)
            ? "Der Server unterstützt UIDL."
            : "Der Server unterstützt kein UIDL – Mails werden anhand der Message-ID erkannt.");
        var count = await client.GetMessageCountAsync(ct).ConfigureAwait(false);
        result.Log.Add($"Posteingang: {count} Nachricht(en).");

        for (var i = count - 1; i >= Math.Max(0, count - previewCount); i--)
        {
            var headers = await client.GetMessageHeadersAsync(i, ct).ConfigureAwait(false);
            InternetAddressList.TryParse(headers[HeaderId.From] ?? "", out var from);
            DateTimeOffset? date = DateUtils.TryParse(headers[HeaderId.Date] ?? "", out var d) ? d : null;
            result.RecentMessages.Add(new MailPreview
            {
                FromAddress = from?.Mailboxes.FirstOrDefault()?.Address ?? "",
                FromDisplay = SenderFilter.DescribeAddresses(from),
                Subject = headers[HeaderId.Subject] ?? "",
                Date = date,
                HasZip = null,
                Trusted = filter.IsTrusted(from),
            });
        }
        // Kein QUIT mit Loeschungen: Disconnect(true) sendet QUIT, es wurde aber nichts markiert.
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
    }
}
