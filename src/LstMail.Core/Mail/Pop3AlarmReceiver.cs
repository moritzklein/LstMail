using System.Security.Cryptography;
using System.Text;
using LstMail.Core.Alarm;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;
using LstMail.Core.Ipc;
using MailKit.Net.Pop3;
using MimeKit;

namespace LstMail.Core.Mail;

/// <summary>Empfaengt Alarm-Mails per POP3 (Polling).</summary>
public sealed class Pop3AlarmReceiver
{
    private readonly AppConfig _config;
    private readonly AlarmProcessor _processor;
    private readonly MailStateStore _stateStore;
    private readonly IAppLog _log;
    private readonly ServiceStatus _status;
    private readonly SenderFilter _senders;
    private bool _reportedConnected;

    public Pop3AlarmReceiver(AppConfig config, AlarmProcessor processor, MailStateStore stateStore, IAppLog log, ServiceStatus status)
    {
        _config = config;
        _processor = processor;
        _stateStore = stateStore;
        _log = log;
        _status = status;
        _senders = new SenderFilter(config.Alarm.TrustedSenders);
    }

    public event Action<string>? Connected;

    public async Task RunSessionAsync(CancellationToken ct)
    {
        var pollInterval = TimeSpan.FromSeconds(Math.Clamp(_config.Mailbox.PollIntervalSeconds, 10, 3600));
        _reportedConnected = false;
        while (!ct.IsCancellationRequested)
        {
            await PollOnceAsync(pollInterval, ct).ConfigureAwait(false);
            _status.MarkChecked();
            await _status.CheckNow.WaitAsync(pollInterval, ct).ConfigureAwait(false);
        }
    }

    private async Task PollOnceAsync(TimeSpan pollInterval, CancellationToken ct)
    {
        var settings = _config.Mailbox;
        using var client = await MailConnector.ConnectPop3Async(settings, ct).ConfigureAwait(false);
        if (!_reportedConnected)
        {
            var mode = $"POP3 {settings.Host}, Abruf alle {pollInterval.TotalSeconds:0} s";
            _status.SetMailState("Verbunden – " + mode, connected: true);
            Connected?.Invoke(mode);
            _reportedConnected = true;
        }

        var count = await client.GetMessageCountAsync(ct).ConfigureAwait(false);
        var uids = await GetUidsAsync(client, count, ct).ConfigureAwait(false);

        var state = _stateStore.Load();
        var key = MailState.BuildAccountKey(settings);
        if (state.AccountKey != key)
        {
            state = new MailState { AccountKey = key, Pop3KnownUids = uids.ToList() };
            _stateStore.Save(state);
            _log.Info(EventIds.MailboxInitialized,
                $"Postfach erstmals verbunden. {count} bereits vorhandene Nachricht(en) werden nicht verarbeitet. " +
                "Ab jetzt eingehende Alarm-Mails werden gedruckt und abgelegt.");
            await client.DisconnectAsync(true, ct).ConfigureAwait(false);
            return;
        }

        var known = new HashSet<string>(state.Pop3KnownUids, StringComparer.Ordinal);
        var pending = new HashSet<string>(state.Pop3PendingDelete, StringComparer.Ordinal);
        var deletedThisSession = new List<string>();

        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var uid = uids[i];

            if (pending.Contains(uid))
            {
                await client.DeleteMessageAsync(i, ct).ConfigureAwait(false);
                deletedThisSession.Add(uid);
                continue;
            }
            if (known.Contains(uid))
                continue;

            var headers = await client.GetMessageHeadersAsync(i, ct).ConfigureAwait(false);
            InternetAddressList.TryParse(headers[HeaderId.From] ?? "", out var from);
            var info = $"Absender: {SenderFilter.DescribeAddresses(from)}\nBetreff: {headers[HeaderId.Subject]}";

            if (!_senders.IsTrusted(from))
            {
                if (_config.Alarm.DeleteForeignMails)
                {
                    pending.Add(uid);
                    await client.DeleteMessageAsync(i, ct).ConfigureAwait(false);
                    deletedThisSession.Add(uid);
                    _log.Info(EventIds.ForeignSenderDeleted, $"Mail von nicht vertrauenswürdigem Absender gelöscht.\n\n{info}");
                }
                else
                {
                    known.Add(uid);
                    _log.Warning(EventIds.ForeignSenderIgnored,
                        $"Mail von nicht vertrauenswürdigem Absender wird ignoriert (bleibt im Postfach).\n\n{info}");
                }
                Persist(state, known, pending);
                continue;
            }

            var message = await client.GetMessageAsync(i, ct).ConfigureAwait(false);
            var result = _processor.Process(message, null);
            if (result.Rejected)
                _status.MarkRejected();
            else
                _status.MarkAlarm(result.SavedFiles.FirstOrDefault());

            if (result.Disposition == MailDisposition.Delete)
            {
                // Vor dem Loeschen merken: wird QUIT nicht mehr erreicht, wird beim naechsten
                // Abruf nur geloescht und nicht erneut gedruckt.
                pending.Add(uid);
                Persist(state, known, pending);
                await client.DeleteMessageAsync(i, ct).ConfigureAwait(false);
                deletedThisSession.Add(uid);
            }
            else
            {
                known.Add(uid);
                Persist(state, known, pending);
            }
        }

        // QUIT schliesst die Loeschungen ab
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);

        foreach (var uid in deletedThisSession)
        {
            pending.Remove(uid);
            known.Remove(uid);
        }
        var stillOnServer = new HashSet<string>(uids, StringComparer.Ordinal);
        known.IntersectWith(stillOnServer);
        Persist(state, known, pending);

        if (deletedThisSession.Count > 0)
            _log.Info(EventIds.AlarmMailDeleted, $"{deletedThisSession.Count} Mail(s) vom Server gelöscht.");
    }

    private void Persist(MailState state, HashSet<string> known, HashSet<string> pending)
    {
        state.Pop3KnownUids = known.ToList();
        state.Pop3PendingDelete = pending.ToList();
        _stateStore.Save(state);
    }

    private static async Task<IList<string>> GetUidsAsync(Pop3Client client, int count, CancellationToken ct)
    {
        if (count == 0)
            return new List<string>();
        if (client.Capabilities.HasFlag(Pop3Capabilities.UIDL))
            return await client.GetMessageUidsAsync(ct).ConfigureAwait(false);

        // Fallback ohne UIDL: Schluessel aus Message-ID bzw. Kopfzeilen bilden
        var list = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var headers = await client.GetMessageHeadersAsync(i, ct).ConfigureAwait(false);
            var id = headers[HeaderId.MessageId];
            if (string.IsNullOrEmpty(id))
            {
                var raw = $"{headers[HeaderId.Date]}|{headers[HeaderId.From]}|{headers[HeaderId.Subject]}";
                id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
            }
            list.Add(id);
        }
        return list;
    }
}
