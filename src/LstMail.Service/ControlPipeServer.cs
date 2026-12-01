using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using LstMail.Core;
using LstMail.Core.Alarm;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;
using LstMail.Core.Ipc;
using LstMail.Core.Printing;

namespace LstMail.Service;

/// <summary>
/// Named Pipe fuer das Konfigurationsprogramm: Status abfragen, Druckerliste aus Sicht des
/// Dienstkontos, Testdruck durch den Dienst, Postfach sofort pruefen.
/// Zugriff nur fuer Administratoren und SYSTEM.
/// </summary>
public sealed class ControlPipeServer : BackgroundService
{
    private readonly AppConfig _config;
    private readonly IAppLog _log;
    private readonly ServiceStatus _status;
    private readonly IAlarmPrinter _printer;
    private readonly SemaphoreSlim _printLock = new(1, 1);

    public ControlPipeServer(AppConfig config, IAppLog log, ServiceStatus status, IAlarmPrinter printer)
    {
        _config = config;
        _log = log;
        _status = status;
        _printer = printer;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reportedError = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = CreateServer();
            }
            catch (Exception ex)
            {
                if (!reportedError)
                {
                    _log.Warning(EventIds.UnexpectedError, $"Die Steuerverbindung für das Konfigurationsprogramm konnte nicht geöffnet werden: {ex.Message}");
                    reportedError = true;
                }
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                await server.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                break;
            }
            catch (IOException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(server, stoppingToken), stoppingToken);
        }
    }

    private static NamedPipeServerStream CreateServer()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        var self = WindowsIdentity.GetCurrent().User;
        if (self != null)
            security.AddAccessRule(new PipeAccessRule(self, PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(AppPaths.PipeName, PipeDirection.InOut, 4,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                if (line == null)
                    return;

                ControlResponse response;
                try
                {
                    var request = ControlClient.Deserialize(line) ?? new ControlRequest();
                    response = await HandleAsync(request, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    response = new ControlResponse { Ok = false, Message = ex.Message };
                }
                await writer.WriteLineAsync(ControlClient.Serialize(response).AsMemory(), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // Client hat die Verbindung getrennt
            }
        }
    }

    private async Task<ControlResponse> HandleAsync(ControlRequest request, CancellationToken ct)
    {
        switch (request.Command)
        {
            case ControlCommands.Status:
                return new ControlResponse { Ok = true, Status = _status.Snapshot() };

            case ControlCommands.Printers:
                return new ControlResponse
                {
                    Ok = true,
                    Printers = PdfPrinter.GetInstalledPrinters().ToList(),
                    Message = PdfPrinter.GetDefaultPrinter(),
                };

            case ControlCommands.CheckNow:
                _status.CheckNow.Set();
                return new ControlResponse { Ok = true, Message = "Postfach wird geprüft." };

            case ControlCommands.Print:
                return await PrintAsync(request, ct).ConfigureAwait(false);

            default:
                return new ControlResponse { Ok = false, Message = $"Unbekannter Befehl \"{request.Command}\"." };
        }
    }

    private async Task<ControlResponse> PrintAsync(ControlRequest request, CancellationToken ct)
    {
        var targets = (request.Targets is { Count: > 0 }
                ? request.Targets
                : _config.Printers.Where(p => p.Enabled))
            .Where(p => !string.IsNullOrWhiteSpace(p.PrinterName))
            .Select(p => p.Clone())
            .ToList();
        if (targets.Count == 0)
            return new ControlResponse { Ok = false, Message = "Kein Drucker angegeben bzw. konfiguriert." };

        byte[]? pdf = null;
        if (!string.IsNullOrWhiteSpace(request.PdfPath))
        {
            var info = new FileInfo(request.PdfPath);
            if (!info.Exists)
                return new ControlResponse { Ok = false, Message = $"Datei nicht gefunden: {request.PdfPath}" };
            if (info.Length > AlarmExtractor.MaxEntrySize)
                return new ControlResponse { Ok = false, Message = "Die PDF-Datei ist zu groß." };
            pdf = await File.ReadAllBytesAsync(info.FullName, ct).ConfigureAwait(false);
            if (!AlarmExtractor.LooksLikePdf(pdf))
                return new ControlResponse { Ok = false, Message = "Die Datei ist kein PDF." };
        }

        await _printLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var lines = await Task.Run(() =>
            {
                var result = new List<string>();
                foreach (var target in targets)
                {
                    var document = pdf ?? TestPdf.Create(target.PrinterName, target.Copies, request.RequestedBy);
                    var jobName = pdf != null ? "LstMail Testdruck (PDF)" : "LstMail Testseite";
                    var (_, error) = _printer.Print(document, new[] { target }, jobName)[0];
                    result.Add(error == null
                        ? $"OK      {target.PrinterName} ({target.Copies} Exemplar(e))"
                        : $"FEHLER  {target.PrinterName}: {error.Message}");
                }
                return result;
            }, ct).ConfigureAwait(false);

            var ok = lines.All(l => l.StartsWith("OK", StringComparison.Ordinal));
            var text = string.Join("\n", lines);
            var message = $"Testdruck durch den Dienst (Konto {_status.Snapshot().ServiceAccount}), ausgelöst von {request.RequestedBy ?? "?"}:\n{text}";
            if (ok)
                _log.Info(EventIds.TestPrint, message);
            else
                _log.Warning(EventIds.TestPrint, message);
            return new ControlResponse { Ok = ok, Message = text };
        }
        finally
        {
            _printLock.Release();
        }
    }
}
