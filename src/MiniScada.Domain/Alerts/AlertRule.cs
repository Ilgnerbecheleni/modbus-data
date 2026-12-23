using MiniScada.Domain.Common;
using MiniScada.Domain.Tags;

namespace MiniScada.Domain.Alerts;

public enum AlertCondition
{
    /// <summary>Valor acima do limite.</summary>
    Above,
    /// <summary>Valor abaixo do limite.</summary>
    Below,
    /// <summary>Tag Bool em 1.</summary>
    On,
    /// <summary>Tag Bool em 0.</summary>
    Off,
}

/// <summary>Quando uma tag deve gerar um e-mail.</summary>
public sealed record AlertRule
{
    public const int MaxDelaySeconds = 86_400;
    public const int MaxRepeatMinutes = 10_080;

    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; init; }
    public required Guid TagId { get; init; }
    public required AlertCondition Condition { get; init; }

    /// <summary>Em unidade de engenharia. Ignorado nas condições de tag Bool.</summary>
    public double Limit { get; init; }

    /// <summary>
    /// Quanto o valor precisa voltar além do limite para o alerta terminar. Sem isto, um valor
    /// oscilando em cima do limite geraria um e-mail a cada oscilação.
    /// </summary>
    public double Hysteresis { get; init; }

    /// <summary>Tempo seguido na condição antes do primeiro e-mail; ignora picos rápidos.</summary>
    public int DelaySeconds { get; init; }

    /// <summary>Repete o e-mail enquanto o alerta durar; 0 envia uma vez só.</summary>
    public int RepeatMinutes { get; init; }

    public bool NotifyOnReturn { get; init; } = true;
    public bool Enabled { get; init; } = true;

    public bool UsesLimit => Condition is AlertCondition.Above or AlertCondition.Below;

    public bool IsTriggeredBy(double value) => Condition switch
    {
        AlertCondition.Above => value > Limit,
        AlertCondition.Below => value < Limit,
        AlertCondition.On => value != 0,
        _ => value == 0,
    };

    /// <summary>Não é o contrário de <see cref="IsTriggeredBy"/>: entre os dois fica a faixa de histerese.</summary>
    public bool IsClearedBy(double value) => Condition switch
    {
        AlertCondition.Above => value <= Limit - Hysteresis,
        AlertCondition.Below => value >= Limit + Hysteresis,
        _ => !IsTriggeredBy(value),
    };

    /// <param name="tag">A tag de <see cref="TagId"/>, ou nulo se ela não existe.</param>
    public IReadOnlyList<ValidationError> Validate(TagConfig? tag)
    {
        var errors = new List<ValidationError>();
        void Check(bool ok, string field, string message)
        {
            if (!ok) errors.Add(new(field, message));
        }

        Check(!string.IsNullOrWhiteSpace(Name), nameof(Name), "Informe o nome do alerta.");
        Check(Name is null || Name.Length <= 100, nameof(Name), "Use no máximo 100 caracteres.");
        Check(tag is not null, nameof(TagId), "Escolha uma tag.");
        Check(tag is null || UsesLimit != tag.DataType is TagDataType.Bool, nameof(Condition), "Esta condição não serve para o tipo da tag.");
        Check(double.IsFinite(Limit), nameof(Limit), "Limite inválido.");
        Check(double.IsFinite(Hysteresis) && Hysteresis >= 0, nameof(Hysteresis), "A histerese não pode ser negativa.");
        Check(DelaySeconds is >= 0 and <= MaxDelaySeconds, nameof(DelaySeconds), "Use de 0 a 86400 segundos (1 dia).");
        Check(RepeatMinutes is >= 0 and <= MaxRepeatMinutes, nameof(RepeatMinutes), "Use de 0 a 10080 minutos (7 dias).");
        return errors;
    }
}
