using MiniScada.Domain.Dashboards;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Contracts;

/// <summary>Tudo de que a tela precisa ao abrir ou recarregar. Resposta de app.getState.</summary>
public sealed record AppState(
    ModbusConnectionConfig Connection,
    ConnectionStatusChanged Status,
    IReadOnlyList<TagConfig> Tags,
    IReadOnlyList<ModbusValue> Values,
    IReadOnlyList<DashboardLayout> Dashboards,
    DbConfigView Database,
    HistorianConfig Historian,
    HistorianStatus HistorianStatus,
    AlertsView Alerts,
    IReadOnlyList<LogEntry> Logs);

public enum HistorianState { Disabled, Recording, Error }

/// <summary>historian.status. <paramref name="Pending"/> é o que espera na memória até o banco voltar.</summary>
public sealed record HistorianStatus(HistorianState State, string? Message, int Pending);

/// <summary>audit.list.</summary>
public sealed record AuditQuery(int Limit);

/// <summary>Usado por tag.delete, dashboard.delete e alert.deleteRule.</summary>
public sealed record DeleteById(Guid Id);

/// <summary>command.write. Valor em unidade de engenharia; Bool usa 0 ou 1.</summary>
public sealed record WriteTagCommand(Guid TagId, double Value);

/// <summary>
/// command.pulse. O C# cronometra o pulso inteiro: se dependesse da tela, um travamento
/// entre os dois envios deixaria a saída do CLP acionada.
/// </summary>
public sealed record PulseTagCommand(Guid TagId, double OnValue, double OffValue, int DurationMs);

/// <summary>tag.values. Um lote por ciclo de polling, em vez de uma mensagem por tag.</summary>
public sealed record TagValuesChanged(IReadOnlyList<ModbusValue> Values);

public sealed record ConnectionStatusChanged(ConnectionStatus Status, string? Message, DateTimeOffset Since);

public enum LogLevelKind { Info, Warning, Error }

public sealed record LogEntry(DateTimeOffset Timestamp, LogLevelKind Level, string Source, string Message);

/// <summary>Resposta de db.pickSqliteFile; nulo quando o usuário cancela.</summary>
public sealed record PickedFile(string? FilePath);

/// <summary>
/// Resposta de db.test. Uma conexão recusada é um resultado válido do teste,
/// então chega com ok = true no envelope e Success = false aqui.
/// </summary>
/// <param name="LatencyMs">Ida e volta de uma consulta simples, com a conexão já aberta.</param>
/// <param name="ErrorMessage">Mensagem técnica exata do driver.</param>
/// <param name="Hint">O que conferir, em linguagem de operador.</param>
public sealed record ConnectionTestResult(
    bool Success, double? LatencyMs, string? ServerVersion, ConnectionFailure? Failure, string? ErrorMessage, string? Hint);

public enum ConnectionFailure
{
    InvalidConfig,
    HostNotFound,
    HostUnreachable,
    PortClosed,
    Timeout,
    Authentication,
    DatabaseNotFound,
    Certificate,
    File,
    Other,
}

/// <summary>Configuração do banco enviada para a tela: a senha nunca sai do C#.</summary>
public sealed record DbConfigView(DbProvider Provider, SqliteSettings Sqlite, ExternalDbView External)
{
    public static DbConfigView From(DbConfig config) => new(
        config.Provider,
        config.Sqlite,
        new ExternalDbView(
            config.External.Host,
            config.External.Port,
            config.External.Database,
            config.External.Username,
            HasPassword: config.External.Password.Length > 0,
            config.External.TrustServerCertificate));
}

public sealed record ExternalDbView(
    string Host, int Port, string Database, string Username, bool HasPassword, bool TrustServerCertificate);

/// <summary>Configuração vinda da tela, usada por db.save e db.test.</summary>
public sealed record DbConfigInput(DbProvider Provider, SqliteSettings Sqlite, ExternalDbInput External)
{
    /// <summary>Monta a configuração final; senha nula mantém a que já estava salva.</summary>
    public DbConfig ToConfig(DbConfig current) => new()
    {
        Provider = Provider,
        Sqlite = Sqlite,
        External = new ExternalDbSettings
        {
            Host = External.Host,
            Port = External.Port,
            Database = External.Database,
            Username = External.Username,
            Password = External.Password ?? current.External.Password,
            TrustServerCertificate = External.TrustServerCertificate,
        },
    };
}

public sealed record ExternalDbInput(
    string Host, int Port, string Database, string Username, string? Password, bool TrustServerCertificate)
{
    // Mesmo cuidado de ExternalDbSettings: a senha não pode aparecer em log.
    public override string ToString() => $"{nameof(ExternalDbInput)} {{ Host = {Host}, Port = {Port}, Database = {Database}, Username = {Username}, Password = *** }}";
}
