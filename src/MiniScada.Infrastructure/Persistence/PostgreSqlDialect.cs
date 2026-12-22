using System.Data.Common;
using MiniScada.Domain.Storage;
using Npgsql;

namespace MiniScada.Infrastructure.Persistence;

internal sealed class PostgreSqlDialect(ExternalDbSettings settings) : SqlDialect
{
    private readonly string _connectionString = Build(settings, pooling: true);

    public override DbConnection CreateConnection() => new NpgsqlConnection(_connectionString);
    public override DbConnection CreateTestConnection() => new NpgsqlConnection(Build(settings, pooling: false));

    public override void ClearPool()
    {
        using var connection = new NpgsqlConnection(_connectionString);
        NpgsqlConnection.ClearPool(connection);
    }

    // Sem aspas, o PostgreSQL converteria os nomes para minúsculas.
    public override IReadOnlyList<string> CreateSchema { get; } =
    [
        """
        CREATE TABLE IF NOT EXISTS "TagHistory" (
            "Id" BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            "Timestamp" TIMESTAMPTZ(3) NOT NULL,
            "TagName" VARCHAR(100) NOT NULL,
            "Address" VARCHAR(10) NOT NULL,
            "RawValue" DOUBLE PRECISION NULL,
            "ScaledValue" DOUBLE PRECISION NULL,
            "Quality" VARCHAR(10) NOT NULL
        )
        """,
        """CREATE INDEX IF NOT EXISTS "IX_TagHistory_TagName_Timestamp" ON "TagHistory" ("TagName", "Timestamp")""",
        """
        CREATE TABLE IF NOT EXISTS "CommandAuditLog" (
            "Id" BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            "Timestamp" TIMESTAMPTZ(3) NOT NULL,
            "TagName" VARCHAR(100) NOT NULL,
            "CommandValue" DOUBLE PRECISION NOT NULL,
            "Status" VARCHAR(10) NOT NULL,
            "ErrorMessage" TEXT NULL
        )
        """,
        """CREATE INDEX IF NOT EXISTS "IX_CommandAuditLog_Timestamp" ON "CommandAuditLog" ("Timestamp")""",
    ];

    public override string VersionQuery => "SELECT 'PostgreSQL ' || current_setting('server_version')";

    private static string Build(ExternalDbSettings s, bool pooling) => new NpgsqlConnectionStringBuilder
    {
        Host = s.Host,
        Port = s.Port,
        Database = s.Database,
        Username = s.Username,
        Password = s.Password,
        SslMode = s.TrustServerCertificate ? SslMode.Prefer : SslMode.VerifyFull,
        Timeout = 5,
        Pooling = pooling,
        ApplicationName = "MiniScada",
    }.ToString();
}
