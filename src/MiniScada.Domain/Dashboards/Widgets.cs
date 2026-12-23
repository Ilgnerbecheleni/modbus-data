using MiniScada.Domain.Tags;

namespace MiniScada.Domain.Dashboards;

/// <summary>Posição na grade, nas mesmas unidades do GridStack.</summary>
public sealed record GridPosition(int X, int Y, int W, int H);

/// <summary>Limites Lo/Hi em unidade de engenharia; nulo desliga aquele lado.</summary>
public sealed record AlarmLimits(double? Low, double? High);

/// <summary>Faixa colorida do gauge.</summary>
public sealed record GaugeBand(double From, double To, string Color);

/// <summary>
/// Base de todos os widgets. Faz o papel de uma união discriminada do TypeScript:
/// no JSON, o campo "type" diz qual classe concreta deve ser criada.
/// </summary>
public abstract record WidgetConfig
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; init; } = "";
    public string Color { get; init; } = "#338ced";

    /// <summary>Nulo enquanto o widget recém-solto na tela ainda não foi configurado.</summary>
    public Guid? TagId { get; init; }

    public required GridPosition Position { get; init; }

    /// <summary>Diz por que esta tag não serve para o widget, ou nulo se serve.</summary>
    public virtual string? CheckTag(TagConfig tag) => null;

    /// <summary>Regras próprias de cada widget; vazio quando está tudo certo.</summary>
    public virtual IEnumerable<string> CheckOptions() => [];
}

/// <summary>Base dos widgets que escrevem no CLP.</summary>
public abstract record ControlWidget : WidgetConfig
{
    /// <summary>Pede "Deseja realmente enviar X para a Tag Y?" antes de escrever.</summary>
    public bool RequireConfirmation { get; init; }

    public override string? CheckTag(TagConfig tag) =>
        tag.Access is TagAccess.ReadWrite ? null : $"A tag '{tag.Name}' é somente leitura e não pode ser comandada.";
}

/// <summary>
/// Grandeza ou equipamento que o card representa. O Domain guarda o significado;
/// qual desenho usar é decisão da tela (processIcons.ts).
/// </summary>
public enum ProcessIcon
{
    None,
    Humidity, Temperature, Thermometer, Cooling, Wind, Light, Rain, Sound,
    Electricity, Energy, Battery, Solar, Lamp, Frequency,
    Pressure, Level, Flow, Volume, Water, Fuel, Gas, Steam, Filter,
    Motor, Fan, Speed, Vibration, Heater, Robot, Maintenance,
    Production, Counter, Weight, Time, Distance, Percent, Target, Factory, Truck,
    Chemistry, Ph, Dosing, Agriculture, Environment, Grain, Dairy, Beverage, Recycling,
    Safety, Warning, Siren, Radiation, Door, People,
}

public sealed record NumericCardWidget : WidgetConfig
{
    /// <summary>Projetos salvos antes desta opção não têm o campo e ficam sem ícone.</summary>
    public ProcessIcon Icon { get; init; } = ProcessIcon.None;
    public AlarmLimits? Alarm { get; init; }
    public bool ShowTimestamp { get; init; } = true;

    public override IEnumerable<string> CheckOptions()
    {
        if (Alarm is { Low: { } low, High: { } high } && low >= high)
            yield return "O alarme mínimo deve ser menor que o máximo.";
    }
}

public sealed record GaugeWidget : WidgetConfig
{
    public double Min { get; init; }
    public double Max { get; init; } = 100;
    public IReadOnlyList<GaugeBand> Bands { get; init; } = [];
    public AlarmLimits? Alarm { get; init; }

    public override IEnumerable<string> CheckOptions()
    {
        if (Min >= Max) yield return "O mínimo do mostrador deve ser menor que o máximo.";
        if (Bands.Any(b => b.From >= b.To)) yield return "Há uma faixa de cor com início maior ou igual ao fim.";
        if (Alarm is { Low: { } low, High: { } high } && low >= high)
            yield return "O alarme mínimo deve ser menor que o máximo.";
    }
}

/// <summary>Tanque que enche conforme a leitura. Min é o tanque vazio e Max é o cheio, na unidade da tag.</summary>
public sealed record TankWidget : WidgetConfig
{
    public double Min { get; init; }
    public double Max { get; init; } = 100;
    public AlarmLimits? Alarm { get; init; }

    public override string? CheckTag(TagConfig tag) =>
        tag.DataType is TagDataType.Bool ? "O tanque precisa de uma tag numérica." : null;

    public override IEnumerable<string> CheckOptions()
    {
        if (Min >= Max) yield return "O valor do tanque vazio deve ser menor que o do tanque cheio.";
        if (Alarm is { Low: { } low, High: { } high } && low >= high)
            yield return "O alarme mínimo deve ser menor que o máximo.";
    }
}

public sealed record StatusLedWidget : WidgetConfig
{
    public string OnText { get; init; } = "Ligado";
    public string OffText { get; init; } = "Parado";
    public string OnColor { get; init; } = "#0aac23";
    public string OffColor { get; init; } = "#6f7a80";

    public override string? CheckTag(TagConfig tag) =>
        tag.DataType is TagDataType.Bool ? null : "O sinaleiro precisa de uma tag Bool (coil ou bit de registrador).";
}

public sealed record TrendWidget : WidgetConfig
{
    /// <summary>Os últimos N pontos mantidos na tela.</summary>
    public int MaxPoints { get; init; } = 120;
    public AlarmLimits? Alarm { get; init; }

    public override IEnumerable<string> CheckOptions()
    {
        if (MaxPoints is < 10 or > 5000) yield return "Use de 10 a 5000 pontos na tendência.";
    }
}

public enum ButtonMode
{
    /// <summary>Pulso: escreve OnValue, espera PulseMs e escreve OffValue.</summary>
    Pulse,
    /// <summary>Retentivo: escreve OnValue e deixa assim.</summary>
    Latched,
}

public sealed record CommandButtonWidget : ControlWidget
{
    public ButtonMode Mode { get; init; } = ButtonMode.Pulse;
    public double OnValue { get; init; } = 1;
    public double OffValue { get; init; }
    public int PulseMs { get; init; } = 500;

    public override IEnumerable<string> CheckOptions()
    {
        if (Mode is ButtonMode.Pulse && PulseMs is < 50 or > 10_000) yield return "O pulso deve durar de 50 a 10000 ms.";
    }
}

public sealed record ToggleSwitchWidget : ControlWidget
{
    public string OnText { get; init; } = "Ligado";
    public string OffText { get; init; } = "Desligado";

    public override string? CheckTag(TagConfig tag) =>
        base.CheckTag(tag) ?? (tag.DataType is TagDataType.Bool ? null : "O switch precisa de uma tag Bool.");
}

public enum SetpointInput { Numeric, Slider }

public sealed record SetpointWidget : ControlWidget
{
    public SetpointInput Input { get; init; } = SetpointInput.Numeric;
    public double Min { get; init; }
    public double Max { get; init; } = 100;
    public double Step { get; init; } = 1;

    public override string? CheckTag(TagConfig tag) =>
        base.CheckTag(tag) ?? (tag.DataType is TagDataType.Bool ? "O setpoint precisa de uma tag numérica." : null);

    public override IEnumerable<string> CheckOptions()
    {
        if (Min >= Max) yield return "O mínimo do setpoint deve ser menor que o máximo.";
        if (!(Step > 0)) yield return "O passo deve ser maior que zero.";
    }
}
