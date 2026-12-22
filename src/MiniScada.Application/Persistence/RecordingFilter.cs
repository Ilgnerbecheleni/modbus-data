using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Persistence;

/// <summary>
/// Decide quais leituras vão para o banco, por intervalo ou por mudança de valor.
/// Só decide: quem grava é o repositório. Guarda estado e deve ser usado por um único ciclo de leitura.
/// </summary>
public sealed class RecordingFilter(HistorianConfig config)
{
    private readonly Dictionary<Guid, ModbusValue> _lastRecorded = [];
    private DateTimeOffset? _nextInterval;

    public IReadOnlyList<TagHistoryEntry> Select(
        IEnumerable<ModbusValue> values, IReadOnlyDictionary<Guid, TagConfig> tags, DateTimeOffset now)
    {
        if (!config.Enabled) return [];
        if (config.Mode is RecordingMode.Interval && !IntervalElapsed(now)) return [];

        var entries = new List<TagHistoryEntry>();
        foreach (var value in values)
        {
            if (!tags.TryGetValue(value.TagId, out var tag) || !tag.Historize) continue;
            if (config.Mode is RecordingMode.OnChange && !HasChanged(value, tag)) continue;

            _lastRecorded[value.TagId] = value;
            // Uma leitura boa usa o próprio horário. Queda de qualidade usa o horário em que foi
            // percebida, porque o valor antigo carrega o horário da última leitura boa.
            var timestamp = value.Quality is Quality.Good ? value.Timestamp : now;
            entries.Add(new(timestamp, tag.Name, tag.ModiconReference, value.RawValue, value.ScaledValue, value.Quality));
        }
        return entries;
    }

    private bool IntervalElapsed(DateTimeOffset now)
    {
        var interval = TimeSpan.FromMilliseconds(config.IntervalMs);
        // A segunda condição cobre o relógio do Windows sendo atrasado: sem ela, a gravação pararia.
        if (now < _nextInterval && _nextInterval - now <= interval) return false;

        // Soma ao horário previsto, e não a "agora", para o atraso de cada ciclo não se acumular.
        var next = _nextInterval + interval;
        _nextInterval = next > now && next - now <= interval ? next : now + interval;
        return true;
    }

    private bool HasChanged(ModbusValue value, TagConfig tag)
    {
        if (!_lastRecorded.TryGetValue(value.TagId, out var last) || last.Quality != value.Quality) return true;
        if (value.ScaledValue is not { } current || last.ScaledValue is not { } previous) return false;
        // Compara com o último valor gravado, não com o último lido: assim uma deriva lenta também é registrada.
        return Math.Abs(current - previous) > (tag.Deadband ?? config.DefaultDeadband);
    }
}
