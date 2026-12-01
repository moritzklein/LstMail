using System.Net;
using System.Net.Sockets;
using LstMail.Core.Configuration;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Security;

namespace LstMail.Core.Mail;

/// <summary>Baut IMAP-/POP3-Verbindungen auf (mit TCP-Keepalive, damit tote Verbindungen schnell auffallen).</summary>
public static class MailConnector
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(20);

    public static async Task<ImapClient> ConnectImapAsync(MailboxSettings settings, CancellationToken ct)
    {
        var client = new ImapClient();
        try
        {
            await ConnectAndAuthenticateAsync(client, settings, ct).ConfigureAwait(false);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public static async Task<Pop3Client> ConnectPop3Async(MailboxSettings settings, CancellationToken ct)
    {
        var client = new Pop3Client();
        try
        {
            await ConnectAndAuthenticateAsync(client, settings, ct).ConfigureAwait(false);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public static SecureSocketOptions Map(MailSecurity security) => security switch
    {
        MailSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        MailSecurity.StartTls => SecureSocketOptions.StartTls,
        MailSecurity.None => SecureSocketOptions.None,
        _ => SecureSocketOptions.Auto,
    };

    private static async Task ConnectAndAuthenticateAsync(MailService client, MailboxSettings settings, CancellationToken ct)
    {
        client.Timeout = 60_000;
        if (settings.AcceptInvalidCertificates)
            client.ServerCertificateValidationCallback = (_, _, _, _) => true;

        var host = settings.Host.Trim();
        var socket = await CreateSocketAsync(host, settings.Port, ct).ConfigureAwait(false);
        try
        {
            await client.ConnectAsync(socket, host, settings.Port, Map(settings.Security), ct).ConfigureAwait(false);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        await client.AuthenticateAsync(settings.UserName.Trim(), settings.Password, ct).ConfigureAwait(false);
    }

    private static async Task<Socket> CreateSocketAsync(string host, int port, CancellationToken ct)
    {
        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out var literal))
            addresses = new[] { literal };
        else
            addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);

        if (addresses.Length == 0)
            throw new SocketException((int)SocketError.HostNotFound);

        Exception? lastError = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                ConfigureKeepAlive(socket);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(ConnectTimeout);
                await socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token).ConfigureAwait(false);
                return socket;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                socket.Dispose();
                lastError = ex is OperationCanceledException
                    ? new TimeoutException($"Zeitüberschreitung beim Verbinden mit {address}:{port}.")
                    : ex;
            }
        }
        throw new IOException($"Verbindung zu {host}:{port} fehlgeschlagen.", lastError);
    }

    private static void ConfigureKeepAlive(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 4);
        }
        catch (SocketException)
        {
            // Aeltere Windows-Versionen: Standard-Keepalive
        }
    }

    /// <summary>Uebersetzt typische Verbindungsfehler in verstaendliches Deutsch.</summary>
    public static string Explain(Exception ex) => ex switch
    {
        AuthenticationException => "Anmeldung fehlgeschlagen: Benutzername oder Passwort falsch (oder Postfach gesperrt / App-Passwort erforderlich).",
        SslHandshakeException => "TLS/SSL-Fehler: Verschlüsselung passt nicht zum Port oder das Serverzertifikat ist ungültig.",
        SocketException se when se.SocketErrorCode == SocketError.HostNotFound => "Der Mailserver wurde nicht gefunden (DNS). Servername prüfen.",
        IOException { InnerException: TimeoutException } => "Zeitüberschreitung beim Verbinden – Server, Port oder Firewall prüfen.",
        IOException { InnerException: SocketException } => "Verbindung abgelehnt – Server, Port oder Firewall prüfen.",
        ImapCommandException ice => $"Der IMAP-Server meldet einen Fehler: {ice.ResponseText}",
        Pop3CommandException pce => $"Der POP3-Server meldet einen Fehler: {pce.StatusText}",
        FolderNotFoundException fnf => $"Der IMAP-Ordner \"{fnf.FolderName}\" existiert nicht.",
        ServiceNotConnectedException or ServiceNotAuthenticatedException => "Die Verbindung zum Mailserver wurde unterbrochen.",
        ProtocolException => "Protokollfehler – die Verbindung wurde vom Server getrennt oder Port/Protokoll passen nicht.",
        _ => ex.Message,
    };
}
