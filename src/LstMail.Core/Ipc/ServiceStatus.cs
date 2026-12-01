namespace LstMail.Core.Ipc;

/// <summary>Aktueller Zustand des Dienstes (wird ueber die Steuer-Pipe an das Konfig-Tool gemeldet).</summary>
public sealed class StatusInfo
{
    public string Version { get; set; } = "";
    public string ServiceAccount { get; set; } = "";
    public DateTime StartedUtc { get; set; }
    public bool Configured { get; set; }
    public string MailState { get; set; } = "";
    public bool MailConnected { get; set; }
    public DateTime? LastMailCheckUtc { get; set; }
    public DateTime? LastAlarmUtc { get; set; }
    public string? LastAlarmFile { get; set; }
    public int AlarmsSinceStart { get; set; }
    public int RejectedSinceStart { get; set; }
    public bool StandbyBlocked { get; set; }
}

/// <summary>Thread-sicherer Live-Status im Dienst.</summary>
public sealed class ServiceStatus
{
    private readonly Lock _sync = new();
    private readonly StatusInfo _info = new();

    public ServiceStatus()
    {
        _info.Version = AppPaths.ProductVersion;
        _info.StartedUtc = DateTime.UtcNow;
        _info.ServiceAccount = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        _info.MailState = "Startet ...";
    }

    /// <summary>Signal fuer "Postfach jetzt pruefen".</summary>
    public Signal CheckNow { get; } = new();

    public StatusInfo Snapshot()
    {
        lock (_sync)
        {
            return new StatusInfo
            {
                Version = _info.Version,
                ServiceAccount = _info.ServiceAccount,
                StartedUtc = _info.StartedUtc,
                Configured = _info.Configured,
                MailState = _info.MailState,
                MailConnected = _info.MailConnected,
                LastMailCheckUtc = _info.LastMailCheckUtc,
                LastAlarmUtc = _info.LastAlarmUtc,
                LastAlarmFile = _info.LastAlarmFile,
                AlarmsSinceStart = _info.AlarmsSinceStart,
                RejectedSinceStart = _info.RejectedSinceStart,
                StandbyBlocked = _info.StandbyBlocked,
            };
        }
    }

    public void SetConfigured(bool configured)
    {
        lock (_sync) _info.Configured = configured;
    }

    public void SetMailState(string state, bool connected)
    {
        lock (_sync)
        {
            _info.MailState = state;
            _info.MailConnected = connected;
        }
    }

    public void MarkChecked()
    {
        lock (_sync) _info.LastMailCheckUtc = DateTime.UtcNow;
    }

    public void MarkAlarm(string? file)
    {
        lock (_sync)
        {
            _info.LastAlarmUtc = DateTime.UtcNow;
            _info.LastAlarmFile = file;
            _info.AlarmsSinceStart++;
        }
    }

    public void MarkRejected()
    {
        lock (_sync) _info.RejectedSinceStart++;
    }

    public void SetStandbyBlocked(bool blocked)
    {
        lock (_sync) _info.StandbyBlocked = blocked;
    }
}

/// <summary>Einfaches, wiederverwendbares Signal (z. B. "jetzt Postfach pruefen").</summary>
public sealed class Signal
{
    private TaskCompletionSource _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public event Action? Triggered;

    public void Set()
    {
        var previous = Interlocked.Exchange(ref _tcs, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        previous.TrySetResult();
        Triggered?.Invoke();
    }

    /// <summary>Wartet bis zum Signal oder bis die Zeit abgelaufen ist.</summary>
    public async Task WaitAsync(TimeSpan timeout, CancellationToken ct)
    {
        var signal = Volatile.Read(ref _tcs).Task;
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delay = Task.Delay(timeout, delayCts.Token);
        await Task.WhenAny(signal, delay).ConfigureAwait(false);
        delayCts.Cancel();
        ct.ThrowIfCancellationRequested();
    }
}
