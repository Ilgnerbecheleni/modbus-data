using MiniScada.Domain.Common;

namespace MiniScada.Domain.Storage;

public enum RecordingMode
{
    /// <summary>Grava todas as tags a cada intervalo.</summary>
    Interval,
    /// <summary>Grava uma tag só quando ela varia além da banda morta.</summary>
    OnChange,
}

public sealed record HistorianConfig
{
    /// <summary>Chave geral da gravação.</summary>
    public bool Enabled { get; init; }
    public RecordingMode Mode { get; init; } = RecordingMode.Interval;
    public int IntervalMs { get; init; } = 5000;

    /// <summary>Em unidade de engenharia; uma tag pode definir a sua própria.</summary>
    public double DefaultDeadband { get; init; }

    public IReadOnlyList<ValidationError> Validate()
    {
        var errors = new List<ValidationError>();
        if (IntervalMs < 100) errors.Add(new(nameof(IntervalMs), "O intervalo mínimo de gravação é 100 ms."));
        if (!(DefaultDeadband >= 0)) errors.Add(new(nameof(DefaultDeadband), "A banda morta não pode ser negativa."));
        return errors;
    }
}
