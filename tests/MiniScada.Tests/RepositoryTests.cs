using MiniScada.Application.Contracts;
using MiniScada.Application.Persistence;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Infrastructure.Persistence;

namespace MiniScada.Tests;

/// <summary>
/// Os mesmos testes para todos os bancos. SQLite roda sempre; um banco externo só entra quando a variável
/// SCADA_TEST_SQLSERVER, SCADA_TEST_MYSQL ou SCADA_TEST_POSTGRESQL traz "host;porta;banco;usuário;senha".
/// Use um banco só de testes.
/// </summary>
public sealed class RepositoryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("scada").FullName;
    private static readonly DateTimeOffset T0 = new(2026, 3, 1, 9, 30, 0, 127, TimeSpan.FromHours(-3));

    public static TheoryData<DbProvider> Providers
    {
        get
        {
            var data = new TheoryData<DbProvider>();
            foreach (var provider in Enum.GetValues<DbProvider>())
                if (provider is DbProvider.Sqlite || Variable(provider) is not null) data.Add(provider);
            return data;
        }
    }

    public static TheoryData<DbProvider> External
    {
        get
        {
            var data = new TheoryData<DbProvider>();
            foreach (var provider in Enum.GetValues<DbProvider>())
                if (provider is not DbProvider.Sqlite) data.Add(provider);
            return data;
        }
    }

    private static string? Variable(DbProvider provider) =>
        Environment.GetEnvironmentVariable($"SCADA_TEST_{provider.ToString().ToUpperInvariant()}");

    private static ExternalDbSettings Settings(DbProvider provider)
    {
        var p = Variable(provider)!.Split(';', 5);
        return new() { Host = p[0], Port = int.Parse(p[1]), Database = p[2], Username = p[3], Password = p[4], TrustServerCertificate = true };
    }

    private IDataRepository Create(DbProvider provider) => new DataRepositoryFactory(_folder).Create(new()
    {
        Provider = provider,
        External = provider is DbProvider.Sqlite ? new() : Settings(provider),
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Historico_volta_igual_ao_gravado(DbProvider provider)
    {
        await using var repository = Create(provider);
        await repository.InitializeAsync();
        await repository.InitializeAsync(); // a segunda vez não pode falhar

        var tag = $"Pressão_{Guid.NewGuid():N}";
        var entries = Enumerable.Range(0, 450)
            .Select(i => new TagHistoryEntry(T0.AddMilliseconds(i), tag, "400011", i, i * 0.1, Quality.Good))
            .Append(new(T0.AddSeconds(1), tag, "400011", null, null, Quality.Bad))
            .ToList();
        await repository.AddHistoryAsync(entries);
        await repository.AddHistoryAsync([]);

        Assert.Equal(entries, await repository.GetHistoryAsync(tag, T0, T0.AddHours(1)));
        Assert.Equal(entries.TakeLast(3), await repository.GetHistoryAsync(tag, T0, T0.AddHours(1), limit: 3));
        Assert.Equal(entries.Skip(10).Take(6), await repository.GetHistoryAsync(tag, T0.AddMilliseconds(10), T0.AddMilliseconds(15)));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Leitura_aos_poucos_junta_as_tags_em_ordem_de_horario(DbProvider provider)
    {
        await using var repository = Create(provider);
        await repository.InitializeAsync();
        var id = Guid.NewGuid().ToString("N");
        TagHistoryEntry Entry(string tag, int ms) => new(T0.AddMilliseconds(ms), $"{tag}_{id}", "400001", ms, ms, Quality.Good);
        await repository.AddHistoryAsync([Entry("A", 0), Entry("A", 20), Entry("A", 40), Entry("B", 10), Entry("B", 30), Entry("C", 15)]);

        var found = new List<TagHistoryEntry>();
        await foreach (var entry in repository.StreamHistoryAsync([$"A_{id}", $"B_{id}"], T0, T0.AddMilliseconds(30))) found.Add(entry);
        Assert.Equal([Entry("A", 0), Entry("B", 10), Entry("A", 20), Entry("B", 30)], found);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Lote_com_erro_nao_deixa_metade_gravada(DbProvider provider)
    {
        await using var repository = Create(provider);
        await repository.InitializeAsync();
        var tag = $"Lote_{Guid.NewGuid():N}";
        var entries = Enumerable.Range(0, 250)
            .Select(i => new TagHistoryEntry(T0, tag, i == 249 ? null! : "400001", i, i, Quality.Good)).ToList();

        await Assert.ThrowsAnyAsync<Exception>(() => repository.AddHistoryAsync(entries));
        Assert.Empty(await repository.GetHistoryAsync(tag, T0, T0));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Auditoria_registra_sucesso_e_falha(DbProvider provider)
    {
        await using var repository = Create(provider);
        await repository.InitializeAsync();
        var now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var tag = $"Motor_{Guid.NewGuid():N}";
        CommandAuditEntry ok = new(now, tag, 1, CommandStatus.Success, null);
        CommandAuditEntry failed = new(now, tag, 0.5, CommandStatus.Failed, "Robert'); DROP TABLE TagHistory;-- ação");
        await repository.AddCommandAsync(ok);
        await repository.AddCommandAsync(failed);

        Assert.Equal([failed, ok], (await repository.GetRecentCommandsAsync(20)).Where(c => c.TagName == tag));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Teste_de_conexao_devolve_latencia_e_versao(DbProvider provider)
    {
        await using var repository = Create(provider);
        await repository.InitializeAsync();
        var result = await repository.TestConnectionAsync();
        Assert.True(result.Success, result.ErrorMessage);
        Assert.InRange(result.LatencyMs!.Value, 0, 5000);
        Assert.Matches(@"\d+\.\d+", result.ServerVersion);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Senha_e_banco_errados_sao_identificados(DbProvider provider)
    {
        if (provider is DbProvider.Sqlite) return;
        var settings = Settings(provider);
        await Expect(ConnectionFailure.Authentication, provider, settings with { Password = "errada" });
        await Expect(ConnectionFailure.DatabaseNotFound, provider, settings with { Database = "nao_existe" });
        await Expect(ConnectionFailure.Certificate, provider, settings with { TrustServerCertificate = false });
    }

    [Theory]
    [MemberData(nameof(External))]
    public async Task Porta_fechada_e_host_inexistente_sao_identificados(DbProvider provider)
    {
        var settings = new ExternalDbSettings { Host = "127.0.0.1", Port = 1, Database = "x", Username = "x", Password = "x", TrustServerCertificate = true };
        await Expect(ConnectionFailure.PortClosed, provider, settings);
        await Expect(ConnectionFailure.HostNotFound, provider, settings with { Host = "servidor.invalid" });
    }

    private static async Task Expect(ConnectionFailure expected, DbProvider provider, ExternalDbSettings settings)
    {
        await using var repository = new ExternalDbRepository(provider, settings);
        var result = await repository.TestConnectionAsync();
        Assert.False(result.Success);
        Assert.True(expected == result.Failure, $"{provider}: esperado {expected}, veio {result.Failure}: {result.ErrorMessage}");
        Assert.NotEmpty(result.ErrorMessage!);
        Assert.DoesNotContain(settings.Password, result.ErrorMessage);
    }

    [Fact]
    public async Task Teste_do_SQLite_nao_cria_arquivo()
    {
        await using var repository = new SqliteRepository(Path.Combine(_folder, "novo.db"));
        Assert.True((await repository.TestConnectionAsync()).Success);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task SQLite_acusa_pasta_inexistente_e_arquivo_que_nao_e_banco()
    {
        var text = Path.Combine(_folder, "notas.db");
        File.WriteAllText(text, new string('x', 5000));
        foreach (var path in new[] { text, Path.Combine(_folder, "nao", "existe.db") })
        {
            await using var repository = new SqliteRepository(path);
            Assert.Equal(ConnectionFailure.File, (await repository.TestConnectionAsync()).Failure);
        }
    }

    [Fact]
    public async Task Arquivo_SQLite_e_liberado_ao_trocar_de_banco()
    {
        var path = Path.Combine(_folder, "troca.db");
        await using (var repository = new SqliteRepository(path)) await repository.InitializeAsync();
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
}
