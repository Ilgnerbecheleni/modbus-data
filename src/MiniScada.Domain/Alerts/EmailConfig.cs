using System.Net.Mail;
using System.Text;
using MiniScada.Domain.Common;

namespace MiniScada.Domain.Alerts;

public enum SmtpSecurity
{
    /// <summary>Começa sem criptografia e exige a troca para TLS. Porta 587.</summary>
    StartTls,
    /// <summary>TLS desde o início. Porta 465.</summary>
    Tls,
    /// <summary>Sem criptografia, para servidores antigos na rede interna. Porta 25.</summary>
    None,
}

/// <summary>Servidor SMTP e destinatários dos alertas.</summary>
public sealed record EmailConfig
{
    /// <summary>Chave geral: desligada, nenhuma regra é avaliada.</summary>
    public bool Enabled { get; init; }
    public string Host { get; init; } = "";
    public int Port { get; init; } = 587;
    public SmtpSecurity Security { get; init; } = SmtpSecurity.StartTls;

    /// <summary>Vazio para servidores que não pedem login.</summary>
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";
    public string FromAddress { get; init; } = "";
    public string FromName { get; init; } = "Mini-Supervisório";
    public IReadOnlyList<string> Recipients { get; init; } = [];

    public IReadOnlyList<ValidationError> Validate()
    {
        var errors = new List<ValidationError>();
        if (string.IsNullOrWhiteSpace(Host)) errors.Add(new(nameof(Host), "Informe o servidor SMTP."));
        if (Port is < 1 or > 65535) errors.Add(new(nameof(Port), "A porta deve estar entre 1 e 65535."));
        if (!IsAddress(FromAddress)) errors.Add(new(nameof(FromAddress), "Informe um e-mail de remetente válido."));
        if (Recipients.Count == 0) errors.Add(new(nameof(Recipients), "Informe ao menos um destinatário."));
        foreach (var bad in Recipients.Where(r => !IsAddress(r)))
            errors.Add(new(nameof(Recipients), $"E-mail inválido: {bad}."));
        return errors;
    }

    // A comparação recusa formatos como "Ana <ana@x.com>", que o MailAddress também aceita.
    private static bool IsAddress(string text) => MailAddress.TryCreate(text, out var parsed) && parsed.Address == text;

    // Mesmo cuidado de ExternalDbSettings: a senha não pode aparecer em log.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Host = {Host}, Port = {Port}, Security = {Security}, Username = {Username}, Password = ***");
        return true;
    }
}
