using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using MiniScada.Application.Contracts;
using MiniScada.Application.Serialization;
using MiniScada.Domain.Dashboards;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;

namespace MiniScada.Tests;

public class ContractTests
{
    private static readonly GridPosition Pos = new(0, 0, 3, 2);

    private static readonly DashboardLayout AllWidgets = new()
    {
        Name = "Caldeira",
        Widgets =
        [
            new NumericCardWidget { Position = Pos, Icon = ProcessIcon.Humidity, Alarm = new(10, 90) },
            new GaugeWidget { Position = Pos, Bands = [new(0, 60, "#22c55e"), new(60, 100, "#ef4444")] },
            new TankWidget { Position = Pos, Max = 5000, Alarm = new(500, 4500) },
            new StatusLedWidget { Position = Pos },
            new TrendWidget { Position = Pos },
            new CommandButtonWidget { Position = Pos },
            new ToggleSwitchWidget { Position = Pos, RequireConfirmation = true },
            new SetpointWidget { Position = Pos, Input = SetpointInput.Slider },
        ],
    };

    private static T? Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, ScadaJson.Options);
    private static string Write<T>(T value) => JsonSerializer.Serialize(value, ScadaJson.Options);

    [Fact]
    public void Todos_os_widgets_sobrevivem_a_ida_e_volta()
    {
        var json = Write(AllWidgets);
        var back = Parse<DashboardLayout>(json)!;
        Assert.Equal(AllWidgets.Widgets.Select(w => w.GetType()), back.Widgets.Select(w => w.GetType()));
        Assert.Equal(json, Write(back));
        Assert.Empty(back.Validate(new Dictionary<Guid, TagConfig>()));
    }

    [Fact]
    public void Discriminador_type_pode_vir_no_fim_do_objeto()
    {
        var widget = Parse<WidgetConfig>("""{"title":"Pressão","position":{"x":0,"y":0,"w":2,"h":2},"max":16,"type":"gauge"}""");
        Assert.Equal(16, Assert.IsType<GaugeWidget>(widget).Max);
    }

    [Fact]
    public void Card_salvo_antes_dos_icones_abre_sem_icone()
    {
        var widget = Parse<WidgetConfig>("""{"type":"numericCard","title":"Corrente","position":{"x":0,"y":0,"w":3,"h":2}}""");
        Assert.Equal(ProcessIcon.None, Assert.IsType<NumericCardWidget>(widget).Icon);
    }

    [Fact]
    public void Icones_sao_iguais_no_TypeScript()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contracts.ts"));
        var body = Regex.Match(source, "type ProcessIcon =(.*?);", RegexOptions.Singleline).Groups[1].Value;
        var typescript = Regex.Matches(body, @"'(\w+)'").Select(m => m.Groups[1].Value);
        Assert.Equal(Enum.GetValues<ProcessIcon>().Select(icon => Write(icon).Trim('"')).Order(), typescript.Order());
    }

    [Theory]
    [InlineData("""{"tagId":"6f2b0c1e-0000-4000-8000-000000000001"}""")]
    [InlineData("""{"tagId":"6f2b0c1e-0000-4000-8000-000000000001","value":"10"}""")]
    [InlineData("""{"tagId":"6f2b0c1e-0000-4000-8000-000000000001","value":null}""")]
    public void Comando_sem_valor_numerico_e_recusado(string json) =>
        Assert.Throws<JsonException>(() => Parse<WriteTagCommand>(json));

    [Fact]
    public void Requisicao_mantem_payload_cru_para_o_roteador()
    {
        var request = Parse<BridgeRequest>("""{"id":"1","type":"command.write","payload":{"tagId":"6f2b0c1e-0000-4000-8000-000000000001","value":42.5}}""")!;
        Assert.Equal(42.5, request.Payload!.Value.Deserialize<WriteTagCommand>(ScadaJson.Options)!.Value);
        Assert.Contains("\"ok\":true", Write(BridgeResponse.Success(request)));
    }

    [Fact]
    public void Switch_recusa_tag_somente_leitura()
    {
        var tag = new TagConfig { Name = "Motor", Address = 0, ReadFunction = ReadFunction.Coil, DataType = TagDataType.Bool };
        var screen = AllWidgets with { Widgets = [new ToggleSwitchWidget { Position = Pos, TagId = tag.Id }] };
        Assert.Single(screen.Validate(new Dictionary<Guid, TagConfig> { [tag.Id] = tag }));
    }

    [Fact]
    public void Tanque_recusa_tag_bool_e_escala_ou_alarme_invertidos()
    {
        var tag = new TagConfig { Name = "Boia", Address = 0, ReadFunction = ReadFunction.Coil, DataType = TagDataType.Bool };
        var tank = new TankWidget { Position = Pos };
        Assert.NotNull(tank.CheckTag(tag));
        Assert.Null(tank.CheckTag(tag with { ReadFunction = ReadFunction.InputRegister, DataType = TagDataType.UInt16 }));
        Assert.Empty(tank.CheckOptions());
        Assert.Single((tank with { Min = 100, Max = 0 }).CheckOptions());
        Assert.Single((tank with { Alarm = new(90, 20) }).CheckOptions());
    }

    [Fact]
    public void Senha_do_banco_nao_vai_para_tela_nem_para_log()
    {
        var config = new DbConfig { Provider = DbProvider.PostgreSql, External = new() { Host = "srv", Password = "s3gr3do" } };
        var input = new ExternalDbInput("srv", 5432, "db", "u", "s3gr3do", false);
        Assert.DoesNotContain("s3gr3do", Write(DbConfigView.From(config)));
        Assert.DoesNotContain("s3gr3do", config.ToString());
        Assert.DoesNotContain("s3gr3do", new DbConfigInput(DbProvider.MySql, new(), input).ToString());
    }

    [Fact]
    public void Senha_nula_mantem_a_salva()
    {
        var current = new DbConfig { External = new() { Password = "salva" } };
        var input = new DbConfigInput(DbProvider.MySql, new(), new("srv", 3306, "db", "u", null, false));
        Assert.Equal("salva", input.ToConfig(current).External.Password);
    }

    [Theory]
    [InlineData(typeof(MessageTypes.Requests), "RequestMap")]
    [InlineData(typeof(MessageTypes.Events), "EventMap")]
    public void Nomes_das_mensagens_sao_iguais_no_TypeScript(Type constants, string map)
    {
        var csharp = constants.GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!);
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contracts.ts"));
        var body = Regex.Match(source, $@"interface {map} \{{(.*?)\n\}}", RegexOptions.Singleline).Groups[1].Value;
        var typescript = Regex.Matches(body, @"^  '([\w.]+)':", RegexOptions.Multiline).Select(m => m.Groups[1].Value);
        Assert.Equal(csharp.Order(), typescript.Order());
    }
}
