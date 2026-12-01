using LstMail.Core.Alarm;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;
using LstMail.Core.Ipc;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;

namespace LstMail.Core.Mail;

/// <summary>
/// Empfaengt Alarm-Mails per IMAP. Nutzt IDLE (Push), wenn verfuegbar, sonst Polling.
/// Eine Sitzung laeuft, bis ein Fehler auftritt oder der Dienst beendet wird.
/// </summary>
public sealed class ImapAlarmReceiver
{
    /// <summary>IDLE regelmaessig erneuern und dabei sicherheitshalber neu suchen.</summary>
    public static readonly TimeSpan IdleRefresh = TimeSpan.FromMinutes(4);
    public const long MaxMailSize = 60L * 1024 * 1024;

    private readonly AppConfig _config;
    private readonly AlarmProcessor _processor;
    private readonly MailStateStore _stateStore;
    private readonly IAppLog _log;
    private readonly ServiceStatus _status;
    private readonly SenderFilter _senders;
    private MailState _state = new();

    public ImapAlarmReceiver(AppConfig config, AlarmProcessor processor, MailStateStore stateStore, IAppLog log, ServiceStatus status)
    {
        _config = config;
        _processor = processor;
        _stateStore = stateStore;
        _log = log;
        _status = status;
        _senders = new SenderFilter(config.Alarm.TrustedSenders);
    }

    /// <summary>Wird nach erfolgreicher Anmeldung aufgerufen (Beschreibung des Verbindungsmodus).</summary>
    public event Action<string>? Connected;

    public async Task RunSessionAsync(CancellationToken ct)
    {
        var settings = _config.Mailbox;
        using var client = await MailConnector.ConnectImapAsync(settings, ct).ConfigureAwait(false);
        var folder = await OpenFolderAsync(client, settings.Folder, ct).ConfigureAwait(false);

        var useIdle = settings.UseIdle && client.Capabilities.HasFlag(ImapCapabilities.Idle);
        var pollInterval = TimeSpan.FromSeconds(Math.Clamp(settings.PollIntervalSeconds, 10, 3600));
        var mode = useIdle
            ? $"IMAP {settings.Host}, Ordner \"{folder.FullName}\", Push (IDLE)"
            : $"IMAP {settings.Host}, Ordner \"{folder.FullName}\", Abruf alle {pollInterval.TotalSeconds:0} s";
        _status.SetMailState("Verbunden – " + mode, connected: true);
        Connected?.Invoke(mode);

        await InitializeStateAsync(folder, ct).ConfigureAwait(false);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                await ProcessNewMessagesAsync(client, folder, ct).ConfigureAwait(false);
                await RetryPendingDeletesAsync(client, folder, ct).ConfigureAwait(false);
                _status.MarkChecked();

                if (useIdle)
                {
                    await IdleAsync(client, folder, ct).ConfigureAwait(false);
                }
                else
                {
                    await _status.CheckNow.WaitAsync(pollInterval, ct).ConfigureAwait(false);
                    await client.NoOpAsync(ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (client.IsConnected)
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await client.DisconnectAsync(true, timeout.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Verbindung wird ohnehin verworfen
                }
            }
        }
    }

    private static async Task<IMailFolder> OpenFolderAsync(ImapClient client, string folderName, CancellationToken ct)
    {
        IMailFolder folder = string.IsNullOrWhiteSpace(folderName) || folderName.Trim().Equals("INBOX", StringComparison.OrdinalIgnoreCase)
            ? client.Inbox
            : await client.GetFolderAsync(folderName.Trim(), ct).ConfigureAwait(false);
        await folder.OpenAsync(FolderAccess.ReadWrite, ct).ConfigureAwait(false);
        return folder;
    }

    private async Task InitializeStateAsync(IMailFolder folder, CancellationToken ct)
    {
        _state = _stateStore.Load();
        var key = MailState.BuildAccountKey(_config.Mailbox);
        if (_state.AccountKey == key && _state.ImapUidValidity == folder.UidValidity)
            return;

        var firstTime = _state.AccountKey != key;
        var existing = await folder.SearchAsync(SearchQuery.All, ct).ConfigureAwait(false);
        var maxUid = existing.Count > 0 ? existing.Max(u => u.Id) : 0u;

        _state = new MailState
        {
            AccountKey = key,
            ImapUidValidity = folder.UidValidity,
            ImapLastUid = maxUid,
        };
        _stateStore.Save(_state);

        if (firstTime)
        {
            _log.Info(EventIds.MailboxInitialized,
                $"Postfach erstmals verbunden. {existing.Count} bereits vorhandene Nachricht(en) im Ordner \"{folder.FullName}\" " +
                "werden nicht verarbeitet. Ab jetzt eingehende Alarm-Mails werden gedruckt und abgelegt.");
        }
        else
        {
            _log.Warning(EventIds.MailboxResynchronized,
                $"Der IMAP-Server hat den Ordner \"{folder.FullName}\" neu nummeriert (UIDVALIDITY geändert). " +
                $"{existing.Count} vorhandene Nachricht(en) werden nicht erneut verarbeitet.");
        }
    }

    private async Task ProcessNewMessagesAsync(ImapClient client, IMailFolder folder, CancellationToken ct)
    {
        var range = new UniqueIdRange(new UniqueId(folder.UidValidity, _state.ImapLastUid + 1), UniqueId.MaxValue);
        var found = await folder.SearchAsync(SearchQuery.Uids(range), ct).ConfigureAwait(false);
        // "n:*" liefert bei IMAP immer mindestens die hoechste UID -> selbst filtern
        var uids = found.Where(u => u.Id > _state.ImapLastUid).OrderBy(u => u.Id).ToList();
        if (uids.Count == 0)
            return;

        var summaries = await folder.FetchAsync(uids,
            MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.InternalDate | MessageSummaryItems.Size,
            ct).ConfigureAwait(false);

        foreach (var summary in summaries.OrderBy(s => s.UniqueId.Id))
        {
            ct.ThrowIfCancellationRequested();
            var uid = summary.UniqueId;
            var envelope = summary.Envelope;
            var info = $"Absender: {SenderFilter.DescribeAddresses(envelope?.From)}\nBetreff: {envelope?.Subject}";

            if (!_senders.IsTrusted(envelope?.From))
            {
                Advance(uid);
                if (_config.Alarm.DeleteForeignMails)
                {
                    await DeleteAsync(client, folder, uid, ct).ConfigureAwait(false);
                    _log.Info(EventIds.ForeignSenderDeleted, $"Mail von nicht vertrauenswürdigem Absender gelöscht.\n\n{info}");
                }
                else
                {
                    _log.Warning(EventIds.ForeignSenderIgnored,
                        $"Mail von nicht vertrauenswürdigem Absender wird ignoriert (bleibt im Postfach).\n\n{info}");
                }
                continue;
            }

            if (summary.Size.HasValue && summary.Size.Value > MaxMailSize)
            {
                Advance(uid);
                _log.Error(EventIds.RejectedTooLarge,
                    $"Alarm-Mail verworfen: Die Mail ist zu groß ({summary.Size / 1024 / 1024} MB). Die Mail wird vom Server gelöscht.\n\n{info}");
                _status.MarkRejected();
                await DeleteAsync(client, folder, uid, ct).ConfigureAwait(false);
                continue;
            }

            var message = await folder.GetMessageAsync(uid, ct).ConfigureAwait(false);
            var result = _processor.Process(message, summary.InternalDate);

            // Erst merken, dann loeschen: so wird nach einem Absturz nichts doppelt gedruckt.
            Advance(uid);
            if (result.Rejected)
                _status.MarkRejected();
            else
                _status.MarkAlarm(result.SavedFiles.FirstOrDefault());

            if (result.Disposition == MailDisposition.Delete)
            {
                if (await DeleteAsync(client, folder, uid, ct).ConfigureAwait(false) && !result.Rejected)
                    _log.Info(EventIds.AlarmMailDeleted, $"Verarbeitete Alarm-Mail vom Server gelöscht.\n\n{info}");
            }
        }
    }

    private void Advance(UniqueId uid)
    {
        if (uid.Id > _state.ImapLastUid)
            _state.ImapLastUid = uid.Id;
        _stateStore.Save(_state);
    }

    private async Task<bool> DeleteAsync(ImapClient client, IMailFolder folder, UniqueId uid, CancellationToken ct)
    {
        try
        {
            await folder.AddFlagsAsync(uid, MessageFlags.Deleted, true, ct).ConfigureAwait(false);
            if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus))
                await folder.ExpungeAsync(new[] { uid }, ct).ConfigureAwait(false);
            else
                await folder.ExpungeAsync(ct).ConfigureAwait(false);

            if (_state.ImapPendingDelete.Remove(uid.Id))
                _stateStore.Save(_state);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!_state.ImapPendingDelete.Contains(uid.Id))
            {
                _state.ImapPendingDelete.Add(uid.Id);
                _stateStore.Save(_state);
                _log.Warning(EventIds.MailDeleteFailed,
                    $"Die Mail (UID {uid.Id}) konnte nicht vom Server gelöscht werden. Es wird später erneut versucht.\n\n{EventLogWriter.Describe(ex)}");
            }
            if (ex is ImapCommandException)
                return false; // Server lehnt ab, Verbindung aber in Ordnung
            throw;
        }
    }

    private async Task RetryPendingDeletesAsync(ImapClient client, IMailFolder folder, CancellationToken ct)
    {
        if (_state.ImapPendingDelete.Count == 0)
            return;
        foreach (var id in _state.ImapPendingDelete.ToList())
            await DeleteAsync(client, folder, new UniqueId(folder.UidValidity, id), ct).ConfigureAwait(false);
    }

    private async Task IdleAsync(ImapClient client, IMailFolder folder, CancellationToken ct)
    {
        using var done = new CancellationTokenSource(IdleRefresh);
        void OnCountChanged(object? sender, EventArgs e) => TryCancel(done);
        void OnCheckNow() => TryCancel(done);

        folder.CountChanged += OnCountChanged;
        _status.CheckNow.Triggered += OnCheckNow;
        try
        {
            await client.IdleAsync(done.Token, ct).ConfigureAwait(false);
        }
        finally
        {
            folder.CountChanged -= OnCountChanged;
            _status.CheckNow.Triggered -= OnCheckNow;
        }
    }

    private static void TryCancel(CancellationTokenSource cts)
    {
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
