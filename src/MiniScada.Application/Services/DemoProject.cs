using MiniScada.Domain.Dashboards;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Services;

/// <summary>Uma caldeira de exemplo. Os endereços são os do simulador (PlantSimulator).</summary>
public static class DemoProject
{
    public static (IReadOnlyList<TagConfig> Tags, IReadOnlyList<DashboardLayout> Dashboards) Create()
    {
        var pump = Coil("Bomba", 0, "Bomba de alimentação");
        var burner = Coil("Queimador", 1, "Queimador da caldeira");
        var reset = Coil("Zerar totalizador", 2, "Pulso que zera o volume produzido");
        var running = new TagConfig { Name = "Bomba em marcha", Address = 0, ReadFunction = ReadFunction.DiscreteInput, DataType = TagDataType.Bool, Description = "Retorno do contator" };
        var lowLevel = new TagConfig { Name = "Nível baixo", Address = 1, ReadFunction = ReadFunction.DiscreteInput, DataType = TagDataType.Bool, Description = "Chave de nível; bloqueia o queimador" };
        var setpoint = Holding("SP Temperatura", 0, 0.1, "°C", 40, 180, 1, "Temperatura desejada");
        var speed = Holding("Velocidade da bomba", 1, 1, "%", 0, 100, 0, "Referência do inversor");
        var level = Input("Nível", 0, TagDataType.UInt16, 0.1, "%", 1);
        var temperature = Input("Temperatura", 1, TagDataType.Float32, 1, "°C", 1) with { ByteOrder = ByteOrder.WordSwap };
        var pressure = Input("Pressão", 3, TagDataType.UInt16, 0.01, "bar", 2);
        var current = Input("Corrente do motor", 4, TagDataType.UInt16, 0.1, "A", 1);
        var total = Input("Volume produzido", 5, TagDataType.Int32, 1, "L", 0);

        WidgetConfig[] overview =
        [
            new GaugeWidget
            {
                Title = "Temperatura", TagId = temperature.Id, Position = new(0, 0, 3, 4), Min = 0, Max = 200, Color = "#f97316",
                Bands = [new(0, 120, "#22c55e"), new(120, 160, "#eab308"), new(160, 200, "#ef4444")], Alarm = new(null, 160),
            },
            new GaugeWidget
            {
                Title = "Pressão", TagId = pressure.Id, Position = new(3, 0, 3, 4), Min = 0, Max = 12, Color = "#38bdf8",
                Bands = [new(0, 8, "#22c55e"), new(8, 10, "#eab308"), new(10, 12, "#ef4444")], Alarm = new(null, 10),
            },
            new TrendWidget { Title = "Temperatura", TagId = temperature.Id, Position = new(6, 0, 6, 4), Color = "#f97316", MaxPoints = 240 },
            new NumericCardWidget { Title = "Nível do tanque", TagId = level.Id, Position = new(0, 4, 3, 2), Color = "#38bdf8", Alarm = new(20, 90) },
            new NumericCardWidget { Title = "Corrente do motor", TagId = current.Id, Position = new(3, 4, 3, 2), Color = "#a78bfa", Alarm = new(null, 18) },
            new TrendWidget { Title = "Nível do tanque", TagId = level.Id, Position = new(6, 4, 6, 3), Color = "#38bdf8", MaxPoints = 240, Alarm = new(20, 90) },
            new StatusLedWidget { Title = "Bomba", TagId = running.Id, Position = new(0, 6, 3, 2), OnText = "Em marcha", OffText = "Parada" },
            new StatusLedWidget { Title = "Nível baixo", TagId = lowLevel.Id, Position = new(3, 6, 3, 2), OnText = "Nível baixo", OffText = "Normal", OnColor = "#ef4444", OffColor = "#22c55e" },
            new NumericCardWidget { Title = "Volume produzido", TagId = total.Id, Position = new(6, 7, 3, 2), Color = "#34d399" },
            new CommandButtonWidget { Title = "Zerar totalizador", TagId = reset.Id, Position = new(9, 7, 3, 2), Color = "#f59e0b", RequireConfirmation = true },
            new ToggleSwitchWidget { Title = "Bomba", TagId = pump.Id, Position = new(0, 8, 3, 2), Color = "#22c55e" },
            new ToggleSwitchWidget { Title = "Queimador", TagId = burner.Id, Position = new(3, 8, 3, 2), Color = "#f97316", RequireConfirmation = true },
            new SetpointWidget { Title = "Setpoint de temperatura", TagId = setpoint.Id, Position = new(6, 9, 3, 2), Color = "#f97316", Min = 40, Max = 180, Step = 0.5, RequireConfirmation = true },
            new SetpointWidget { Title = "Velocidade da bomba", TagId = speed.Id, Position = new(9, 9, 3, 2), Color = "#38bdf8", Input = SetpointInput.Slider, Min = 0, Max = 100, Step = 1 },
        ];

        return (
            [pump, burner, reset, running, lowLevel, setpoint, speed, level, temperature, pressure, current, total],
            [new DashboardLayout { Name = "Caldeira", Widgets = overview }]);
    }

    private static TagConfig Coil(string name, ushort address, string description) => new()
    {
        Name = name, Description = description, Address = address, ReadFunction = ReadFunction.Coil,
        WriteFunction = WriteFunction.WriteSingleCoil, DataType = TagDataType.Bool, Access = TagAccess.ReadWrite,
    };

    private static TagConfig Holding(string name, ushort address, double gain, string unit, double min, double max, int decimals, string description) => new()
    {
        Name = name, Description = description, Address = address, ReadFunction = ReadFunction.HoldingRegister,
        WriteFunction = WriteFunction.WriteSingleRegister, DataType = TagDataType.UInt16, Access = TagAccess.ReadWrite,
        Gain = gain, Unit = unit, WriteMin = min, WriteMax = max, DecimalPlaces = decimals,
    };

    private static TagConfig Input(string name, ushort address, TagDataType type, double gain, string unit, int decimals) => new()
    {
        Name = name, Address = address, ReadFunction = ReadFunction.InputRegister, DataType = type,
        Gain = gain, Unit = unit, DecimalPlaces = decimals,
    };
}
