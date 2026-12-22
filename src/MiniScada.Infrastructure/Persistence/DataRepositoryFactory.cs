using MiniScada.Application.Persistence;
using MiniScada.Domain.Storage;

namespace MiniScada.Infrastructure.Persistence;

/// <summary>Único ponto do sistema que sabe qual classe atende cada banco.</summary>
/// <param name="dataDirectory">Pasta do aplicativo, usada quando o caminho do SQLite é relativo.</param>
public sealed class DataRepositoryFactory(string dataDirectory) : IDataRepositoryFactory
{
    public IDataRepository Create(DbConfig config)
    {
        if (config.IsExternal) return new ExternalDbRepository(config.Provider, config.External);

        // A pasta do aplicativo é criada; uma pasta escolhida pelo usuário precisa existir,
        // para um erro de digitação não gerar pastas perdidas.
        Directory.CreateDirectory(dataDirectory);
        // Com caminho absoluto, Path.Combine ignora o primeiro argumento.
        return new SqliteRepository(Path.Combine(dataDirectory, config.Sqlite.FilePath));
    }
}
