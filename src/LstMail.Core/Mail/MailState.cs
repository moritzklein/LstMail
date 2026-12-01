using System.Text.Json;
using LstMail.Core.Configuration;

namespace LstMail.Core.Mail;

/// <summary>
/// Merkt sich, welche Mails bereits gesehen wurden, damit nach einem Neustart nichts doppelt
/// gedruckt wird und beim ersten Start vorhandene (alte) Mails nicht verarbeitet werden.
/// </summary>
public sealed class MailState
{
    public string? AccountKey { get; set; }
    public uint ImapUidValidity { get; set; }
    public uint ImapLastUid { get; set; }
    public List<uint> ImapPendingDelete { get; set; } = new();
    public List<string> Pop3KnownUids { get; set; } = new();
    public List<string> Pop3PendingDelete { get; set; } = new();

    public static string BuildAccountKey(MailboxSettings settings) =>
        $"{settings.Protocol}|{settings.Host.Trim()}|{settings.Port}|{settings.UserName.Trim()}|{settings.Folder.Trim()}".ToLowerInvariant();
}

public sealed class MailStateStore
{
    private readonly string _file;
    private readonly Lock _sync = new();

    public MailStateStore(string? file = null) => _file = file ?? AppPaths.StateFile;

    public MailState Load()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(_file))
                {
                    var state = JsonSerializer.Deserialize<MailState>(File.ReadAllText(_file), ConfigStore.JsonOptions);
                    if (state != null)
                    {
                        state.ImapPendingDelete ??= new();
                        state.Pop3KnownUids ??= new();
                        state.Pop3PendingDelete ??= new();
                        return state;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // Beschaedigter Status -> neu initialisieren
            }
            return new MailState();
        }
    }

    public void Save(MailState state)
    {
        lock (_sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state, ConfigStore.JsonOptions));
            File.Move(temp, _file, overwrite: true);
        }
    }
}
