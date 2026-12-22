using System.Net.Sockets;
using MiniScada.Application.Contracts;
using MiniScada.Domain.Storage;

namespace MiniScada.Infrastructure.Persistence;

/// <summary>Histórico em SQL Server, MySQL/MariaDB ou PostgreSQL. O banco (database) já deve existir.</summary>
public sealed class ExternalDbRepository(DbProvider provider, ExternalDbSettings settings)
    : SqlRepository(CreateDialect(provider, settings))
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Antes do driver, tenta só abrir a porta. Os drivers de MySQL e SQL Server escondem o erro de rede,
    /// e assim "porta fechada" e "host inexistente" são reconhecidos do mesmo jeito em todos.
    /// </summary>
    public override async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(settings.Host, settings.Port, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ConnectionFailureClassifier.ToResult(
                new TimeoutException($"Sem resposta de {settings.Host}:{settings.Port} em {ProbeTimeout.TotalSeconds} s."));
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            return ConnectionFailureClassifier.ToResult(ex);
        }
        return await base.TestConnectionAsync(cancellationToken);
    }

    private static SqlDialect CreateDialect(DbProvider provider, ExternalDbSettings settings) => provider switch
    {
        DbProvider.SqlServer => new SqlServerDialect(settings),
        DbProvider.MySql => new MySqlDialect(settings),
        DbProvider.PostgreSql => new PostgreSqlDialect(settings),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Não é um banco externo."),
    };
}
