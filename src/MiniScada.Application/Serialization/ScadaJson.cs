using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using MiniScada.Domain.Dashboards;

namespace MiniScada.Application.Serialization;

/// <summary>
/// Regras únicas de JSON para a ponte com a tela e para os arquivos em disco.
/// Ficam aqui, e não como atributos nos modelos, para o Domain não saber que JSON existe.
/// </summary>
public static class ScadaJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) // camelCase
        {
            // Sem isto, um null vindo do JavaScript entraria em uma string não anulável.
            RespectNullableAnnotations = true,
            // Sem isto, um parâmetro ausente em um record posicional viraria 0 em silêncio.
            RespectRequiredConstructorParameters = true,
            // O JavaScript não garante que "type" venha primeiro no objeto.
            AllowOutOfOrderMetadataProperties = true,
            // Números devem chegar como número: "10" entre aspas é erro da tela.
            NumberHandling = JsonNumberHandling.Strict,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ConfigureWidgets } },
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }

    private static void ConfigureWidgets(JsonTypeInfo info)
    {
        if (info.Type == typeof(WidgetConfig))
        {
            info.PolymorphismOptions = new JsonPolymorphismOptions
            {
                TypeDiscriminatorPropertyName = "type",
                UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
                DerivedTypes =
                {
                    new JsonDerivedType(typeof(NumericCardWidget), "numericCard"),
                    new JsonDerivedType(typeof(GaugeWidget), "gauge"),
                    new JsonDerivedType(typeof(TankWidget), "tank"),
                    new JsonDerivedType(typeof(StatusLedWidget), "statusLed"),
                    new JsonDerivedType(typeof(TrendWidget), "trend"),
                    new JsonDerivedType(typeof(CommandButtonWidget), "commandButton"),
                    new JsonDerivedType(typeof(ToggleSwitchWidget), "toggleSwitch"),
                    new JsonDerivedType(typeof(SetpointWidget), "setpoint"),
                },
            };
        }
    }
}
