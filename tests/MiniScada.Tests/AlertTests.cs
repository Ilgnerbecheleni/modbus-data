using MimeKit;
using MiniScada.Application.Alerts;
using MiniScada.Application.Contracts;
using MiniScada.Application.Services;
using MiniScada.Domain.Alerts;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;
using MiniScada.Infrastructure.Email;

namespace MiniScada.Tests;

public class AlertTests
{
    private static readonly TagConfig Temperature = new()
    {
        Name = "Temperatura", Unit = "°C", DecimalPlaces = 1, Address = 1, ReadFunction = ReadFunction.InputRegister, DataType = TagDataType.Float32,
    };
    private static readonly TagConfig Pump = new() { Name = "Bomba", Address = 0, ReadFunction = ReadFunction.Coil, DataType = TagDataType.Bool };
    private static readonly Dictionary<Guid, TagConfig> Tags = new() { [Temperature.Id] = Temperature, [Pump.Id] = Pump };
    private static readonly AlertRule High = new() { Name = "Temperatura alta", TagId = Temperature.Id, Condition = AlertCondition.Above, Limit = 160 };
    private static readonly DateTimeOffset T0 = new(2026, 12, 23, 13, 0, 0, TimeSpan.Zero);

    private static AlertEvaluator With(AlertRule rule)
    {
        var evaluator = new AlertEvaluator();
        evaluator.Configure([rule], Tags);
        return evaluator;
    }

    private static AlertEventKind? Read(AlertEvaluator evaluator, double value, double second, TagConfig? tag = null) =>
        evaluator.Evaluate([ModbusValue.Good(tag ?? Temperature, value, T0.AddSeconds(second))], T0.AddSeconds(second)).SingleOrDefault()?.Kind;

    // ---------- Regras ----------

    [Fact]
    public void Avisa_uma_vez_e_so_normaliza_depois_da_histerese()
    {
        var evaluator = With(High with { Hysteresis = 5 });
        Assert.Null(Read(evaluator, 160, 0)); // igual ao limite não dispara
        Assert.Equal(AlertEventKind.Raised, Read(evaluator, 160.1, 1));
        Assert.Null(Read(evaluator, 170, 2));
        Assert.Null(Read(evaluator, 158, 3)); // dentro da faixa: continua em alerta
        Assert.Null(Read(evaluator, 161, 4));
        Assert.Equal(AlertEventKind.Cleared, Read(evaluator, 155, 5));
        Assert.Empty(evaluator.ActiveRules);
    }

    [Fact]
    public void Espera_o_tempo_seguido_na_condicao()
    {
        var evaluator = With(High with { DelaySeconds = 10 });
        Assert.Null(Read(evaluator, 170, 0));
        Assert.Null(Read(evaluator, 150, 5)); // o pico passou: a contagem recomeça
        Assert.Null(Read(evaluator, 170, 6));
        Assert.Null(Read(evaluator, 170, 15));
        Assert.Equal(AlertEventKind.Raised, Read(evaluator, 170, 16));
    }

    [Fact]
    public void Queda_da_conexao_zera_a_espera_e_nao_encerra_o_alerta()
    {
        var evaluator = With(High with { DelaySeconds = 10 });
        ModbusValue Stale(double second) => ModbusValue.Good(Temperature, 170, T0.AddSeconds(second)).AsStale("caiu");
        Read(evaluator, 170, 0);
        Assert.Empty(evaluator.Evaluate([Stale(1)], T0.AddSeconds(1)));
        Assert.Null(Read(evaluator, 170, 60)); // não vale contar o tempo sem leitura
        Assert.Equal(AlertEventKind.Raised, Read(evaluator, 170, 70));
        Assert.Empty(evaluator.Evaluate([Stale(71)], T0.AddSeconds(71)));
        Assert.Single(evaluator.ActiveRules);
    }

    [Fact]
    public void Repete_enquanto_dura_e_respeita_o_aviso_de_retorno_desligado()
    {
        var evaluator = With(High with { RepeatMinutes = 1, NotifyOnReturn = false });
        Assert.Equal(AlertEventKind.Raised, Read(evaluator, 170, 0));
        Assert.Null(Read(evaluator, 170, 59));
        Assert.Equal(AlertEventKind.Repeated, Read(evaluator, 170, 60));
        Assert.Null(Read(evaluator, 170, 61));
        Assert.Null(Read(evaluator, 100, 62));
        Assert.Empty(evaluator.ActiveRules);
    }

    [Fact]
    public void Condicoes_abaixo_ligada_e_desligada()
    {
        Assert.Equal(AlertEventKind.Raised, Read(With(High with { Condition = AlertCondition.Below, Limit = 20 }), 19.9, 0));
        var off = High with { TagId = Pump.Id, Condition = AlertCondition.Off };
        Assert.Null(Read(With(off), 1, 0, Pump));
        Assert.Equal(AlertEventKind.Raised, Read(With(off), 0, 0, Pump));
        Assert.Equal(AlertEventKind.Raised, Read(With(off with { Condition = AlertCondition.On }), 1, 0, Pump));
    }

    [Fact]
    public void Salvar_outra_coisa_nao_repete_o_aviso_e_tag_excluida_encerra()
    {
        var evaluator = With(High);
        Read(evaluator, 170, 0);
        evaluator.Configure([High, High with { Id = Guid.NewGuid(), Limit = 500 }], Tags);
        Assert.Null(Read(evaluator, 170, 1));
        Assert.Single(evaluator.ActiveRules);
        evaluator.Configure([High], new Dictionary<Guid, TagConfig>());
        Assert.Empty(evaluator.ActiveRules);
    }

    [Fact]
    public void Validacao_da_regra()
    {
        Assert.Empty(High.Validate(Temperature));
        Assert.Equal("TagId", Assert.Single(High.Validate(null)).Field);
        Assert.Equal("Condition", Assert.Single(High.Validate(Pump)).Field);
        Assert.Equal("Condition", Assert.Single((High with { Condition = AlertCondition.On }).Validate(Temperature)).Field);
        Assert.Equal(4, (High with { Name = " ", Hysteresis = -1, DelaySeconds = -1, RepeatMinutes = -1 }).Validate(Temperature).Count);
    }

    // ---------- E-mail ----------

    [Fact]
    public void Texto_do_email_em_portugues_e_html_escapado()
    {
        AlertEvent Event(string name) => new(AlertEventKind.Raised, High with { Name = name }, Temperature, 1165.25, T0);
        var zone = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(-3), "t", "t");
        var one = AlertEmail.Compose([Event("Forno <b>1</b>")], zone);
        Assert.Matches(@"^\[Alerta\] Forno <b>1</b>: 1\.165,[23] °C$", one.Subject);
        Assert.Contains("23/12/2026 10:00:00", one.Text);
        Assert.Contains("acima de 160,0 °C", one.Text);
        Assert.Contains("Forno &lt;b&gt;1&lt;/b&gt;", one.Html);
        Assert.Equal("[Alerta] 2 avisos do supervisório", AlertEmail.Compose([Event("a"), Event("b")], zone).Subject);
    }

    [Fact]
    public void Configuracao_valida_enderecos_e_esconde_a_senha()
    {
        var config = Config(25) with { Password = "s3gr3do" };
        Assert.Empty(config.Validate());
        Assert.DoesNotContain("s3gr3do", config.ToString());
        Assert.Equal(5, new EmailConfig { Port = 0, Recipients = ["sem-arroba", "Ana <ana@x.com>"] }.Validate().Count);

        var input = new EmailConfigInput(true, " h ", 25, SmtpSecurity.None, "u", null, "a@b.c", "", ["x@y.z", " X@y.z ", ""]);
        Assert.Equal(("h", "s3gr3do", 1), (input.ToConfig(config).Host, input.ToConfig(config).Password, input.ToConfig(config).Recipients.Count));
        Assert.Equal("", (input with { Username = "" }).ToConfig(config).Password);
        Assert.DoesNotContain("s3gr3do", (input with { Password = "s3gr3do" }).ToString());
    }

    // ---------- Envio de verdade, contra um servidor local ----------

    private static EmailConfig Config(int port) => new()
    {
        Enabled = true, Host = "127.0.0.1", Port = port, Security = SmtpSecurity.None, Username = "operador", Password = "s3gr3do",
        FromAddress = "scada@fabrica.test", Recipients = ["ana@fabrica.test", "beto@fabrica.test"],
    };

    private static async Task<(EmailTestResult Result, FakeSmtpServer Server)> Test(Func<EmailConfig, EmailConfig> change, Action<FakeSmtpServer>? setup = null)
    {
        var server = new FakeSmtpServer();
        setup?.Invoke(server);
        await using var service = new AlertService(new MailKitEmailSender(), new EventLog(TimeProvider.System), TimeProvider.System);
        var result = await service.TestAsync(change(Config(server.Port)), default);
        server.Dispose();
        return (result, server);
    }

    [Fact]
    public async Task Teste_faz_login_e_entrega_a_todos()
    {
        var (result, server) = await Test(c => c);
        Assert.Equal(new(true, null, null), result);
        Assert.Equal("|operador|s3gr3do", server.Login);
        Assert.Equal(["ana@fabrica.test", "beto@fabrica.test"], Assert.Single(server.Received).Recipients);
    }

    [Fact]
    public async Task Destinatario_recusado_nao_impede_os_outros()
    {
        var (result, server) = await Test(c => c with { Recipients = ["recusado@fabrica.test", "ana@fabrica.test"] });
        Assert.False(result.Success);
        Assert.Equal("recusado@fabrica.test", result.ErrorMessage);
        Assert.Equal(["ana@fabrica.test"], Assert.Single(server.Received).Recipients);
    }

    [Fact]
    public async Task Cada_falha_explica_o_que_conferir()
    {
        Assert.Contains("usuário ou a senha", (await Test(c => c, s => s.RejectLogin = true)).Result.Hint);
        Assert.Contains("todos os destinatários", (await Test(c => c with { Recipients = ["recusado@x.test"] })).Result.Hint);
        Assert.Contains("STARTTLS", (await Test(c => c with { Security = SmtpSecurity.StartTls })).Result.Hint);
        Assert.Contains("recusou a conexão", (await Test(c => c with { Port = 1 })).Result.Hint);
    }

    [Fact]
    public async Task Certificado_nao_confiavel_e_recusado_antes_do_login()
    {
        var (result, server) = await Test(c => c with { Host = "localhost", Security = SmtpSecurity.StartTls }, s => s.OfferStartTls = true);
        Assert.Contains("certificado", result.Hint);
        Assert.Null(server.Login);
    }

    [Fact]
    public async Task Servidor_fora_guarda_o_aviso_e_salvar_a_configuracao_tenta_na_hora()
    {
        using var server = new FakeSmtpServer { RejectMessages = true };
        var service = new AlertService(new MailKitEmailSender(), new EventLog(TimeProvider.System), TimeProvider.System);
        service.Configure(Config(server.Port), [High], Tags);
        service.Start();
        service.Process([ModbusValue.Good(Temperature, 170, T0)]);
        await Until(() => service.Status is { Pending: 1, LastError: not null });
        Assert.Equal([High.Id], service.Status.ActiveRules);

        server.RejectMessages = false;
        service.Configure(Config(server.Port), [High], Tags);
        await Until(() => service.Status is { Pending: 0, LastError: null, LastSentAt: not null });

        // O que entrou na fila logo antes de fechar ainda é enviado.
        service.Process([ModbusValue.Good(Temperature, 100, T0)]);
        await service.DisposeAsync();
        var subjects = server.Received.Select(m => MimeMessage.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(m.Data))).Subject);
        Assert.Equal(["[Alerta] Temperatura alta: 170,0 °C", "[Normalizado] Temperatura alta: 100,0 °C"], subjects);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition(), "Tempo esgotado.");
    }
}
