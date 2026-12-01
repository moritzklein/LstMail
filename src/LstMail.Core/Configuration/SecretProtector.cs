using System.Security.Cryptography;
using System.Text;

namespace LstMail.Core.Configuration;

/// <summary>
/// Verschluesselt Passwoerter mit DPAPI im Maschinenkontext. Damit kann sowohl der Dienst
/// (LocalSystem) als auch das Konfigurationsprogramm (Administrator) die Werte lesen,
/// eine auf einen anderen PC kopierte config.json ist aber wertlos.
/// </summary>
public static class SecretProtector
{
    private const string Prefix = "dpapi:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LstMail.Secrets.v1");

    public static string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain))
            return null;
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.LocalMachine);
        return Prefix + Convert.ToBase64String(data);
    }

    /// <summary>Entschluesselt einen Wert. Liefert false, wenn er nicht entschluesselt werden konnte.</summary>
    public static bool TryUnprotect(string? stored, out string plain)
    {
        plain = "";
        if (string.IsNullOrEmpty(stored))
            return true;
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        try
        {
            var data = Convert.FromBase64String(stored[Prefix.Length..]);
            plain = Encoding.UTF8.GetString(ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine));
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false;
        }
    }
}
