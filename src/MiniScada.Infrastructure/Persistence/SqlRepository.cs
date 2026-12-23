using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Dapper;
using MiniScada.Application.Contracts;
using MiniScada.Application.Persistence;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;

namespace MiniScada.Infrastructure.Persistence;

/// <summary>Fluxo comum a todos os bancos (padrão Template Method); as diferenças vêm do <see cref="SqlDialect"/>.</summary>
public abstract class SqlRepository : IDataRepository
{
    // 6 parâmetros por linha: 200 linhas ficam abaixo do limite de 2100 parâmetros do SQL Server.
    private const int RowsPerInsert = 200;
    // Um período longo pode exigir ordenar milhões de linhas antes de devolver a primeira.
    private const int StreamTimeoutSeconds = 300;
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private readonly SqlDialect _dialect;

    // "private protected": só classes deste projeto podem herdar, porque SqlDialect é interno.
    private protected SqlRepository(SqlDialect dialect) => _dialect = dialect;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        // "await using" fecha a conexão no fim do método, mesmo com exceção: é um finally automático.
        await using var connection = await OpenAsync(cancellationToken);
        foreach (var sql in _dialect.CreateSchema)
            await connection.ExecuteAsync(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public virtual async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        // Garante uma resposta mesmo que o driver ignore o próprio timeout.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TestTimeout);
        try
        {
            await using var connection = _dialect.CreateTestConnection();
            await connection.OpenAsync(timeout.Token);
            var version = await connection.ExecuteScalarAsync<string>(
                new CommandDefinition(_dialect.VersionQuery, cancellationToken: timeout.Token));

            var ping = new CommandDefinition("SELECT 1", cancellationToken: timeout.Token);
            var start = Stopwatch.GetTimestamp();
            await connection.ExecuteScalarAsync<int>(ping);
            var latency = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            return new(true, Math.Round(latency, 2), version, null, null, null);
        }
        // Se quem chamou cancelou, a exceção segue; qualquer outra falha é o resultado do teste.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return ConnectionFailureClassifier.ToResult(ex);
        }
    }

    public async Task AddHistoryAsync(IReadOnlyCollection<TagHistoryEntry> entries, CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0) return;

        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var chunk in entries.Chunk(RowsPerInsert))
        {
            var parameters = new DynamicParameters();
            for (var i = 0; i < chunk.Length; i++)
            {
                var entry = chunk[i];
                parameters.Add($"t{i}", ToDb(entry.Timestamp), _dialect.TimestampType);
                parameters.Add($"n{i}", entry.TagName, DbType.String);
                parameters.Add($"a{i}", entry.Address, DbType.String);
                parameters.Add($"r{i}", entry.RawValue, DbType.Double);
                parameters.Add($"s{i}", entry.ScaledValue, DbType.Double);
                parameters.Add($"q{i}", entry.Quality.ToString(), DbType.String);
            }
            // Só os nomes dos parâmetros entram no texto; os valores nunca são concatenados no SQL.
            var rows = string.Join(", ", chunk.Select((_, i) => $"(@t{i}, @n{i}, @a{i}, @r{i}, @s{i}, @q{i})"));
            var sql = $"INSERT INTO {Q("TagHistory")} ({Columns("Timestamp", "TagName", "Address", "RawValue", "ScaledValue", "Quality")}) VALUES {rows}";
            await connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken));
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task AddCommandAsync(CommandAuditEntry entry, CancellationToken cancellationToken = default)
    {
        var parameters = new DynamicParameters();
        parameters.Add("timestamp", ToDb(entry.Timestamp), _dialect.TimestampType);
        parameters.Add("tagName", entry.TagName, DbType.String);
        parameters.Add("value", entry.CommandValue, DbType.Double);
        parameters.Add("status", entry.Status.ToString(), DbType.String);
        parameters.Add("error", entry.ErrorMessage, DbType.String);

        var sql = $"INSERT INTO {Q("CommandAuditLog")} ({Columns("Timestamp", "TagName", "CommandValue", "Status", "ErrorMessage")}) VALUES (@timestamp, @tagName, @value, @status, @error)";
        await using var connection = await OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<TagHistoryEntry>> GetHistoryAsync(
        string tagName, DateTimeOffset from, DateTimeOffset to, int limit = 1000, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var parameters = new DynamicParameters();
        parameters.Add("tagName", tagName, DbType.String);
        parameters.Add("from", ToDb(from), _dialect.TimestampType);
        parameters.Add("to", ToDb(to), _dialect.TimestampType);
        parameters.Add("limit", limit, DbType.Int32);

        var sql = _dialect.Limit(
            $"SELECT {Columns("Timestamp", "TagName", "Address", "RawValue", "ScaledValue", "Quality")} FROM {Q("TagHistory")} " +
            $"WHERE {Q("TagName")} = @tagName AND {Q("Timestamp")} BETWEEN @from AND @to ORDER BY {Q("Timestamp")} DESC, {Q("Id")} DESC");
        await using var connection = await OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<HistoryRow>(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));
        return rows.Select(ToEntry).Reverse().ToList();
    }

    public async IAsyncEnumerable<TagHistoryEntry> StreamHistoryAsync(
        IReadOnlyList<string> tagNames, DateTimeOffset from, DateTimeOffset to, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfZero(tagNames.Count);
        var parameters = new DynamicParameters();
        for (var i = 0; i < tagNames.Count; i++) parameters.Add($"n{i}", tagNames[i], DbType.String);
        parameters.Add("from", ToDb(from), _dialect.TimestampType);
        parameters.Add("to", ToDb(to), _dialect.TimestampType);

        var names = string.Join(", ", tagNames.Select((_, i) => $"@n{i}"));
        var sql = $"SELECT {Columns("Timestamp", "TagName", "Address", "RawValue", "ScaledValue", "Quality")} FROM {Q("TagHistory")} " +
            $"WHERE {Q("TagName")} IN ({names}) AND {Q("Timestamp")} BETWEEN @from AND @to ORDER BY {Q("Timestamp")}, {Q("Id")}";
        await using var connection = await OpenAsync(cancellationToken);
        var rows = connection.QueryUnbufferedAsync<HistoryRow>(sql, parameters, commandTimeout: StreamTimeoutSeconds);
        await foreach (var row in rows.WithCancellation(cancellationToken)) yield return ToEntry(row);
    }

    public async Task<IReadOnlyList<CommandAuditEntry>> GetRecentCommandsAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var sql = _dialect.Limit(
            $"SELECT {Columns("Timestamp", "TagName", "CommandValue", "Status", "ErrorMessage")} FROM {Q("CommandAuditLog")} " +
            $"ORDER BY {Q("Timestamp")} DESC, {Q("Id")} DESC");
        await using var connection = await OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<CommandRow>(new CommandDefinition(sql, new { limit }, cancellationToken: cancellationToken));
        return rows
            .Select(r => new CommandAuditEntry(FromDb(r.Timestamp), r.TagName, r.CommandValue, Enum.Parse<CommandStatus>(r.Status), r.ErrorMessage))
            .ToList();
    }

    /// <summary>Libera o arquivo ou o servidor quando o usuário troca de banco.</summary>
    public ValueTask DisposeAsync()
    {
        _dialect.ClearPool();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private async Task<DbConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = _dialect.CreateConnection();
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private string Q(string name) => _dialect.Quote(name);
    private string Columns(params string[] names) => string.Join(", ", names.Select(Q));

    /// <summary>Sempre UTC e com precisão de milissegundo, a única que os quatro bancos têm em comum.</summary>
    private static DateTime ToDb(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        return new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }

    // SQLite, MySQL e SQL Server não guardam o fuso, então ele é recolocado na leitura.
    private static DateTimeOffset FromDb(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static TagHistoryEntry ToEntry(HistoryRow r) =>
        new(FromDb(r.Timestamp), r.TagName, r.Address, r.RawValue, r.ScaledValue, Enum.Parse<Quality>(r.Quality));

    // Classes simples com set: é o formato que o Dapper preenche convertendo os tipos de cada banco.
    private sealed class HistoryRow
    {
        public DateTime Timestamp { get; set; }
        public string TagName { get; set; } = "";
        public string Address { get; set; } = "";
        public double? RawValue { get; set; }
        public double? ScaledValue { get; set; }
        public string Quality { get; set; } = "";
    }

    private sealed class CommandRow
    {
        public DateTime Timestamp { get; set; }
        public string TagName { get; set; } = "";
        public double CommandValue { get; set; }
        public string Status { get; set; } = "";
        public string? ErrorMessage { get; set; }
    }
}
