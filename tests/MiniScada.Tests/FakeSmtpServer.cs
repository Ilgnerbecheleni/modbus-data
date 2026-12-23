using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace MiniScada.Tests;

/// <summary>Servidor SMTP mínimo em uma porta local. Guarda o que recebeu e recusa o que o teste pedir.</summary>
public sealed class FakeSmtpServer : IDisposable
{
    public sealed record Mail(IReadOnlyList<string> Recipients, string Data);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<Mail> _received = [];

    public FakeSmtpServer()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public IReadOnlyList<Mail> Received { get { lock (_received) return [.. _received]; } }
    public string? Login { get; private set; }
    public int Connections { get; private set; }

    public volatile bool RejectLogin;
    public volatile bool RejectMessages;
    /// <summary>Oferece STARTTLS com um certificado autoassinado.</summary>
    public volatile bool OfferStartTls;

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                Connections++;
                _ = ServeAsync(client);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { /* teste terminou */ }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            Stream stream = client.GetStream();
            var reader = new StreamReader(stream, Encoding.UTF8);
            Task Say(string text) => stream.WriteAsync(Encoding.ASCII.GetBytes(text + "\r\n")).AsTask();

            List<string> recipients = [];
            await Say("220 teste");
            while (await reader.ReadLineAsync() is { } line)
            {
                var verb = line.Split(' ', ':')[0].ToUpperInvariant();
                switch (verb)
                {
                    case "EHLO":
                        await Say("250-teste\r\n" + (OfferStartTls ? "250-STARTTLS\r\n" : "") + "250 AUTH PLAIN");
                        break;
                    case "STARTTLS":
                        await Say("220 pode iniciar");
                        using (var key = RSA.Create(2048))
                        {
                            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                            await new SslStream(stream).AuthenticateAsServerAsync(certificate);
                        }
                        return; // o cliente tem de recusar o certificado; daqui não passa
                    case "AUTH":
                        Login = Encoding.UTF8.GetString(Convert.FromBase64String(line.Split(' ')[2])).Replace('\0', '|');
                        await Say(RejectLogin ? "535 5.7.8 senha incorreta" : "235 ok");
                        break;
                    case "MAIL":
                        recipients = [];
                        await Say(RejectMessages ? "451 tente depois" : "250 ok");
                        break;
                    case "RCPT":
                        var address = line.Split('<', '>')[1];
                        var accepted = !address.StartsWith("recusado");
                        if (accepted) recipients.Add(address);
                        await Say(accepted ? "250 ok" : "550 caixa inexistente");
                        break;
                    case "DATA":
                        await Say("354 envie");
                        var data = new StringBuilder();
                        while (await reader.ReadLineAsync() is { } body && body != ".") data.AppendLine(body);
                        lock (_received) _received.Add(new([.. recipients], data.ToString()));
                        await Say("250 aceita");
                        break;
                    case "QUIT":
                        await Say("221 tchau");
                        return;
                    default:
                        await Say("250 ok");
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or System.Security.Authentication.AuthenticationException) { /* cliente desistiu */ }
    }

    public void Dispose() => _listener.Stop();
}
