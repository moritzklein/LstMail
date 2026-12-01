using System.Text.Json;
using LstMail.Core;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;

namespace LstMail.Service;

/// <summary>Die beim Start geladene Konfiguration.</summary>
public sealed class ConfigHolder
{
    private ConfigHolder(AppConfig config, bool fileExists, string? error)
    {
        Config = config;
        FileExists = fileExists;
        Error = error;
    }

    public AppConfig Config { get; }
    public bool FileExists { get; }
    public string? Error { get; }

    public static ConfigHolder Load(IAppLog log)
    {
        var store = new ConfigStore();
        try
        {
            ConfigStore.EnsureSecureDirectory(AppPaths.DataDirectory);
        }
        catch (Exception ex)
        {
            log.Warning(EventIds.ConfigurationError, $"Das Datenverzeichnis \"{AppPaths.DataDirectory}\" konnte nicht angelegt werden: {ex.Message}");
        }

        if (!store.Exists)
            return new ConfigHolder(new AppConfig(), false, null);

        try
        {
            var config = store.Load(out var warnings);
            foreach (var warning in warnings)
                log.Warning(EventIds.ConfigurationError, warning);
            return new ConfigHolder(config, true, null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            log.Error(EventIds.ConfigurationError,
                $"Die Konfiguration \"{store.ConfigFile}\" konnte nicht gelesen werden. Bitte mit dem Programm \"LstMail Konfiguration\" neu speichern.", ex);
            return new ConfigHolder(new AppConfig(), true, ex.Message);
        }
    }
}
