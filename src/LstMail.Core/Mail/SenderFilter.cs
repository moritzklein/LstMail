using MimeKit;

namespace LstMail.Core.Mail;

/// <summary>
/// Prueft, ob eine Mail von einem vertrauenswuerdigen Absender stammt.
/// Eintraege: vollstaendige Adresse ("alarm@leitstelle.de") oder Domain ("@leitstelle.de").
/// </summary>
public sealed class SenderFilter
{
    private readonly HashSet<string> _addresses = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _domains = new(StringComparer.OrdinalIgnoreCase);

    public SenderFilter(IEnumerable<string> patterns)
    {
        foreach (var raw in patterns)
        {
            var pattern = raw.Trim().Trim('<', '>').Trim();
            if (pattern.Length == 0)
                continue;
            if (pattern.StartsWith("*@", StringComparison.Ordinal))
                pattern = pattern[1..];
            if (pattern.StartsWith('@'))
            {
                if (pattern.Length > 1)
                    _domains.Add(pattern[1..]);
            }
            else
            {
                _addresses.Add(pattern);
            }
        }
    }

    public bool IsEmpty => _addresses.Count == 0 && _domains.Count == 0;

    public bool IsTrusted(InternetAddressList? from) =>
        from != null && from.Mailboxes.Any(m => IsTrusted(m.Address));

    public bool IsTrusted(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return false;
        address = address.Trim();
        if (_addresses.Contains(address))
            return true;
        var at = address.LastIndexOf('@');
        return at >= 0 && at < address.Length - 1 && _domains.Contains(address[(at + 1)..]);
    }

    public static string DescribeAddresses(InternetAddressList? list) =>
        list == null || list.Count == 0
            ? "(unbekannt)"
            : string.Join(", ", list.Mailboxes.Select(m => string.IsNullOrEmpty(m.Name) ? m.Address : $"{m.Name} <{m.Address}>"));
}
