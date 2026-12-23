using System.Text.Json;
using MiniScada.Application.Alerts;
using MiniScada.Application.Contracts;
using MiniScada.Application.Modbus;
using MiniScada.Application.Persistence;
using MiniScada.Application.Serialization;
using MiniScada.Application.Services;
using MiniScada.Domain.Alerts;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Infrastructure.Email;
using MiniScada.Infrastructure.Modbus;
using MiniScada.Infrastructure.Persistence;
using MiniScada.Infrastructure.Projects;

namespace MiniScada.Tests;

/// <summary>O sistema inteiro, menos a janela: mensagens JSON, CLP simulado e SQLite.</summary>
public sealed class ServiceTests : IAsyncDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("scada").FullName;
    private readonly EventLog _log = new(TimeProvider.System);
    private ScadaService _service = null!;
    private BridgeRouter _router = null!;

    private sealed class ReversedSecrets : ISecretProtector
    {
        public string Protect(string plain) => new([.. plain.Reverse()]);
        public string Unprotect(string cipher) => Protect(cipher);
    }

    private sealed class FakePicker : IFilePicker
    {
        public string? CsvPath { get; set; }
        public Task<string?> PickSqliteFileAsync() => Task.FromResult<string?>(null);
        public Task<string?> PickCsvFileAsync(string suggestedName) => Task.FromResult(CsvPath);
    }
    private readonly FakePicker _files = new();

    private async Task Open()
    {
        _service = new ScadaService(
            new JsonProjectStore(_folder, new ReversedSecrets(), _log), new DataRepositoryFactory(_folder), new PlantSimulator(),
            new ModbusEngine(_ => new FluentModbusTransport(), _log, TimeProvider.System), new HistorianService(_log, TimeProvider.System),
            new AlertService(new MailKitEmailSender(), _log, TimeProvider.System), _log);
        _router = new BridgeRouter(_service, _files, _log);
        await _service.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task<JsonElement> Send(string type, object? payload = null)
    {
        var json = JsonSerializer.Serialize(new { id = "7", type, payload }, ScadaJson.Options);
        var response = JsonDocument.Parse(await _router.HandleAsync(json)).RootElement;
        Assert.Equal("7", response.GetProperty("id").GetString());
        return response;
    }

    private static bool Ok(JsonElement response) => response.GetProperty("ok").GetBoolean();
    private static string? Code(JsonElement response) => response.GetProperty("error").GetProperty("code").GetString();

    private static async Task Until(Func<Task<bool>> condition, string what)
    {
        for (var i = 0; i < 400; i++)
        {
            if (await condition()) return;
            await Task.Delay(25);
        }
        Assert.Fail($"Tempo esgotado esperando: {what}");
    }

    [Fact]
    public async Task Demonstracao_le_comanda_grava_e_reabre()
    {
        await Open();
        Assert.True(Ok(await Send("historian.save", new HistorianConfig { Enabled = true, IntervalMs = 100 })));
        Assert.True(Ok(await Send("demo.load")));
        Assert.Equal("validation", Code(await Send("demo.load")));

        await Until(() => Task.FromResult(_service.GetState() is { Status.Status: ConnectionStatus.Online, Values.Count: 12 }), "ler as 12 tags");
        Assert.All(_service.GetState().Values, v => Assert.Equal(Quality.Good, v.Quality));

        var setpoint = _service.GetState().Tags.Single(t => t.Name == "SP Temperatura");
        Assert.True(Ok(await Send("command.write", new WriteTagCommand(setpoint.Id, 95.5))));
        await Until(() => Task.FromResult(_service.GetState().Values.Single(v => v.TagId == setpoint.Id).ScaledValue == 95.5), "ler o setpoint");
        Assert.Equal("validation", Code(await Send("command.write", new WriteTagCommand(setpoint.Id, 500))));

        await Until(async () => (await Send("audit.list", new AuditQuery(10))).GetProperty("payload").GetArrayLength() == 2, "auditar");
        await _service.DisposeAsync();

        await using (var repository = new SqliteRepository(Path.Combine(_folder, "historico.db")))
            Assert.NotEmpty(await repository.GetHistoryAsync("Temperatura", DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow));

        await Open(); // reabrir traz tudo de volta e conecta sozinho
        Assert.Single(_service.GetState().Dashboards);
        await Until(() => Task.FromResult(_service.GetState().Status.Status is ConnectionStatus.Online), "conectar ao abrir");
    }

    [Fact]
    public async Task Historico_e_consultado_e_exportado_em_csv()
    {
        await Open();
        await Send("historian.save", new HistorianConfig { Enabled = true, IntervalMs = 100 });
        await Send("demo.load");
        var ids = _service.GetState().Tags.Where(t => t.Name is "Temperatura" or "Bomba").Select(t => t.Id).ToList();
        HistoryQuery Period() => new(ids, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);
        await Until(async () => await Send("history.list", Period()) is var r && Ok(r) && r.GetProperty("payload").GetArrayLength() >= 6, "gravar leituras");

        var series = (await Send("history.query", Period())).GetProperty("payload");
        Assert.Equal(2, series.GetArrayLength());
        Assert.All(series.EnumerateArray(), s => Assert.True(s.GetProperty("stats").GetProperty("count").GetInt64() >= 3));

        var export = new HistoryExport(ids, Period().From, Period().To, CsvLayout.TagPerColumn, CsvFormat.Brazilian);
        Assert.Equal(JsonValueKind.Null, (await Send("history.export", export)).GetProperty("payload").GetProperty("filePath").ValueKind);

        _files.CsvPath = Path.Combine(_folder, "saida.csv");
        Assert.True(Ok(await Send("history.export", export)));
        var bytes = File.ReadAllBytes(_files.CsvPath);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes.Take(3));
        var lines = File.ReadAllLines(_files.CsvPath);
        Assert.Equal("Data/hora;Milissegundos;Bomba;Temperatura (°C)", lines[0]);
        Assert.Matches(@"^\d\d/\d\d/\d{4} \d\d:\d\d:\d\d;\d{1,3};[01];\d+(,\d+)?$", lines[1]);

        // Sem leituras no período, o arquivo anterior fica intacto e nada sobra na pasta.
        var empty = export with { From = DateTimeOffset.UnixEpoch, To = DateTimeOffset.UnixEpoch.AddDays(1) };
        Assert.Equal("notFound", Code(await Send("history.export", empty)));
        Assert.Equal(bytes, File.ReadAllBytes(_files.CsvPath));
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));

        Assert.Equal("validation", Code(await Send("history.query", Period() with { TagIds = [] })));
        Assert.Equal("validation", Code(await Send("history.query", Period() with { To = DateTimeOffset.UnixEpoch })));
    }

    [Fact]
    public async Task Alerta_da_tag_chega_por_email_e_a_senha_fica_cifrada()
    {
        using var smtp = new FakeSmtpServer();
        await Open();
        Assert.True(Ok(await Send("demo.load")));
        var temperature = _service.GetState().Tags.Single(t => t.Name == "Temperatura");
        var rule = new AlertRule { Name = "Caldeira ligada", TagId = temperature.Id, Condition = AlertCondition.Above, Limit = -100 };
        Assert.True(Ok(await Send("alert.saveRule", rule)));
        Assert.Equal("validation", Code(await Send("alert.saveRule", rule with { Condition = AlertCondition.On })));

        var email = new EmailConfigInput(true, "127.0.0.1", smtp.Port, SmtpSecurity.None, "u", "s3gr3do", "scada@x.test", "SCADA", ["ana@x.test"]);
        var saved = await Send("alert.saveEmail", email);
        Assert.True(saved.GetProperty("payload").GetProperty("hasPassword").GetBoolean());
        Assert.DoesNotContain("s3gr3do", (await Send("app.getState")).ToString());
        await Until(() => Task.FromResult(smtp.Received.Count == 1), "receber o e-mail");
        await _service.DisposeAsync();
        Assert.DoesNotContain("s3gr3do", File.ReadAllText(Path.Combine(_folder, "projeto.json")));

        await Open();
        Assert.Equal(rule, Assert.Single(_service.GetState().Alerts.Rules));
        await Until(() => Task.FromResult(smtp.Received.Count == 2), "avisar de novo ao reabrir");
        Assert.Equal("|u|s3gr3do", smtp.Login);
        Assert.True(Ok(await Send("alert.deleteRule", new DeleteById(rule.Id))));
        Assert.Empty(_service.GetState().Alerts.Rules);
    }

    [Fact]
    public async Task Toda_mensagem_do_contrato_tem_quem_atenda()
    {
        await Open();
        var declared = typeof(MessageTypes.Requests).GetFields().Select(f => (string)f.GetRawConstantValue()!);
        Assert.Equal(declared.Order(), _router.HandledTypes.Order());
    }

    [Theory]
    [InlineData("isto não é json", "invalidMessage")]
    [InlineData("null", "invalidMessage")]
    [InlineData("""{"id":"1","type":"nada"}""", "unknownType")]
    [InlineData("""{"id":"1","type":"tag.delete"}""", "invalidMessage")]
    [InlineData("""{"id":"1","type":"command.write","payload":{"tagId":"6f2b0c1e-0000-4000-8000-000000000001","value":1}}""", "notFound")]
    public async Task Mensagem_ruim_vira_resposta_de_erro(string json, string code)
    {
        await Open();
        Assert.Equal(code, Code(JsonDocument.Parse(await _router.HandleAsync(json)).RootElement));
    }

    [Fact]
    public async Task Senha_vai_cifrada_para_o_disco_e_projeto_corrompido_usa_a_copia()
    {
        await Open();
        var external = new ExternalDbInput("127.0.0.1", 1, "db", "u", "s3gr3do", true);
        var saved = await Send("db.save", new DbConfigInput(DbProvider.MySql, new(), external));
        Assert.True(saved.GetProperty("payload").GetProperty("external").GetProperty("hasPassword").GetBoolean());
        Assert.True(Ok(await Send("historian.save", new HistorianConfig())));
        await _service.DisposeAsync();

        var file = Path.Combine(_folder, "projeto.json");
        Assert.DoesNotContain("s3gr3do", File.ReadAllText(file));
        File.WriteAllText(file, "{ quebrado");
        await Open();
        Assert.True(_service.GetState().Database.External.HasPassword);
        Assert.Single(Directory.GetFiles(_folder, "*.corrompido-*"));
    }

    [Fact]
    public async Task Banco_fora_do_ar_segura_os_dados_e_grava_quando_volta()
    {
        await Open();
        var repository = new FlakyRepository();
        var time = new ManualTime();
        await using var historian = new HistorianService(_log, time);
        await historian.UseRepositoryAsync(repository);
        historian.Record(new CommandAuditEntry(DateTimeOffset.UtcNow, "Motor", 1, CommandStatus.Success, null));
        await Until(() => Task.FromResult(historian.Status is { State: HistorianState.Error, Pending: 1 }), "acusar o erro");
        repository.Online = true;
        await Until(() => { time.Advance(TimeSpan.FromSeconds(6)); return Task.FromResult(repository.Commands.Count == 1); }, "gravar");
        await Until(() => Task.FromResult(historian.Status.State is HistorianState.Disabled), "limpar o erro");
    }

    /// <summary>Relógio controlado pelo teste, para não esperar os 5 s entre tentativas.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly List<(DateTimeOffset Due, Action Fire)> _timers = [];
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_timers) if (dueTime != Timeout.InfiniteTimeSpan) _timers.Add((_now + dueTime, () => callback(state)));
            return new Noop();
        }

        public void Advance(TimeSpan by)
        {
            List<(DateTimeOffset Due, Action Fire)> due;
            lock (_timers)
            {
                _now += by;
                due = [.. _timers.Where(t => t.Due <= _now)];
                _timers.RemoveAll(t => t.Due <= _now);
            }
            foreach (var timer in due) timer.Fire();
        }

        private sealed class Noop : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class FlakyRepository : IDataRepository
    {
        public volatile bool Online;
        public List<CommandAuditEntry> Commands { get; } = [];
        private void Check() { if (!Online) throw new IOException("banco fora do ar"); }
        public Task InitializeAsync(CancellationToken cancellationToken) { Check(); return Task.CompletedTask; }
        public Task AddCommandAsync(CommandAuditEntry entry, CancellationToken cancellationToken) { Check(); Commands.Add(entry); return Task.CompletedTask; }
        public Task AddHistoryAsync(IReadOnlyCollection<TagHistoryEntry> entries, CancellationToken cancellationToken) { Check(); return Task.CompletedTask; }
        public Task<ConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<TagHistoryEntry>> GetHistoryAsync(string tagName, DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public IAsyncEnumerable<TagHistoryEntry> StreamHistoryAsync(IReadOnlyList<string> tagNames, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<CommandAuditEntry>> GetRecentCommandsAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
