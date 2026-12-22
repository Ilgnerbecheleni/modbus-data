using MiniScada.Domain.Tags;

namespace MiniScada.Domain.Modbus;

public enum Quality
{
    /// <summary>Lido com sucesso no último ciclo.</summary>
    Good,
    /// <summary>Último valor conhecido: a conexão caiu depois da leitura.</summary>
    Stale,
    /// <summary>Sem valor confiável.</summary>
    Bad,
}

/// <summary>
/// Fotografia de uma tag em um instante. Todos os tipos suportados cabem em <c>double</c>
/// sem perda, então o resto do sistema lida com um único tipo numérico (Bool vira 0 ou 1).
/// </summary>
public sealed record ModbusValue
{
    // Construtor privado: só as fábricas abaixo criam valores, e sempre coerentes com a qualidade.
    private ModbusValue() { }

    public required Guid TagId { get; init; }
    public required string TagName { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public required Quality Quality { get; init; }
    public double? RawValue { get; init; }
    public double? ScaledValue { get; init; }
    public string? Error { get; init; }

    public static ModbusValue Good(TagConfig tag, double raw, DateTimeOffset timestamp)
    {
        var scaled = tag.ToEngineering(raw);
        // Um Float32 com bytes na ordem errada pode virar NaN ou infinito, que nem existem em JSON.
        if (!double.IsFinite(raw) || !double.IsFinite(scaled))
            return Bad(tag, "Valor não numérico. Confira o tipo de dado e a ordem dos bytes.", timestamp);

        return new ModbusValue
        {
            TagId = tag.Id,
            TagName = tag.Name,
            Timestamp = timestamp,
            Quality = Quality.Good,
            RawValue = raw,
            ScaledValue = scaled,
        };
    }

    public static ModbusValue Bad(TagConfig tag, string error, DateTimeOffset timestamp) => new()
    {
        TagId = tag.Id,
        TagName = tag.Name,
        Timestamp = timestamp,
        Quality = Quality.Bad,
        Error = error,
    };

    /// <summary>Mantém valor e horário da última leitura boa, sinalizando que envelheceram.</summary>
    public ModbusValue AsStale(string error) =>
        Quality is Quality.Bad ? this : this with { Quality = Quality.Stale, Error = error };
}
