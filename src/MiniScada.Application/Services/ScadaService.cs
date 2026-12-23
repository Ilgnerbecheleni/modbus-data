using MiniScada.Application.Alerts;
using MiniScada.Application.Contracts;
using MiniScada.Application.Modbus;
using MiniScada.Application.Persistence;
using MiniScada.Domain.Alerts;
using MiniScada.Domain.Common;
using MiniScada.Domain.Dashboards;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Services;

/// <summary>Os casos de uso do sistema: junta configuração, motor Modbus e historiador.</summary>
public sealed class ScadaService : IAsyncDisposable
{
    private const int MaxPulseMs = 10_000;

    private readonly IProjectStore _store;
    private readonly IDataRepositoryFactory _repositories;
    private readonly IDeviceSimulator _simulator;
    private readonly ModbusEngine _engine;
    private readonly HistorianService _historian;
    private readonly AlertService _alerts;
    private readonly EventLog _log;
    private readonly SemaphoreSlim _changes = new(1, 1);

    private volatile ScadaProject _project = new();
    private volatile IReadOnlyDictionary<Guid, TagConfig> _tags = new Dictionary<Guid, TagConfig>();

    public ScadaService(
        IProjectStore store, IDataRepositoryFactory repositories, IDeviceSimulator simulator,
        ModbusEngine engine, HistorianService historian, AlertService alerts, EventLog log)
    {
        (_store, _repositories, _simulator, _engine, _historian, _alerts, _log) = (store, repositories, simulator, engine, historian, alerts, log);

        History = new HistoryService(historian, () => _project, log);

        engine.ValuesChanged += values =>
        {
            historian.Record(values, _tags);
            alerts.Process(values);
            Raise(MessageTypes.Events.TagValues, new TagValuesChanged(values));
        };
        engine.CommandIssued += historian.Record;
        engine.StatusChanged += status => Raise(MessageTypes.Events.ConnectionStatus, status);
        historian.StatusChanged += status => Raise(MessageTypes.Events.HistorianStatus, status);
        alerts.StatusChanged += status => Raise(MessageTypes.Events.AlertStatus, status);
        log.Added += entry => Raise(MessageTypes.Events.LogEntry, entry);
    }

    /// <summary>Consulta e exportação do histórico.</summary>
    public HistoryService History { get; }

    public event Action<BridgeEvent>? EventRaised;
    private void Raise(string type, object payload) => EventRaised?.Invoke(new(type, payload));

    public async Task InitializeAsync()
    {
        _project = await _store.LoadAsync();
        ApplyTags();
        _historian.Configure(_project.Historian);
        await _historian.UseRepositoryAsync(_repositories.Create(_project.Database));
        _alerts.Start();
        if (_project.Connection.AutoConnect && _project.Tags.Count > 0) await StartEngineAsync();
    }

    public AppState GetState()
    {
        var project = _project;
        return new(project.Connection, _engine.Status, project.Tags, _engine.Values, project.Dashboards,
            DbConfigView.From(project.Database), project.Historian, _historian.Status,
            new(EmailConfigView.From(project.Email), project.AlertRules, _alerts.Status), _log.Recent);
    }

    // ---------- Conexão ----------

    public Task<ModbusConnectionConfig> SaveConnectionAsync(ModbusConnectionConfig config) => ChangeAsync(async () =>
    {
        ScadaException.ThrowIfInvalid(config.Validate());
        await SaveAsync(_project with { Connection = config });
        if (_engine.Status.Status is not ConnectionStatus.Offline) await StartEngineAsync();
        return config;
    });

    public Task StartAsync() => ChangeAsync(async () => { await StartEngineAsync(); return true; });

    public Task StopAsync() => ChangeAsync(async () => { await _engine.StopAsync(); _simulator.Stop(); return true; });

    private async Task StartEngineAsync()
    {
        var config = _project.Connection;
        if (config.UseSimulator)
        {
            config = config with { Host = "127.0.0.1", Port = _simulator.Start(), UnitId = 1 };
        }
        else
        {
            await _engine.StopAsync();
            _simulator.Stop();
        }
        await _engine.StartAsync(config);
    }

    // ---------- Tags e comandos ----------

    public Task<TagConfig> SaveTagAsync(TagConfig tag) => ChangeAsync(async () =>
    {
        tag = tag with { Name = tag.Name.Trim() };
        var errors = tag.Validate().ToList();
        if (_project.Tags.Any(t => t.Id != tag.Id && t.Name.Equals(tag.Name, StringComparison.OrdinalIgnoreCase)))
            errors.Add(new(nameof(tag.Name), $"Já existe uma tag chamada '{tag.Name}'."));
        ScadaException.ThrowIfInvalid(errors);

        await SaveAsync(_project with { Tags = Upsert(_project.Tags, tag, t => t.Id == tag.Id) });
        ApplyTags();
        return tag;
    });

    public Task DeleteTagAsync(Guid id) => ChangeAsync(async () =>
    {
        await SaveAsync(_project with { Tags = [.. _project.Tags.Where(t => t.Id != id)] });
        ApplyTags();
        return true;
    });

    public async Task WriteAsync(WriteTagCommand command) =>
        ThrowIfFailed(await _engine.WriteAsync(command.TagId, command.Value));

    public async Task PulseAsync(PulseTagCommand command)
    {
        if (command.DurationMs is < 50 or > MaxPulseMs)
            ScadaException.ThrowIfInvalid([new ValidationError(nameof(command.DurationMs), $"O pulso deve durar de 50 a {MaxPulseMs} ms.")]);
        ThrowIfFailed(await _engine.PulseAsync(command.TagId, command.OnValue, command.OffValue, TimeSpan.FromMilliseconds(command.DurationMs)));
    }

    private static void ThrowIfFailed(WriteResult result)
    {
        if (result.Code is { } code) throw new ScadaException(new(code, result.Error!));
    }

    // ---------- Telas ----------

    public Task<DashboardLayout> SaveDashboardAsync(DashboardLayout dashboard) => ChangeAsync(async () =>
    {
        ScadaException.ThrowIfInvalid(dashboard.Validate(_tags));
        await SaveAsync(_project with { Dashboards = Upsert(_project.Dashboards, dashboard, d => d.Id == dashboard.Id) });
        return dashboard;
    });

    public Task DeleteDashboardAsync(Guid id) => ChangeAsync(async () =>
    {
        await SaveAsync(_project with { Dashboards = [.. _project.Dashboards.Where(d => d.Id != id)] });
        return true;
    });

    // ---------- Banco ----------

    public Task<DbConfigView> SaveDatabaseAsync(DbConfigInput input) => ChangeAsync(async () =>
    {
        var config = input.ToConfig(_project.Database);
        ScadaException.ThrowIfInvalid(config.Validate());
        await SaveAsync(_project with { Database = config });
        await _historian.UseRepositoryAsync(_repositories.Create(config));
        return DbConfigView.From(config);
    });

    public async Task<ConnectionTestResult> TestDatabaseAsync(DbConfigInput input, CancellationToken cancellationToken)
    {
        var config = input.ToConfig(_project.Database);
        ScadaException.ThrowIfInvalid(config.Validate());
        await using var repository = _repositories.Create(config);
        return await repository.TestConnectionAsync(cancellationToken);
    }

    public Task<HistorianConfig> SaveHistorianAsync(HistorianConfig config) => ChangeAsync(async () =>
    {
        ScadaException.ThrowIfInvalid(config.Validate());
        await SaveAsync(_project with { Historian = config });
        _historian.Configure(config);
        return config;
    });

    public Task<IReadOnlyList<Domain.History.CommandAuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken) =>
        _historian.GetRecentCommandsAsync(Math.Clamp(limit, 1, 1000), cancellationToken);

    // ---------- Alertas ----------

    public Task<EmailConfigView> SaveEmailAsync(EmailConfigInput input) => ChangeAsync(async () =>
    {
        var config = input.ToConfig(_project.Email);
        // Desligado, aceita a configuração pela metade.
        if (config.Enabled) ScadaException.ThrowIfInvalid(config.Validate());
        await SaveAsync(_project with { Email = config });
        ApplyAlerts();
        return EmailConfigView.From(config);
    });

    public async Task<EmailTestResult> TestEmailAsync(EmailConfigInput input, CancellationToken cancellationToken)
    {
        var config = input.ToConfig(_project.Email);
        ScadaException.ThrowIfInvalid(config.Validate());
        return await _alerts.TestAsync(config, cancellationToken);
    }

    public Task<AlertRule> SaveAlertRuleAsync(AlertRule rule) => ChangeAsync(async () =>
    {
        rule = rule with { Name = rule.Name.Trim() };
        ScadaException.ThrowIfInvalid(rule.Validate(_tags.GetValueOrDefault(rule.TagId)));
        await SaveAsync(_project with { AlertRules = Upsert(_project.AlertRules, rule, r => r.Id == rule.Id) });
        ApplyAlerts();
        return rule;
    });

    public Task DeleteAlertRuleAsync(Guid id) => ChangeAsync(async () =>
    {
        await SaveAsync(_project with { AlertRules = [.. _project.AlertRules.Where(r => r.Id != id)] });
        ApplyAlerts();
        return true;
    });

    private void ApplyAlerts() => _alerts.Configure(_project.Email, _project.AlertRules, _tags);

    // ---------- Demonstração ----------

    public Task<AppState> LoadDemoAsync() => ChangeAsync(async () =>
    {
        if (_project.Tags.Count > 0 || _project.Dashboards.Count > 0)
            throw new ScadaException(new(BridgeErrorCode.Validation, "A demonstração só pode ser carregada em um projeto vazio."));

        var (tags, dashboards) = DemoProject.Create();
        await SaveAsync(_project with
        {
            Tags = tags,
            Dashboards = dashboards,
            Connection = _project.Connection with { UseSimulator = true, PollingIntervalMs = 500 },
        });
        ApplyTags();
        await StartEngineAsync();
        return GetState();
    });

    // ---------- Apoio ----------

    /// <summary>Uma alteração por vez: duas gravações simultâneas poderiam desfazer uma à outra.</summary>
    private async Task<T> ChangeAsync<T>(Func<Task<T>> change)
    {
        await _changes.WaitAsync();
        try { return await change(); }
        finally { _changes.Release(); }
    }

    private async Task SaveAsync(ScadaProject next)
    {
        await _store.SaveAsync(next);
        _project = next; // só passa a valer se o disco aceitou
    }

    private void ApplyTags()
    {
        _tags = _project.Tags.ToDictionary(t => t.Id);
        _engine.SetTags(_project.Tags);
        ApplyAlerts();
    }

    private static IReadOnlyList<T> Upsert<T>(IReadOnlyList<T> items, T item, Func<T, bool> same) =>
        items.Any(same) ? [.. items.Select(i => same(i) ? item : i)] : [.. items, item];

    public async ValueTask DisposeAsync()
    {
        // Ordem importa: o motor ainda gera auditoria ao encerrar pulsos.
        await _engine.DisposeAsync();
        _simulator.Stop();
        await _alerts.DisposeAsync();
        await _historian.DisposeAsync();
    }
}
