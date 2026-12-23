using MiniScada.Application.Contracts;
using MiniScada.Domain.History;
using MiniScada.Domain.Storage;

namespace MiniScada.Application.Persistence;

/// <summary>
/// O que o sistema precisa de um banco, sem dizer qual. A interface mora aqui e as implementações
/// na Infrastructure: é a inversão de dependência que permite trocar de banco sem tocar no motor Modbus.
/// </summary>
public interface IDataRepository : IAsyncDisposable
{
    /// <summary>Cria as tabelas que faltarem. Pode ser chamado a cada inicialização.</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Abre uma conexão nova e consulta o servidor. Falha de conexão é resultado, não exceção.</summary>
    Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default);

    /// <summary>Grava o lote inteiro ou nada.</summary>
    Task AddHistoryAsync(IReadOnlyCollection<TagHistoryEntry> entries, CancellationToken cancellationToken = default);

    Task AddCommandAsync(CommandAuditEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Os registros mais recentes do período, em ordem cronológica.</summary>
    Task<IReadOnlyList<TagHistoryEntry>> GetHistoryAsync(
        string tagName, DateTimeOffset from, DateTimeOffset to, int limit = 1000, CancellationToken cancellationToken = default);

    /// <summary>
    /// Todos os registros do período, em ordem cronológica e lidos aos poucos.
    /// <c>IAsyncEnumerable</c> é o equivalente do <c>async function*</c> do JavaScript.
    /// </summary>
    IAsyncEnumerable<TagHistoryEntry> StreamHistoryAsync(
        IReadOnlyList<string> tagNames, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default);

    /// <summary>Os últimos comandos, do mais novo para o mais antigo.</summary>
    Task<IReadOnlyList<CommandAuditEntry>> GetRecentCommandsAsync(int limit = 100, CancellationToken cancellationToken = default);
}

public interface IDataRepositoryFactory
{
    IDataRepository Create(DbConfig config);
}
