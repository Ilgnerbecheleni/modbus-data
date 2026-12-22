using System.Data;
using System.Data.Common;

namespace MiniScada.Infrastructure.Persistence;

/// <summary>
/// O que muda de um banco para outro. O fluxo (abrir, gravar em lote, consultar) é igual para todos
/// e fica em <see cref="SqlRepository"/>.
/// </summary>
internal abstract class SqlDialect
{
    public abstract DbConnection CreateConnection();

    /// <summary>Conexão fora do pool, para o teste medir uma abertura de verdade.</summary>
    public abstract DbConnection CreateTestConnection();

    /// <summary>Fecha as conexões ociosas mantidas pelo driver.</summary>
    public abstract void ClearPool();

    /// <summary>Cada item é um comando que não faz nada se o objeto já existe.</summary>
    public abstract IReadOnlyList<string> CreateSchema { get; }

    public abstract string VersionQuery { get; }

    /// <summary>Protege nomes como Timestamp e Status, que são palavras reservadas em alguns bancos.</summary>
    public virtual string Quote(string name) => $"\"{name}\"";

    /// <summary>Monta "as N primeiras linhas". O texto recebido começa em SELECT.</summary>
    public virtual string Limit(string select) => $"{select} LIMIT @limit";

    public virtual DbType TimestampType => DbType.DateTime;
}
