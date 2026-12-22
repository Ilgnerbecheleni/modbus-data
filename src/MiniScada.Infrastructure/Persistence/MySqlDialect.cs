using System.Data.Common;
using MiniScada.Domain.Storage;
using MySqlConnector;

namespace MiniScada.Infrastructure.Persistence;

/// <summary>Atende MySQL e MariaDB.</summary>
internal sealed class MySqlDialect(ExternalDbSettings settings) : SqlDialect
{
    private readonly string _connectionString = Build(settings, pooling: true);

    public override DbConnection CreateConnection() => new MySqlConnection(_connectionString);
    public override DbConnection CreateTestConnection() => new MySqlConnection(Build(settings, pooling: false));

    public override void ClearPool()
    {
        using var connection = new MySqlConnection(_connectionString);
        MySqlConnection.ClearPool(connection);
    }

    // InnoDB é o que garante a transação do lote; utf8mb4 aceita acentos e símbolos nos nomes.
    public override IReadOnlyList<string> CreateSchema { get; } =
    [
        """
        CREATE TABLE IF NOT EXISTS `TagHistory` (
            `Id` BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
            `Timestamp` DATETIME(3) NOT NULL,
            `TagName` VARCHAR(100) NOT NULL,
            `Address` VARCHAR(10) NOT NULL,
            `RawValue` DOUBLE NULL,
            `ScaledValue` DOUBLE NULL,
            `Quality` VARCHAR(10) NOT NULL,
            INDEX `IX_TagHistory_TagName_Timestamp` (`TagName`, `Timestamp`)
        ) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4
        """,
        """
        CREATE TABLE IF NOT EXISTS `CommandAuditLog` (
            `Id` BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
            `Timestamp` DATETIME(3) NOT NULL,
            `TagName` VARCHAR(100) NOT NULL,
            `CommandValue` DOUBLE NOT NULL,
            `Status` VARCHAR(10) NOT NULL,
            `ErrorMessage` TEXT NULL,
            INDEX `IX_CommandAuditLog_Timestamp` (`Timestamp`)
        ) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4
        """,
    ];

    public override string VersionQuery => "SELECT CONCAT('MySQL ', VERSION())";
    public override string Quote(string name) => $"`{name}`";

    private static string Build(ExternalDbSettings s, bool pooling) => new MySqlConnectionStringBuilder
    {
        Server = s.Host,
        Port = (uint)s.Port,
        Database = s.Database,
        UserID = s.Username,
        Password = s.Password,
        SslMode = s.TrustServerCertificate ? MySqlSslMode.Preferred : MySqlSslMode.VerifyFull,
        // Exigido pelo login padrão do MySQL 8 quando o servidor não tem TLS.
        AllowPublicKeyRetrieval = s.TrustServerCertificate,
        ConnectionTimeout = 5,
        Pooling = pooling,
        ApplicationName = "MiniScada",
    }.ToString();
}
