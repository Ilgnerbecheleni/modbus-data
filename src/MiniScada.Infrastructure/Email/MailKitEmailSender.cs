using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MiniScada.Application.Alerts;
using MiniScada.Domain.Alerts;

namespace MiniScada.Infrastructure.Email;

/// <summary>
/// Envio com o MailKit. O SmtpClient que vem no .NET não atende a porta 465,
/// e a própria Microsoft recomenda não usá-lo em código novo.
/// </summary>
public sealed class MailKitEmailSender : IEmailSender
{
    public async Task<IReadOnlyList<string>> SendAsync(EmailConfig config, EmailMessage message, CancellationToken cancellationToken)
    {
        using var mail = new MimeMessage
        {
            Subject = message.Subject,
            Body = new BodyBuilder { TextBody = message.Text, HtmlBody = message.Html }.ToMessageBody(),
        };
        mail.From.Add(new MailboxAddress(config.FromName, config.FromAddress));
        mail.To.AddRange(config.Recipients.Select(address => new MailboxAddress("", address)));

        using var client = new SmtpClient();
        // O .NET também não consulta revogação por padrão. Em rede industrial, o firewall costuma
        // bloquear essa consulta, e um servidor válido seria recusado. O certificado segue conferido.
        client.CheckCertificateRevocation = false;
        IReadOnlyList<MailboxAddress> rejected;
        try
        {
            await client.ConnectAsync(config.Host, config.Port, config.Security switch
            {
                SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
                SmtpSecurity.Tls => SecureSocketOptions.SslOnConnect,
                _ => SecureSocketOptions.None,
            }, cancellationToken);
            if (config.Username.Length > 0) await client.AuthenticateAsync(config.Username, config.Password, cancellationToken);
            rejected = (await client.SendAsync(FormatOptions.Default, new TolerantRequest(mail), cancellationToken)).RejectedRecipients;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new EmailException(Hint(ex, config), ex.Message.ReplaceLineEndings(" ").Trim(), ex);
        }

        // A mensagem já foi aceita: uma falha na despedida não pode provocar um segundo envio.
        try { await client.DisconnectAsync(quit: true, cancellationToken); }
        catch (Exception) { /* a conexão é descartada logo abaixo */ }
        return [.. rejected.Select(r => r.Address)];
    }

    private static string Hint(Exception exception, EmailConfig config) => exception switch
    {
        AuthenticationException => "O servidor recusou o usuário ou a senha. Contas com verificação em duas etapas costumam exigir uma senha de app.",
        ServiceNotAuthenticatedException => "O servidor exige login. Informe usuário e senha.",
        SslHandshakeException => config.Security is SmtpSecurity.Tls
            ? "Não foi possível abrir a conexão segura. Confira a porta (TLS direto usa a 465) e o certificado do servidor."
            : "O certificado do servidor não é confiável ou não corresponde ao endereço informado.",
        SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } => "Servidor não encontrado. Confira o endereço e o acesso à internet.",
        SocketException { SocketErrorCode: SocketError.ConnectionRefused } => $"O servidor recusou a conexão na porta {config.Port}. Confira a porta.",
        SocketException => "Não foi possível alcançar o servidor. Confira a rede e o firewall.",
        NotSupportedException when config.Security is SmtpSecurity.StartTls => "O servidor não oferece STARTTLS nesta porta. Tente TLS direto na porta 465.",
        NotSupportedException => "O servidor não aceita login com usuário e senha nesta conexão. Confira a porta e a criptografia.",
        SmtpCommandException { ErrorCode: SmtpErrorCode.SenderNotAccepted } => "O servidor recusou o remetente. Em geral, ele deve ser o mesmo e-mail do login.",
        SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted } => "O servidor recusou todos os destinatários.",
        SmtpCommandException => "O servidor recusou a mensagem.",
        ProtocolException or IOException => "A conexão foi interrompida. Confira se a porta combina com o tipo de criptografia.",
        _ => "Não foi possível enviar o e-mail.",
    };

    /// <summary>
    /// O padrão do MailKit é cancelar tudo quando um destinatário é recusado. Em um alerta, um
    /// endereço desativado não pode impedir os outros de receber. Só é erro se todos forem recusados.
    /// </summary>
    private sealed class TolerantRequest(MimeMessage message) : SmtpSendRequest(message)
    {
        private SmtpCommandException? _last;

        public override void OnRecipientNotAccepted(MailboxAddress recipient, SmtpResponse response) =>
            _last = new(SmtpErrorCode.RecipientNotAccepted, response.StatusCode, recipient, response.ResponseText);

        public override void OnNoRecipientsAccepted() { if (_last is not null) throw _last; }
    }
}
