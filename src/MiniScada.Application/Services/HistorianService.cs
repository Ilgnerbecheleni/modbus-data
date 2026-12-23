using MiniScada.Application.Contracts;
using MiniScada.Application.Persistence;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Services;

/// <summary>
/// Grava em segundo plano. O polling só deixa os registros em uma fila, então um banco lento
/// ou fora do ar não atrasa a leitura do CLP.
/// </summary>
public sealed class HistorianService(EventLog log, TimeProvider time) : IAsyncDisposable
{
    private const string Source = "Banco";
    private const int MaxPendingHistory = 50_000;
    private const int MaxPendingCommands = 10_000;
    private const int MaxBatch = 2_000;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly Queue<TagHistoryEntry> _history = new();
    private readonly Queue<CommandAuditEntry> _commands = new();
    private readonly SemaphoreSlim _signal = new(0, 1);

    private HistorianConfig _config = new();
    private RecordingFilter _filter = new(new());
    private HistorianStatus _status = new(HistorianState.Disabled, null, 0);
    private IDataRepository? _repository;
    private bool _initialized;
    private bool _overflowReported;
    private CancellationTokenSource? _stop;
    private Task _loop = Task.CompletedTask;

    public event Action<HistorianStatus>? StatusChanged;
    public HistorianStatus Status { get { lock (_lock) return _status; } }

    /// <summary>O banco em uso, para consultas; nulo enquanto ele não respondeu pela primeira vez.</summary>
    public IDataRepository? ReadyRepository => _initialized ? _repository : null;

    public void Configure(HistorianConfig config)
    {
        lock (_lock)
        {
            _config = config;
            _filter = new RecordingFilter(config);
        }
        UpdateStatus(null);
    }

    /// <summary>Troca o banco em uso. O que estava na fila ainda tenta ir para o banco anterior.</summary>
    public async Task UseRepositoryAsync(IDataRepository repository)
    {
        await StopAsync();
        _repository = repository;
        _initialized = false;
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _loop = Task.Run(() => RunAsync(repository, token), CancellationToken.None);
    }

    public void Record(IReadOnlyList<ModbusValue> values, IReadOnlyDictionary<Guid, TagConfig> tags)
    {
        lock (_lock)
        {
            var entries = _filter.Select(values, tags, time.GetUtcNow());
            if (entries.Count == 0) return;
            foreach (var entry in entries) _history.Enqueue(entry);
            if (_history.Count > MaxPendingHistory)
            {
                // Banco fora por muito tempo: descarta o mais antigo para não esgotar a memória.
                while (_history.Count > MaxPendingHistory) _history.Dequeue();
                if (!_overflowReported) log.Error(Source, "Fila do histórico cheia. Os registros mais antigos estão sendo descartados.");
                _overflowReported = true;
            }
        }
        Signal();
    }

    /// <summary>A auditoria é gravada sempre, mesmo com o histórico desligado.</summary>
    public void Record(CommandAuditEntry entry)
    {
        lock (_lock)
        {
            if (_commands.Count >= MaxPendingCommands) _commands.Dequeue();
            _commands.Enqueue(entry);
        }
        Signal();
    }

    public async Task<IReadOnlyList<CommandAuditEntry>> GetRecentCommandsAsync(int limit, CancellationToken cancellationToken)
    {
        List<CommandAuditEntry> pending;
        lock (_lock) pending = [.. _commands.Reverse().Take(limit)];
        if (_repository is null || !_initialized) return pending;
        // Task.Run porque o SQLite trabalha de forma síncrona.
        var stored = await Task.Run(() => _repository.GetRecentCommandsAsync(limit, cancellationToken), cancellationToken);
        return [.. pending.Concat(stored).Distinct().Take(limit)];
    }

    private async Task RunAsync(IDataRepository repository, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (!_initialized)
                {
                    await repository.InitializeAsync(stop);
                    _initialized = true;
                    log.Info(Source, "Banco de dados pronto.");
                }
                await DrainAsync(repository, stop);
                UpdateStatus(null);
                await _signal.WaitAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                // Nada se perde: o lote só sai da fila depois de gravado.
                if (Status.State is not HistorianState.Error)
                    log.Error(Source, $"Falha ao gravar; os dados ficam na memória e uma nova tentativa ocorre a cada {RetryDelay.TotalSeconds:0} s. {ex.Message}");
                UpdateStatus(ex.Message);
                try { await Task.Delay(RetryDelay, time, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task DrainAsync(IDataRepository repository, CancellationToken cancellationToken)
    {
        while (true)
        {
            CommandAuditEntry? command;
            lock (_lock) _commands.TryPeek(out command);
            if (command is null) break;
            await repository.AddCommandAsync(command, cancellationToken);
            Remove(_commands, [command]);
        }
        while (true)
        {
            TagHistoryEntry[] batch;
            lock (_lock) batch = [.. _history.Take(MaxBatch)];
            if (batch.Length == 0) break;
            await repository.AddHistoryAsync(batch, cancellationToken);
            Remove(_history, batch);
            _overflowReported = false;
        }
    }

    /// <summary>Tira só o que foi gravado: durante a gravação, a fila pode ter descartado os mais antigos.</summary>
    private void Remove<T>(Queue<T> queue, IReadOnlyList<T> written) where T : class
    {
        lock (_lock)
        {
            var index = 0;
            while (index < written.Count && queue.TryPeek(out var head))
            {
                while (index < written.Count && !ReferenceEquals(written[index], head)) index++;
                if (index == written.Count) return;
                queue.Dequeue();
                index++;
            }
        }
    }

    private void Signal()
    {
        try { _signal.Release(); }
        catch (SemaphoreFullException) { /* já sinalizado */ }
    }

    private void UpdateStatus(string? error)
    {
        HistorianStatus next;
        lock (_lock)
        {
            var state = error is not null ? HistorianState.Error : _config.Enabled ? HistorianState.Recording : HistorianState.Disabled;
            next = new(state, error, error is null ? 0 : _history.Count + _commands.Count);
            if (next == _status) return;
            _status = next;
        }
        StatusChanged?.Invoke(next);
    }

    private async Task StopAsync()
    {
        if (_stop is null || _repository is null) return;
        await _stop.CancelAsync();
        await _loop;
        _stop.Dispose();
        _stop = null;

        if (_initialized)
        {
            using var timeout = new CancellationTokenSource(FlushTimeout);
            try { await DrainAsync(_repository, timeout.Token); }
            catch (Exception ex) { log.Error(Source, $"Parte dos registros não foi gravada ao fechar o banco: {ex.Message}"); }
        }
        await _repository.DisposeAsync();
        _repository = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
