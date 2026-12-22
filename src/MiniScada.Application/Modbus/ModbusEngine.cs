using MiniScada.Application.Contracts;
using MiniScada.Application.Services;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Modbus;

/// <param name="Error">Nulo quando o dispositivo confirmou a escrita.</param>
public sealed record WriteResult(BridgeErrorCode? Code, string? Error)
{
    public static readonly WriteResult Ok = new(null, null);
    public bool Success => Code is null;
}

/// <summary>Lê as tags em ciclo, executa as escritas e refaz a conexão quando ela cai.</summary>
/// <remarks>Os eventos são disparados em uma thread de trabalho, nunca na thread da janela.</remarks>
public sealed class ModbusEngine(Func<ModbusConnectionConfig, IModbusTransport> createTransport, EventLog log, TimeProvider time) : IAsyncDisposable
{
    private const string Source = "Modbus";
    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PulseResetWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PulseResetWindowOnStop = TimeSpan.FromSeconds(5);

    private readonly PriorityGate _gate = new();
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly SemaphoreSlim _pollNow = new(0, 1);
    private readonly Lock _stateLock = new();
    private readonly Dictionary<Guid, Task> _pulses = [];

    private Dictionary<Guid, ModbusValue> _values = [];
    private ConnectionStatusChanged _status = new(ConnectionStatus.Offline, null, time.GetUtcNow());

    // "volatile": lido e trocado por threads diferentes. O dicionário em si nunca é alterado, só substituído.
    private volatile IReadOnlyDictionary<Guid, TagConfig> _tags = new Dictionary<Guid, TagConfig>();
    private volatile IModbusTransport? _transport;
    private CancellationTokenSource? _stop;
    private Task _loop = Task.CompletedTask;

    public event Action<IReadOnlyList<ModbusValue>>? ValuesChanged;
    public event Action<ConnectionStatusChanged>? StatusChanged;
    /// <summary>Toda tentativa de escrita, aceita ou não.</summary>
    public event Action<CommandAuditEntry>? CommandIssued;

    public ConnectionStatusChanged Status { get { lock (_stateLock) return _status; } }
    public IReadOnlyList<ModbusValue> Values { get { lock (_stateLock) return [.. _values.Values]; } }

    public void SetTags(IEnumerable<TagConfig> tags)
    {
        var next = tags.ToDictionary(t => t.Id);
        _tags = next;
        lock (_stateLock)
            _values = _values.Where(v => next.ContainsKey(v.Key)).ToDictionary();
        RequestPoll();
    }

    public async Task StartAsync(ModbusConnectionConfig config)
    {
        await _lifecycle.WaitAsync();
        try
        {
            await StopCoreAsync();
            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            _loop = Task.Run(() => RunAsync(config, token), CancellationToken.None);
        }
        finally { _lifecycle.Release(); }
    }

    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync();
        try { await StopCoreAsync(); }
        finally { _lifecycle.Release(); }
    }

    private async Task StopCoreAsync()
    {
        if (_stop is null) return;
        // Encerra primeiro os pulsos, enquanto ainda há conexão para desligar as saídas.
        _stopping.Cancel();
        Task[] pulses;
        lock (_stateLock) pulses = [.. _pulses.Values];
        await Task.WhenAll(pulses);

        await _stop.CancelAsync();
        await _loop;
        _stop.Dispose();
        _stop = null;
        _stopping.Dispose();
        _stopping = new CancellationTokenSource();
    }

    private CancellationTokenSource _stopping = new();

    // ---------- Escrita ----------

    public async Task<WriteResult> WriteAsync(Guid tagId, double value, CancellationToken cancellationToken = default)
    {
        if (!_tags.TryGetValue(tagId, out var tag)) return new(BridgeErrorCode.NotFound, "Tag não encontrada.");
        var (result, _) = await TryWriteAsync(tag, value, cancellationToken);
        return result;
    }

    /// <summary>Escreve <paramref name="onValue"/>, responde, e depois do tempo escreve <paramref name="offValue"/>.</summary>
    public async Task<WriteResult> PulseAsync(Guid tagId, double onValue, double offValue, TimeSpan duration)
    {
        if (!_tags.TryGetValue(tagId, out var tag)) return new(BridgeErrorCode.NotFound, "Tag não encontrada.");
        // Se o valor de retorno fosse inválido, a saída ficaria acionada: confere antes de ligar.
        if (!tag.TryToRaw(offValue, out _, out var offError)) return new(BridgeErrorCode.Validation, $"Valor de retorno do pulso: {offError}");

        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken stopping;
        lock (_stateLock)
        {
            if (_stopping.IsCancellationRequested) return new(BridgeErrorCode.DeviceOffline, "A conexão está sendo encerrada.");
            if (!_pulses.TryAdd(tagId, finished.Task)) return new(BridgeErrorCode.WriteRejected, $"Já há um pulso em andamento na tag '{tag.Name}'.");
            stopping = _stopping.Token;
        }

        var (result, mayHaveReachedDevice) = await TryWriteAsync(tag, onValue, CancellationToken.None);
        if (!mayHaveReachedDevice)
        {
            EndPulse();
            return result;
        }
        _ = FinishPulseAsync();
        return result;

        async Task FinishPulseAsync()
        {
            try
            {
                // Desconectar encurta o pulso em vez de abandoná-lo ligado.
                if (result.Success) await Task.Delay(duration, time, stopping).ContinueWith(_ => { }, TaskScheduler.Default);
                await ResetPulseAsync(tag, offValue, stopping);
            }
            catch (Exception ex) { log.Error(Source, $"Falha inesperada ao encerrar o pulso de '{tag.Name}': {ex.Message}"); }
            finally { EndPulse(); }
        }

        void EndPulse()
        {
            lock (_stateLock) _pulses.Remove(tagId);
            finished.SetResult();
        }
    }

    private async Task ResetPulseAsync(TagConfig tag, double offValue, CancellationToken stopping)
    {
        var start = time.GetTimestamp();
        TimeSpan? stopSeenAt = stopping.IsCancellationRequested ? TimeSpan.Zero : null;
        while (true)
        {
            // Sem conexão não há o que tentar nem o que auditar: só espera ela voltar.
            if (_transport is not null)
            {
                var (result, _) = await TryWriteAsync(tag, offValue, CancellationToken.None);
                if (result.Success) return;
            }
            var elapsed = time.GetElapsedTime(start);
            if (stopping.IsCancellationRequested) stopSeenAt ??= elapsed;
            if (elapsed > PulseResetWindow || elapsed - stopSeenAt > PulseResetWindowOnStop)
            {
                log.Error(Source, $"ATENÇÃO: não foi possível encerrar o pulso de '{tag.Name}'. A saída pode ter ficado acionada; confira no equipamento.");
                return;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(250), time, CancellationToken.None);
        }
    }

    private async Task<(WriteResult Result, bool MayHaveReachedDevice)> TryWriteAsync(TagConfig tag, double value, CancellationToken cancellationToken)
    {
        var mayHaveReached = false;
        WriteResult result;
        // Sem conexão o comando é recusado na hora. Guardá-lo para depois acionaria o equipamento
        // em um momento que o operador não espera.
        if (!tag.Enabled)
            result = new(BridgeErrorCode.WriteRejected, $"A tag '{tag.Name}' está desativada.");
        else if (!tag.TryToRaw(value, out var raw, out var invalid))
            result = new(BridgeErrorCode.Validation, invalid);
        else if (_transport is not { } transport)
            result = new(BridgeErrorCode.DeviceOffline, "Sem conexão com o dispositivo. O comando não foi enviado.");
        else
        {
            try
            {
                using (await _gate.EnterWriteAsync(cancellationToken))
                {
                    mayHaveReached = true;
                    await transport.WriteAsync(tag.WriteFunction!.Value, tag.Address, RegisterCodec.Encode(tag, raw), cancellationToken);
                }
                result = WriteResult.Ok;
                RequestPoll(); // a tela mostra logo o valor real lido de volta
            }
            catch (ModbusDeviceException ex)
            {
                mayHaveReached = false;
                result = new(BridgeErrorCode.WriteRejected, ex.Message);
            }
            catch (Exception ex)
            {
                result = new(BridgeErrorCode.DeviceOffline, $"O dispositivo não confirmou a escrita; confira o estado real antes de repetir. ({ex.Message})");
            }
        }

        if (!result.Success) log.Warning(Source, $"Escrita em '{tag.Name}' falhou: {result.Error}");
        CommandIssued?.Invoke(new(time.GetUtcNow(), tag.Name, value, result.Success ? CommandStatus.Success : CommandStatus.Failed, result.Error));
        return (result, mayHaveReached);
    }

    // ---------- Leitura e reconexão ----------

    private async Task RunAsync(ModbusConnectionConfig config, CancellationToken stop)
    {
        var failures = 0;
        log.Info(Source, $"Conectando em {config.Host}:{config.Port}, unidade {config.UnitId}.");
        while (!stop.IsCancellationRequested)
        {
            var problem = "Conexão encerrada.";
            try
            {
                await using var transport = createTransport(config);
                await transport.ConnectAsync(config, stop);
                _transport = transport;
                await PollAsync(transport, config, () =>
                {
                    if (Status.Status is ConnectionStatus.Online) return;
                    failures = 0;
                    log.Info(Source, "Conexão estabelecida.");
                    SetStatus(ConnectionStatus.Online, null);
                }, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { problem = ex.Message; }
            finally { _transport = null; }

            if (stop.IsCancellationRequested) break;
            // Um registro por queda: repetir a cada tentativa encheria o log.
            if (failures == 0) log.Warning(Source, $"Sem comunicação: {problem} Tentando reconectar.");
            SetStatus(ConnectionStatus.Reconnecting, problem);
            MarkStale(problem);

            // 1, 2, 4, 8... até 15 s: volta rápido de uma queda curta sem martelar a rede em uma longa.
            var delay = TimeSpan.FromSeconds(Math.Min(MaxReconnectDelay.TotalSeconds, Math.Pow(2, Math.Min(failures++, 10))));
            try { await Task.Delay(delay, time, stop); }
            catch (OperationCanceledException) { break; }
        }
        MarkStale("Desconectado.");
        SetStatus(ConnectionStatus.Offline, null);
        log.Info(Source, "Desconectado.");
    }

    private async Task PollAsync(IModbusTransport transport, ModbusConnectionConfig config, Action onAlive, CancellationToken stop)
    {
        var interval = TimeSpan.FromMilliseconds(config.PollingIntervalMs);
        IReadOnlyDictionary<Guid, TagConfig>? planned = null;
        List<ReadBlock> plan = [];

        while (true)
        {
            var start = time.GetTimestamp();
            var tags = _tags;
            if (!ReferenceEquals(tags, planned))
            {
                plan = [.. ReadPlan.Build(tags.Values)];
                planned = tags;
            }

            var values = new List<ModbusValue>(tags.Count);
            for (var i = 0; i < plan.Count; i++)
            {
                try
                {
                    values.AddRange(await ReadBlockAsync(transport, plan[i], stop));
                }
                catch (ModbusDeviceException ex) when (ex.IsAddressProblem && plan[i].Tags.Count > 1)
                {
                    // Uma tag com endereço errado derruba o bloco. Separa para isolar a culpada,
                    // e o novo plano vale até o cadastro mudar.
                    var block = plan[i];
                    plan.RemoveAt(i);
                    plan.InsertRange(i, ReadPlan.Split(block));
                    i--;
                }
                catch (ModbusDeviceException ex)
                {
                    values.AddRange(plan[i].Tags.Select(tag => ModbusValue.Bad(tag, ex.Message, time.GetUtcNow())));
                }
            }

            onAlive();
            Publish(values);

            var remaining = interval - time.GetElapsedTime(start);
            if (remaining > TimeSpan.Zero) await WaitForNextPollAsync(remaining, stop);
            else stop.ThrowIfCancellationRequested();
        }
    }

    private async Task<IEnumerable<ModbusValue>> ReadBlockAsync(IModbusTransport transport, ReadBlock block, CancellationToken stop)
    {
        // A vez é devolvida a cada bloco, então uma escrita espera no máximo um pedido em andamento.
        using var turn = await _gate.EnterReadAsync(stop);
        if (block.Function is ReadFunction.Coil or ReadFunction.DiscreteInput)
        {
            var bits = await transport.ReadBitsAsync(block.Function, block.Address, block.Count, stop);
            var now = time.GetUtcNow();
            return block.Tags.Select(t => ModbusValue.Good(t, bits[t.Address - block.Address] ? 1 : 0, now));
        }
        else
        {
            var registers = await transport.ReadRegistersAsync(block.Function, block.Address, block.Count, stop);
            var now = time.GetUtcNow();
            return block.Tags.Select(t => ModbusValue.Good(t, RegisterCodec.Decode(t, registers.AsSpan(t.Address - block.Address)), now));
        }
    }

    private async Task WaitForNextPollAsync(TimeSpan remaining, CancellationToken stop)
    {
        using var wake = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var delay = Task.Delay(remaining, time, wake.Token);
        var requested = _pollNow.WaitAsync(wake.Token);
        await Task.WhenAny(delay, requested);
        await wake.CancelAsync();
        stop.ThrowIfCancellationRequested();
    }

    private void RequestPoll()
    {
        try { _pollNow.Release(); }
        catch (SemaphoreFullException) { /* já há um pedido pendente */ }
    }

    private void Publish(IReadOnlyList<ModbusValue> values)
    {
        List<ModbusValue> current;
        lock (_stateLock)
        {
            var tags = _tags;
            // O cadastro pode ter mudado durante a leitura: descarta o que não existe mais.
            current = [.. values.Where(v => tags.ContainsKey(v.TagId))];
            foreach (var value in current)
            {
                if (value.Quality is Quality.Bad && !(_values.TryGetValue(value.TagId, out var last) && last.Error == value.Error))
                    log.Warning(Source, $"Tag '{value.TagName}': {value.Error}");
                _values[value.TagId] = value;
            }
        }
        if (current.Count > 0) ValuesChanged?.Invoke(current);
    }

    private void MarkStale(string reason)
    {
        List<ModbusValue> stale;
        lock (_stateLock)
        {
            stale = [.. _values.Values.Where(v => v.Quality is Quality.Good).Select(v => v.AsStale(reason))];
            foreach (var value in stale) _values[value.TagId] = value;
        }
        if (stale.Count > 0) ValuesChanged?.Invoke(stale);
    }

    private void SetStatus(ConnectionStatus status, string? message)
    {
        ConnectionStatusChanged changed;
        lock (_stateLock)
        {
            if (_status.Status == status && _status.Message == message) return;
            // "Since" marca o início do estado; só a mensagem mudar não reinicia a contagem.
            changed = new(status, message, _status.Status == status ? _status.Since : time.GetUtcNow());
            _status = changed;
        }
        StatusChanged?.Invoke(changed);
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
