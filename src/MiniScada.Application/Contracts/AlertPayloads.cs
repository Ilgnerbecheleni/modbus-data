using MiniScada.Domain.Alerts;

namespace MiniScada.Application.Contracts;

/// <summary>Tudo da tela de Alertas, dentro de app.getState.</summary>
public sealed record AlertsView(EmailConfigView Email, IReadOnlyList<AlertRule> Rules, AlertStatus Status);

/// <summary>alert.status.</summary>
/// <param name="ActiveRules">Regras em alerta agora.</param>
/// <param name="Pending">Avisos esperando o servidor SMTP voltar.</param>
public sealed record AlertStatus(IReadOnlyList<Guid> ActiveRules, int Pending, DateTimeOffset? LastSentAt, string? LastError);

/// <summary>Resposta de alert.testEmail. Como em db.test, uma recusa do servidor é um resultado válido.</summary>
/// <param name="Hint">O que conferir, em linguagem de operador.</param>
/// <param name="ErrorMessage">Mensagem técnica exata.</param>
public sealed record EmailTestResult(bool Success, string? Hint, string? ErrorMessage);

/// <summary>Configuração enviada para a tela: a senha nunca sai do C#.</summary>
public sealed record EmailConfigView(
    bool Enabled, string Host, int Port, SmtpSecurity Security, string Username, bool HasPassword,
    string FromAddress, string FromName, IReadOnlyList<string> Recipients)
{
    public static EmailConfigView From(EmailConfig config) => new(
        config.Enabled, config.Host, config.Port, config.Security, config.Username, config.Password.Length > 0,
        config.FromAddress, config.FromName, config.Recipients);
}

/// <summary>Configuração vinda da tela, usada por alert.saveEmail e alert.testEmail.</summary>
public sealed record EmailConfigInput(
    bool Enabled, string Host, int Port, SmtpSecurity Security, string Username, string? Password,
    string FromAddress, string FromName, IReadOnlyList<string> Recipients)
{
    /// <summary>Monta a configuração final; senha nula mantém a que já estava salva.</summary>
    public EmailConfig ToConfig(EmailConfig current) => new()
    {
        Enabled = Enabled,
        Host = Host.Trim(),
        Port = Port,
        Security = Security,
        Username = Username.Trim(),
        // Sem usuário não há login, então a senha antiga não tem por que continuar guardada.
        Password = Username.Trim().Length == 0 ? "" : Password ?? current.Password,
        FromAddress = FromAddress.Trim(),
        FromName = FromName.Trim(),
        Recipients = [.. Recipients.Select(r => r.Trim()).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
    };

    public override string ToString() => $"{nameof(EmailConfigInput)} {{ Host = {Host}, Port = {Port}, Username = {Username}, Password = *** }}";
}
