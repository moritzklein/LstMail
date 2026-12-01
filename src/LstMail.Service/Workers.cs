using System.Text;
using LstMail.Core;
using LstMail.Core.Alarm;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;
using LstMail.Core.Ipc;
using LstMail.Core.Mail;
using LstMail.Core.Power;
using MailKit.Security;

namespace LstMail.Service;

/// <summary>Protokolliert Start und Ende des Dienstes.</summary>
public sealed class LifecycleLogger : IHostedService
{
    private readonly IAppLog _log;
    private readonly ConfigHolder _holder;
    private readonly ServiceStatus _status;

    public LifecycleLogger(IAppLog log, ConfigHolder holder, ServiceStatus status)
    {
        _log = log;
        _holder = holder;
        _status = status;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var c = _holder.Config;
        _status.SetConfigured(c.IsMailConfigured);
        var sb = new StringBuilder();
        sb.AppendLine($"LstMail-Dienst Version {AppPaths.ProductVersion} gestartet (Konto: {_status.Snapshot().ServiceAccount}).");
        if (c.IsMailConfigured)
        {
            sb.AppendLine();
            sb.AppendLine($"Postfach: {c.Mailbox.Protocol} {c.Mailbox.UserName} @ {c.Mailbox.Host}:{c.Mailbox.Port}");
            sb.AppendLine($"Vertrauenswürdige Absender: {string.Join(", ", c.Alarm.TrustedSenders)}");
            var printers = c.Printers.Where(p => p.Enabled).Select(p => $"{p.PrinterName} ({p.Copies}x)").ToList();
            sb.AppendLine($"Drucker: {(printers.Count > 0 ? string.Join(", ", printers) : "keine")}");
            sb.AppendLine($"Ablage: {c.Storage.AlarmFolder}");
            sb.AppendLine(c.Storage.ArchiveEnabled
                ? $"Archiv: {c.Storage.ArchiveFolder} (nach {c.Storage.ArchiveAfterHours} h)"
                : "Archiv: deaktiviert");
            sb.Append($"Standby verhindern: {(c.General.PreventStandby ? "ja" : "nein")}");
        }
        _log.Info(EventIds.ServiceStarted, sb.ToString().TrimEnd());

        if (!c.IsMailConfigured)
        {
            _status.SetMailState("Nicht konfiguriert", false);
            _log.Warning(EventIds.NotConfigured,
                "LstMail ist noch nicht konfiguriert. Bitte das Programm \"LstMail Konfiguration\" (Startmenü) ausführen. " +
                "Bis dahin werden keine Alarm-Mails abgerufen.");
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _log.Info(EventIds.ServiceStopped, "LstMail-Dienst beendet.");
        return Task.CompletedTask;
    }
}

/// <summary>Haelt die Verbindung zum Postfach und verarbeitet eingehende Alarm-Mails.</summary>
public sealed class MailWorker : BackgroundService
{
    private static readonly TimeSpan[] Backoff =
    {
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60),
    };

    private readonly AppConfig _config;
    private readonly AlarmProcessor _processor;
    private readonly MailStateStore _stateStore;
    private readonly IAppLog _log;
    private readonly ServiceStatus _status;
    /// <summary>Nach dem Systemstart ist das Netzwerk evtl. noch nicht bereit: so lange keine Fehler melden.</summary>
    private static readonly TimeSpan StartupGrace = TimeSpan.FromMinutes(2);

    private readonly ErrorThrottle _throttle = new(TimeSpan.FromMinutes(30));
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private DateTime? _failingSinceUtc;
    private bool _everConnected;
    private bool _connectedThisSession;

    public MailWorker(AppConfig config, AlarmProcessor processor, MailStateStore stateStore, IAppLog log, ServiceStatus status)
    {
        _config = config;
        _processor = processor;
        _stateStore = stateStore;
        _log = log;
        _status = status;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_config.IsMailConfigured)
            return;

        await Task.Yield();
        var attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (_config.Mailbox.Protocol == MailProtocol.Imap)
                {
                    var receiver = new ImapAlarmReceiver(_config, _processor, _stateStore, _log, _status);
                    receiver.Connected += OnConnected;
                    await receiver.RunSessionAsync(stoppingToken);
                }
                else
                {
                    var receiver = new Pop3AlarmReceiver(_config, _processor, _stateStore, _log, _status);
                    receiver.Connected += OnConnected;
                    await receiver.RunSessionAsync(stoppingToken);
                }
                attempt = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                var explanation = MailConnector.Explain(ex);
                var droppedWhileRunning = _connectedThisSession;
                _connectedThisSession = false;

                if (droppedWhileRunning && !_throttle.IsFailing && ex is not AuthenticationException)
                {
                    // Eine laufende Verbindung wurde getrennt (z. B. Server-Timeout bei IDLE):
                    // einmal sofort und ohne Fehlermeldung neu verbinden.
                    _status.SetMailState("Verbindung wird neu aufgebaut ...", connected: false);
                    attempt = 0;
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    continue;
                }

                _failingSinceUtc ??= DateTime.UtcNow;
                _status.SetMailState("Fehler – " + explanation, connected: false);

                var isAuth = ex is AuthenticationException;
                var key = ex.GetType().FullName + "|" + explanation;
                var inStartupGrace = !_everConnected && DateTime.UtcNow - _startedUtc < StartupGrace;
                if (!inStartupGrace && _throttle.ShouldLog(key, DateTime.UtcNow))
                {
                    var message = $"Verbindung zum Postfach {_config.Mailbox.UserName} @ {_config.Mailbox.Host} gestört: {explanation}\n" +
                                  "Es wird automatisch erneut versucht. Solange die Störung besteht, werden KEINE Alarm-Mails empfangen!";
                    _log.Error(isAuth ? EventIds.MailboxAuthenticationFailed : EventIds.MailboxConnectionFailed, message, ex);
                }

                var delay = isAuth ? TimeSpan.FromSeconds(60) : Backoff[Math.Min(attempt, Backoff.Length - 1)];
                attempt++;
                try
                {
                    await _status.CheckNow.WaitAsync(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private void OnConnected(string mode)
    {
        if (_throttle.Reset() && _failingSinceUtc != null)
        {
            var duration = DateTime.UtcNow - _failingSinceUtc.Value;
            _log.Info(EventIds.MailboxConnectionRestored,
                $"Verbindung zum Postfach wiederhergestellt nach {duration.TotalMinutes:0.#} Minute(n): {mode}");
        }
        else if (!_everConnected)
        {
            _log.Info(EventIds.MailboxConnected, $"Mit Postfach verbunden: {mode}");
        }
        _failingSinceUtc = null;
        _everConnected = true;
        _connectedThisSession = true;
    }
}

/// <summary>Verschiebt regelmaessig aeltere Alarmdepeschen ins Archiv.</summary>
public sealed class ArchiveWorker : BackgroundService
{
    private readonly AppConfig _config;
    private readonly Archiver _archiver;

    public ArchiveWorker(AppConfig config, IAppLog log)
    {
        _config = config;
        _archiver = new Archiver(log);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_config.Storage.ArchiveEnabled)
            return;

        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try
            {
                _archiver.Run(_config.Storage, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                // Archiver protokolliert erwartete Fehler selbst
                System.Diagnostics.Debug.WriteLine(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}

/// <summary>Verhindert den Standby des PCs, solange der Dienst laeuft (falls konfiguriert).</summary>
public sealed class StandbyWorker : IHostedService, IDisposable
{
    private readonly AppConfig _config;
    private readonly IAppLog _log;
    private readonly ServiceStatus _status;
    private readonly StandbyBlocker _blocker = new();

    public StandbyWorker(AppConfig config, IAppLog log, ServiceStatus status)
    {
        _config = config;
        _log = log;
        _status = status;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Nur wenn LstMail tatsaechlich Alarm-Mails empfaengt – ein unkonfigurierter Dienst
        // soll den Energiesparmodus nicht blockieren.
        if (!_config.General.PreventStandby || !_config.IsMailConfigured)
            return Task.CompletedTask;
        try
        {
            _blocker.Enable("LstMail: Empfang von Alarm-Mails der Leitstelle muss jederzeit möglich sein.");
            _status.SetStandbyBlocked(true);
            _log.Info(EventIds.StandbyPreventionEnabled,
                "Standby-Verhinderung aktiv: Der PC wechselt bei Leerlauf nicht in den Energiesparmodus (prüfbar mit \"powercfg /requests\").");
        }
        catch (Exception ex)
        {
            _log.Error(EventIds.StandbyPreventionFailed, "Die Standby-Verhinderung konnte nicht aktiviert werden.", ex);
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_blocker.IsActive)
        {
            _blocker.Disable();
            _status.SetStandbyBlocked(false);
        }
        return Task.CompletedTask;
    }

    public void Dispose() => _blocker.Dispose();
}
