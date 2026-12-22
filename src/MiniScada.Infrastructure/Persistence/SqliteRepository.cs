using System.Data.Common;
using Microsoft.Data.Sqlite;
using MiniScada.Application.Contracts;

namespace MiniScada.Infrastructure.Persistence;

/// <summary>Histórico em um arquivo local.</summary>
/// <remarks>
/// O SQLite não tem E/S assíncrona: os métodos Async rodam na thread de quem chama.
/// Por isso o HistorianService grava em uma tarefa própria, sem atrasar o polling.
/// </remarks>
public sealed class SqliteRepository(string filePath) : SqlRepository(new SqliteDialect(filePath))
{
    public override async Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        // Task.Run tira o trabalho síncrono da thread da janela, que chama este método pelo botão.
        var problem = await Task.Run(CheckFile, cancellationToken);
        if (problem is not null) return ConnectionFailureClassifier.ToResult(problem);

        // Arquivo novo: basta saber que a pasta aceita gravação; o banco nasce no InitializeAsync.
        return File.Exists(filePath)
            ? await Task.Run(() => base.TestConnectionAsync(cancellationToken), cancellationToken)
            : await TestInMemoryAsync(cancellationToken);
    }

    private Exception? CheckFile()
    {
        try
        {
            if (File.Exists(filePath))
            {
                // Abrir para escrita revela arquivo somente leitura, que o SQLite só acusaria ao gravar.
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                return null;
            }

            var folder = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
            var probe = Path.Combine(folder, $".scada-{Guid.NewGuid():N}.tmp");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ex;
        }
    }

    private static async Task<ConnectionTestResult> TestInMemoryAsync(CancellationToken cancellationToken)
    {
        await using var memory = new SqliteRepository(":memory:");
        return await memory.TestOpenAsync(cancellationToken);
    }

    private Task<ConnectionTestResult> TestOpenAsync(CancellationToken cancellationToken) => base.TestConnectionAsync(cancellationToken);

    private sealed class SqliteDialect(string filePath) : SqlDialect
    {
        private readonly string _connectionString = Build(filePath, pooling: true);

        public override DbConnection CreateConnection() => new SqliteConnection(_connectionString);
        public override DbConnection CreateTestConnection() => new SqliteConnection(Build(filePath, pooling: false));

        public override void ClearPool()
        {
            using var connection = new SqliteConnection(_connectionString);
            SqliteConnection.ClearPool(connection);
        }

        public override IReadOnlyList<string> CreateSchema { get; } =
        [
            // WAL deixa a tela consultar o histórico enquanto uma gravação está em andamento.
            "PRAGMA journal_mode = WAL",
            """
            CREATE TABLE IF NOT EXISTS "TagHistory" (
                "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                "Timestamp" TEXT NOT NULL,
                "TagName" TEXT NOT NULL,
                "Address" TEXT NOT NULL,
                "RawValue" REAL NULL,
                "ScaledValue" REAL NULL,
                "Quality" TEXT NOT NULL
            )
            """,
            """CREATE INDEX IF NOT EXISTS "IX_TagHistory_TagName_Timestamp" ON "TagHistory" ("TagName", "Timestamp")""",
            """
            CREATE TABLE IF NOT EXISTS "CommandAuditLog" (
                "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                "Timestamp" TEXT NOT NULL,
                "TagName" TEXT NOT NULL,
                "CommandValue" REAL NOT NULL,
                "Status" TEXT NOT NULL,
                "ErrorMessage" TEXT NULL
            )
            """,
            """CREATE INDEX IF NOT EXISTS "IX_CommandAuditLog_Timestamp" ON "CommandAuditLog" ("Timestamp")""",
        ];

        // Ler sqlite_master obriga o SQLite a abrir o arquivo e recusar o que não for um banco.
        public override string VersionQuery => "SELECT 'SQLite ' || sqlite_version() FROM (SELECT count(*) FROM sqlite_master)";

        private static string Build(string path, bool pooling) =>
            new SqliteConnectionStringBuilder { DataSource = path, Pooling = pooling }.ToString();
    }
}
