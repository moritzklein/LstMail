using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using LstMail.Core.Configuration;

namespace LstMail.Core.Ipc;

public static class ControlCommands
{
    public const string Status = "status";
    public const string Printers = "printers";
    /// <summary>Testseite oder PDF-Datei drucken (durch den Dienst, also mit dessen Druckerzugriff).</summary>
    public const string Print = "print";
    public const string CheckNow = "checknow";
}

public sealed class ControlRequest
{
    public string Command { get; set; } = "";

    /// <summary>Fuer "print": Ziele (Drucker + Anzahl). Leer = konfigurierte Drucker.</summary>
    public List<PrinterTarget>? Targets { get; set; }

    /// <summary>Fuer "print": Pfad zu einer PDF-Datei. Leer = Testseite.</summary>
    public string? PdfPath { get; set; }

    public string? RequestedBy { get; set; }
}

public sealed class ControlResponse
{
    public bool Ok { get; set; }
    public string? Message { get; set; }
    public StatusInfo? Status { get; set; }
    public List<string>? Printers { get; set; }
}

/// <summary>Client fuer die Named Pipe des Dienstes (nur fuer Administratoren/SYSTEM zugaenglich).</summary>
public static class ControlClient
{
    public static async Task<ControlResponse> SendAsync(ControlRequest request, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        await using var pipe = new NamedPipeClientStream(".", AppPaths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        // Laeuft der Dienst nicht, schnell aufgeben (nicht die volle Antwortzeit abwarten)
        await pipe.ConnectAsync((int)Math.Min(3000, timeout.TotalMilliseconds), cts.Token).ConfigureAwait(false);

        using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
        var json = JsonSerializer.Serialize(request, ConfigStore.JsonOptions).Replace("\r", "").Replace("\n", "");
        await writer.WriteLineAsync(json.AsMemory(), cts.Token).ConfigureAwait(false);
        var line = await reader.ReadLineAsync(cts.Token).ConfigureAwait(false);
        if (line == null)
            throw new IOException("Keine Antwort vom Dienst.");
        return JsonSerializer.Deserialize<ControlResponse>(line, ConfigStore.JsonOptions)
               ?? throw new IOException("Ungültige Antwort vom Dienst.");
    }

    public static string Serialize(ControlResponse response) =>
        JsonSerializer.Serialize(response, ConfigStore.JsonOptions).Replace("\r", "").Replace("\n", "");

    public static ControlRequest? Deserialize(string line) =>
        JsonSerializer.Deserialize<ControlRequest>(line, ConfigStore.JsonOptions);
}
