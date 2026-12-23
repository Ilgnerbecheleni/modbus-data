using MiniScada.Domain.Alerts;

namespace MiniScada.Application.Alerts;

public sealed record EmailMessage(string Subject, string Text, string Html);

/// <summary>Entrega uma mensagem ao servidor SMTP.</summary>
public interface IEmailSender
{
    /// <returns>Destinatários recusados pelo servidor. Os demais receberam a mensagem.</returns>
    /// <exception cref="EmailException">A mensagem não foi aceita para ninguém.</exception>
    Task<IReadOnlyList<string>> SendAsync(EmailConfig config, EmailMessage message, CancellationToken cancellationToken);
}

/// <param name="hint">O que conferir, em linguagem de operador.</param>
/// <param name="detail">Mensagem técnica exata do servidor ou da biblioteca.</param>
public sealed class EmailException(string hint, string detail, Exception? inner = null) : Exception($"{hint} ({detail})", inner)
{
    public string Hint { get; } = hint;
    public string Detail { get; } = detail;
}
