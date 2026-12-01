using System.Diagnostics.Eventing.Reader;
using System.ServiceProcess;
using LstMail.Core;
using Microsoft.Win32;

namespace LstMail.Config;

/// <summary>Steuerung des Windows-Dienstes "LstMail".</summary>
internal static class ServiceTools
{
    public static ServiceControllerStatus? GetStatus()
    {
        try
        {
            using var sc = new ServiceController(AppPaths.ServiceName);
            return sc.Status;
        }
        catch (InvalidOperationException)
        {
            return null; // nicht installiert
        }
    }

    public static string Describe(ServiceControllerStatus? status) => status switch
    {
        null => "nicht installiert",
        ServiceControllerStatus.Running => "läuft",
        ServiceControllerStatus.Stopped => "gestoppt",
        ServiceControllerStatus.StartPending => "startet ...",
        ServiceControllerStatus.StopPending => "wird beendet ...",
        ServiceControllerStatus.Paused => "angehalten",
        _ => status.ToString()!,
    };

    public static void Start(TimeSpan timeout)
    {
        using var sc = new ServiceController(AppPaths.ServiceName);
        if (sc.Status == ServiceControllerStatus.Running)
            return;
        if (sc.Status == ServiceControllerStatus.StopPending)
            sc.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
        sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, timeout);
    }

    public static void Stop(TimeSpan timeout)
    {
        using var sc = new ServiceController(AppPaths.ServiceName);
        if (sc.Status is ServiceControllerStatus.Stopped)
            return;
        if (sc.CanStop)
            sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
    }

    public static void Restart(TimeSpan timeout)
    {
        Stop(timeout);
        Start(timeout);
    }

    /// <summary>Konto, unter dem der Dienst laeuft (z. B. "LocalSystem").</summary>
    public static string? GetServiceAccount()
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{AppPaths.ServiceName}");
        return key?.GetValue("ObjectName") as string;
    }

    public static bool IsBuiltinAccount(string? account) =>
        string.IsNullOrEmpty(account) ||
        account.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase) ||
        account.StartsWith("NT AUTHORITY\\", StringComparison.OrdinalIgnoreCase) ||
        account.StartsWith("NT-AUTORITÄT\\", StringComparison.OrdinalIgnoreCase);
}

internal sealed record EventEntry(DateTime? Time, string Level, int Id, string Message);

internal static class EventReader
{
    public static List<EventEntry> ReadLatest(int max)
    {
        var list = new List<EventEntry>();
        var query = new EventLogQuery(AppPaths.EventLogName, PathType.LogName,
            $"*[System[Provider[@Name='{AppPaths.EventSource}']]]")
        {
            ReverseDirection = true,
        };
        using var reader = new EventLogReader(query);
        for (var i = 0; i < max; i++)
        {
            using var record = reader.ReadEvent();
            if (record == null)
                break;
            string? message = null;
            try
            {
                message = record.FormatDescription();
            }
            catch (EventLogException)
            {
            }
            if (string.IsNullOrWhiteSpace(message))
                message = string.Join(" ", record.Properties.Select(p => p.Value?.ToString()));
            var level = record.Level switch
            {
                1 => "Kritisch",
                2 => "Fehler",
                3 => "Warnung",
                _ => "Information",
            };
            list.Add(new EventEntry(record.TimeCreated, level, record.Id, message.Trim()));
        }
        return list;
    }
}
