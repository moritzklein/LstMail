using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

namespace LstMail.Service;

/// <summary>
/// Wie <see cref="WindowsServiceLifetime"/>, aber ohne die automatischen Ereignisse
/// "Service started/stopped successfully" (ID 0). LstMail protokolliert Start und Ende
/// selbst mit aussagekraeftigen Meldungen (IDs 1000/1001).
/// </summary>
internal sealed class QuietWindowsServiceLifetime : WindowsServiceLifetime
{
    public QuietWindowsServiceLifetime(
        IHostEnvironment environment,
        IHostApplicationLifetime applicationLifetime,
        ILoggerFactory loggerFactory,
        IOptions<HostOptions> optionsAccessor,
        IOptions<WindowsServiceLifetimeOptions> windowsServiceOptionsAccessor)
        : base(environment, applicationLifetime, loggerFactory, optionsAccessor, windowsServiceOptionsAccessor)
    {
        AutoLog = false;
    }
}
