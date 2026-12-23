using MiniScada.Domain.Alerts;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Alerts;

public enum AlertEventKind { Raised, Repeated, Cleared }

/// <summary>Um motivo para enviar e-mail, com a regra e a tag como estavam naquele instante.</summary>
public sealed record AlertEvent(AlertEventKind Kind, AlertRule Rule, TagConfig Tag, double Value, DateTimeOffset Timestamp);

/// <summary>
/// Decide quando cada regra dispara, repete e termina. Não conhece relógio, rede nem threads:
/// recebe a hora pronta, o que deixa todos os casos fáceis de testar.
/// </summary>
public sealed class AlertEvaluator
{
    private sealed class RuleState(AlertRule rule, TagConfig tag)
    {
        public AlertRule Rule { get; } = rule;
        public TagConfig Tag { get; set; } = tag;
        public bool Active { get; set; }
        /// <summary>Início da condição que ainda espera o DelaySeconds.</summary>
        public DateTimeOffset? Since { get; set; }
        public DateTimeOffset LastNotified { get; set; }
    }

    private Dictionary<Guid, RuleState> _states = [];

    public IReadOnlyList<Guid> ActiveRules => [.. _states.Values.Where(s => s.Active).Select(s => s.Rule.Id)];

    /// <summary>Uma regra que não mudou continua como estava; a editada recomeça do zero.</summary>
    public void Configure(IEnumerable<AlertRule> rules, IReadOnlyDictionary<Guid, TagConfig> tags)
    {
        var next = new Dictionary<Guid, RuleState>();
        foreach (var rule in rules)
        {
            // A tag pode ter sido excluída, desativada ou mudado de tipo depois de a regra ser criada.
            if (!rule.Enabled || !tags.TryGetValue(rule.TagId, out var tag) || !tag.Enabled || rule.Validate(tag).Count > 0) continue;
            if (_states.TryGetValue(rule.Id, out var state) && state.Rule == rule) state.Tag = tag;
            else state = new RuleState(rule, tag);
            next[rule.Id] = state;
        }
        _states = next;
    }

    public IReadOnlyList<AlertEvent> Evaluate(IReadOnlyList<ModbusValue> values, DateTimeOffset now)
    {
        if (_states.Count == 0) return [];
        var events = new List<AlertEvent>();
        var byTag = values.ToDictionary(v => v.TagId);
        foreach (var state in _states.Values)
        {
            if (!byTag.TryGetValue(state.Tag.Id, out var reading)) continue;
            if (reading is not { Quality: Quality.Good, ScaledValue: { } value })
            {
                // Sem leitura não dá para saber se a condição continuou: a contagem do atraso recomeça.
                state.Since = null;
                continue;
            }
            if (Step(state, value, now) is { } kind)
                events.Add(new(kind, state.Rule, state.Tag, value, reading.Timestamp));
        }
        return events;
    }

    private static AlertEventKind? Step(RuleState state, double value, DateTimeOffset now)
    {
        var rule = state.Rule;
        if (state.Active)
        {
            if (rule.IsClearedBy(value))
            {
                state.Active = false;
                return rule.NotifyOnReturn ? AlertEventKind.Cleared : null;
            }
            if (rule.RepeatMinutes == 0 || now - state.LastNotified < TimeSpan.FromMinutes(rule.RepeatMinutes)) return null;
            state.LastNotified = now;
            return AlertEventKind.Repeated;
        }

        if (!rule.IsTriggeredBy(value))
        {
            state.Since = null;
            return null;
        }
        state.Since ??= now;
        if (now - state.Since < TimeSpan.FromSeconds(rule.DelaySeconds)) return null;
        state.Since = null;
        state.Active = true;
        state.LastNotified = now;
        return AlertEventKind.Raised;
    }
}
