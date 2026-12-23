using MiniScada.Application.Contracts;
using MiniScada.Application.Services;
using MiniScada.Domain.Alerts;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Alerts;

/// <summary>
/// Avalia as regras a cada leitura e envia os e-mails em segundo plano. Como no historiador,
/// a leitura do CLP só deixa o aviso em uma fila: um servidor SMTP lento não atrasa o polling.
/// </summary>
public sealed class AlertService(IEmailSender sender, EventLog log, TimeProvider time) : IAsyncDisposable
{
    private const string Source = "Alertas";
    private const int MaxPending = 200;
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(30);
    // Insistir sem pausa com a senha errada faria o provedor bloquear a conta.
    private static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(15);

    private readonly Lock _lock = new();
    private readonly AlertEvaluator _evaluator = new();
    private readonly List<AlertEvent> _pending = [];
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationTokenSource _abort = new();

    private CancellationTokenSource _retryNow = new();
    private EmailConfig _config = new();
    private DateTimeOffset? _lastSentAt;
    private string? _lastError;
    private Task _loop = Task.CompletedTask;

    public event Action<AlertStatus>? StatusChanged;

    public AlertStatus Status
    {
        get { lock (_lock) return new(_evaluator.ActiveRules, _pending.Count, _lastSentAt, _lastError); }
    }

    public void Start() => _loop = Task.Run(RunAsync);

    public void Configure(EmailConfig config, IReadOnlyList<AlertRule> rules, IReadOnlyDictionary<Guid, TagConfig> tags)
    {
        CancellationTokenSource? waiting = null;
        lock (_lock)
        {
            var emailChanged = !ReferenceEquals(_config, config);
            _config = config;
            _evaluator.Configure(config.Enabled ? rules : [], tags);
            if (!config.Enabled) _pending.Clear();
            if (emailChanged)
            {
                // A configuração pode ter sido corrigida: tenta de novo já, sem esperar o intervalo.
                _lastError = null;
                (waiting, _retryNow) = (_retryNow, new());
            }
        }
        waiting?.Cancel(); // fora do lock, porque quem espera continua a partir daqui
        RaiseStatus();
    }

    public void Process(IReadOnlyList<ModbusValue> values)
    {
        bool changed;
        lock (_lock)
        {
            var before = _evaluator.ActiveRules.Count;
            var events = _evaluator.Evaluate(values, time.GetUtcNow());
            changed = events.Count > 0 || _evaluator.ActiveRules.Count != before;
            _pending.AddRange(events);
            if (_pending.Count > MaxPending) _pending.RemoveRange(0, _pending.Count - MaxPending);
            foreach (var e in events)
            {
                var message = $"{AlertEmail.Label(e.Kind)}: {e.Rule.Name}, {e.Tag.Name} = {AlertEmail.Format(e.Tag, e.Value)}.";
                if (e.Kind is AlertEventKind.Cleared) log.Info(Source, message);
                else log.Warning(Source, message);
            }
            if (events.Count > 0) Signal();
        }
        if (changed) RaiseStatus();
    }

    /// <summary>Envia uma mensagem de teste com a configuração informada, mesmo antes de salvar.</summary>
    public async Task<EmailTestResult> TestAsync(EmailConfig config, CancellationToken cancellationToken)
    {
        try
        {
            var rejected = await SendAsync(config, AlertEmail.Test(), cancellationToken);
            return rejected.Count == 0
                ? new(true, null, null)
                : new(false, "O servidor recusou parte dos destinatários. Os demais receberam a mensagem.", string.Join(", ", rejected));
        }
        catch (EmailException ex)
        {
            return new(false, ex.Hint, ex.Detail);
        }
    }

    private async Task RunAsync()
    {
        var retry = FirstRetry;
        while (true)
        {
            AlertEvent[] batch;
            EmailConfig config;
            CancellationToken retryNow;
            lock (_lock) (batch, config, retryNow) = ([.. _pending], _config, _retryNow.Token);

            if (batch.Length == 0)
            {
                if (_stop.IsCancellationRequested) return;
                try { await _signal.WaitAsync(_stop.Token); }
                catch (OperationCanceledException) { /* encerrando: volta para conferir a fila uma última vez */ }
                continue;
            }

            try
            {
                var rejected = await SendAsync(config, AlertEmail.Compose(batch, time.LocalTimeZone), _abort.Token);
                if (rejected.Count > 0) log.Warning(Source, $"O servidor recusou estes destinatários: {string.Join(", ", rejected)}.");
                // Compara por referência: a fila pode ter mudado durante o envio.
                lock (_lock)
                {
                    _pending.RemoveAll(e => batch.Any(sent => ReferenceEquals(sent, e)));
                    (_lastSentAt, _lastError) = (time.GetUtcNow(), null);
                }
                log.Info(Source, batch.Length == 1 ? "E-mail de alerta enviado." : $"E-mail enviado com {batch.Length} avisos.");
                retry = FirstRetry;
                RaiseStatus();
            }
            catch (Exception ex)
            {
                if (_stop.IsCancellationRequested)
                {
                    log.Error(Source, $"{batch.Length} aviso(s) não foram enviados antes de fechar o programa.");
                    return;
                }
                if (retryNow.IsCancellationRequested) { retry = FirstRetry; continue; }

                log.Error(Source, $"Falha ao enviar e-mail; nova tentativa em {retry.TotalSeconds:0} s. {ex.Message}");
                lock (_lock) _lastError = (ex as EmailException)?.Hint ?? ex.Message;
                RaiseStatus();
                using var wake = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, retryNow);
                try
                {
                    await Task.Delay(retry, time, wake.Token);
                    retry = retry * 2 < MaxRetry ? retry * 2 : MaxRetry;
                }
                catch (OperationCanceledException) { retry = FirstRetry; }
            }
        }
    }

    private async Task<IReadOnlyList<string>> SendAsync(EmailConfig config, EmailMessage message, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(SendTimeout);
        try { return await sender.SendAsync(config, message, limit.Token); }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EmailException("O servidor SMTP não respondeu a tempo. Confira o endereço, a porta e o firewall.", $"Tempo esgotado após {SendTimeout.TotalSeconds:0} s", ex);
        }
    }

    private void Signal()
    {
        try { _signal.Release(); }
        catch (SemaphoreFullException) { /* já sinalizado */ }
    }

    private void RaiseStatus() => StatusChanged?.Invoke(Status);

    /// <summary>Dá uma última chance, com prazo curto, ao que ainda está na fila.</summary>
    public async ValueTask DisposeAsync()
    {
        _abort.CancelAfter(CloseTimeout);
        await _stop.CancelAsync();
        await _loop;
    }
}
