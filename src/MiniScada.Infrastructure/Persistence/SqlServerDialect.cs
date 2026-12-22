using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using MiniScada.Domain.Storage;

namespace MiniScada.Infrastructure.Persistence;

internal sealed class SqlServerDialect(ExternalDbSettings settings) : SqlDialect
{
    private readonly string _connectionString = Build(settings, pooling: true);

    public override DbConnection CreateConnection() => new SqlConnection(_connectionString);
    public override DbConnection CreateTestConnection() => new SqlConnection(Build(settings, pooling: false));

    public override void ClearPool()
    {
        using var connection = new SqlConnection(_connectionString);
        SqlConnection.ClearPool(connection);
    }

    public override IReadOnlyList<string> CreateSchema { get; } =
    [
        """
        IF OBJECT_ID(N'TagHistory', N'U') IS NULL
        CREATE TABLE [TagHistory] (
            [Id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
            [Timestamp] DATETIME2(3) NOT NULL,
            [TagName] NVARCHAR(100) NOT NULL,
            [Address] NVARCHAR(10) NOT NULL,
            [RawValue] FLOAT NULL,
            [ScaledValue] FLOAT NULL,
            [Quality] NVARCHAR(10) NOT NULL,
            INDEX [IX_TagHistory_TagName_Timestamp] ([TagName], [Timestamp])
        )
        """,
        """
        IF OBJECT_ID(N'CommandAuditLog', N'U') IS NULL
        CREATE TABLE [CommandAuditLog] (
            [Id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
            [Timestamp] DATETIME2(3) NOT NULL,
            [TagName] NVARCHAR(100) NOT NULL,
            [CommandValue] FLOAT NOT NULL,
            [Status] NVARCHAR(10) NOT NULL,
            [ErrorMessage] NVARCHAR(MAX) NULL,
            INDEX [IX_CommandAuditLog_Timestamp] ([Timestamp])
        )
        """,
    ];

    public override string VersionQuery => "SELECT 'SQL Server ' + CAST(SERVERPROPERTY('ProductVersion') AS NVARCHAR(50))";
    public override string Quote(string name) => $"[{name}]";
    public override string Limit(string select) => $"SELECT TOP (@limit){select["SELECT".Length..]}";

    // O tipo DATETIME antigo arredonda para múltiplos de 3,33 ms.
    public override DbType TimestampType => DbType.DateTime2;

    // Os builders escapam caracteres como ; e aspas, comuns em senhas.
    private static string Build(ExternalDbSettings s, bool pooling) => new SqlConnectionStringBuilder
    {
        DataSource = $"tcp:{s.Host},{s.Port}",
        InitialCatalog = s.Database,
        UserID = s.Username,
        Password = s.Password,
        Encrypt = SqlConnectionEncryptOption.Mandatory,
        TrustServerCertificate = s.TrustServerCertificate,
        ConnectTimeout = 5,
        ConnectRetryCount = 0,
        Pooling = pooling,
        ApplicationName = "MiniScada",
    }.ToString();
}
