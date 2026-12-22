using System.Text;
using MiniScada.Domain.Common;

namespace MiniScada.Domain.Storage;

public enum DbProvider { Sqlite, SqlServer, MySql, PostgreSql }

/// <summary>
/// Guarda as duas configurações ao mesmo tempo, para que alternar entre local e externo
/// não apague o que foi digitado. <see cref="Provider"/> diz qual está em uso.
/// </summary>
public sealed record DbConfig
{
    public DbProvider Provider { get; init; } = DbProvider.Sqlite;
    public SqliteSettings Sqlite { get; init; } = new();
    public ExternalDbSettings External { get; init; } = new();

    public bool IsExternal => Provider is not DbProvider.Sqlite;

    public IReadOnlyList<ValidationError> Validate()
    {
        var errors = new List<ValidationError>();
        if (!IsExternal)
        {
            if (string.IsNullOrWhiteSpace(Sqlite.FilePath)) errors.Add(new("Sqlite.FilePath", "Escolha o arquivo .db."));
            return errors;
        }

        if (string.IsNullOrWhiteSpace(External.Host)) errors.Add(new("External.Host", "Informe o host."));
        if (External.Port is < 1 or > 65535) errors.Add(new("External.Port", "A porta deve estar entre 1 e 65535."));
        if (string.IsNullOrWhiteSpace(External.Database)) errors.Add(new("External.Database", "Informe o nome do banco."));
        if (string.IsNullOrWhiteSpace(External.Username)) errors.Add(new("External.Username", "Informe o usuário."));
        return errors;
    }

    public static int DefaultPort(DbProvider provider) => provider switch
    {
        DbProvider.SqlServer => 1433,
        DbProvider.MySql => 3306,
        DbProvider.PostgreSql => 5432,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "SQLite não usa porta."),
    };
}

public sealed record SqliteSettings
{
    public string FilePath { get; init; } = "historico.db";
}

public sealed record ExternalDbSettings
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 1433;
    public string Database { get; init; } = "";
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";

    /// <summary>
    /// Dispensa a conferência do certificado, comum em servidores de chão de fábrica. No MySQL e no
    /// PostgreSQL também aceita servidor sem criptografia, então só deve ser usado em rede confiável.
    /// </summary>
    public bool TrustServerCertificate { get; init; }

    // Todo record gera um ToString() com todas as propriedades. Sem este ajuste,
    // registrar a configuração em log vazaria a senha.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Host = {Host}, Port = {Port}, Database = {Database}, Username = {Username}, Password = ***");
        return true;
    }
}
