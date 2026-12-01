using LstMail.Core;
using LstMail.Core.Alarm;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;
using LstMail.Core.Ipc;
using LstMail.Core.Mail;
using LstMail.Service;
using Microsoft.Extensions.Hosting.WindowsServices;

var isService = WindowsServiceHelpers.IsWindowsService();
var log = new EventLogWriter(AppPaths.EventSource, echoToConsole: !isService);

// Konfiguration einmalig laden – Aenderungen durch das Konfig-Tool fuehren zu einem Neustart des Dienstes.
var holder = ConfigHolder.Load(log);

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.Services.AddWindowsService(options => options.ServiceName = AppPaths.ServiceName);
if (isService)
    builder.Services.AddSingleton<IHostLifetime, QuietWindowsServiceLifetime>();
builder.Logging.ClearProviders();
if (!isService)
    builder.Logging.AddSimpleConsole();
// Unerwartete Fehler des Hosts (nicht von LstMail selbst protokolliert) ebenfalls ins Ereignisprotokoll
builder.Logging.AddEventLog(settings =>
{
    settings.SourceName = AppPaths.EventSource;
    settings.LogName = AppPaths.EventLogName;
});
builder.Logging.AddFilter<Microsoft.Extensions.Logging.EventLog.EventLogLoggerProvider>(level => level >= LogLevel.Error);
builder.Services.Configure<HostOptions>(o =>
{
    o.ShutdownTimeout = TimeSpan.FromSeconds(15);
    o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});

builder.Services.AddSingleton<IAppLog>(log);
builder.Services.AddSingleton(holder);
builder.Services.AddSingleton(holder.Config);
builder.Services.AddSingleton<ServiceStatus>();
builder.Services.AddSingleton<MailStateStore>();
builder.Services.AddSingleton<IAlarmPrinter, GdiAlarmPrinter>();
builder.Services.AddSingleton<AlarmProcessor>(sp =>
    new AlarmProcessor(sp.GetRequiredService<AppConfig>(), sp.GetRequiredService<IAppLog>(), sp.GetRequiredService<IAlarmPrinter>()));

builder.Services.AddHostedService<LifecycleLogger>();
builder.Services.AddHostedService<StandbyWorker>();
builder.Services.AddHostedService<ControlPipeServer>();
builder.Services.AddHostedService<MailWorker>();
builder.Services.AddHostedService<ArchiveWorker>();

var host = builder.Build();
host.Run();
