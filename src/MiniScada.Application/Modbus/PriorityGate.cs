namespace MiniScada.Application.Modbus;

/// <summary>
/// Deixa passar uma operação por vez no socket, com preferência para as escritas.
/// O <see cref="SemaphoreSlim"/> evita a colisão; o contador faz a leitura ceder a vez.
/// </summary>
internal sealed class PriorityGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private int _writersWaiting;

    public async Task<Releaser> EnterWriteAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _writersWaiting);
        try
        {
            await _semaphore.WaitAsync(cancellationToken);
            return new Releaser(_semaphore);
        }
        finally
        {
            Interlocked.Decrement(ref _writersWaiting);
        }
    }

    public async Task<Releaser> EnterReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await _semaphore.WaitAsync(cancellationToken);
            if (Volatile.Read(ref _writersWaiting) == 0) return new Releaser(_semaphore);
            // Há uma escrita na fila: devolve a vez e entra de novo, atrás dela.
            _semaphore.Release();
            await Task.Yield();
        }
    }

    /// <summary>Devolve a vez ao sair do bloco <c>using</c>.</summary>
    public readonly struct Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose() => semaphore.Release();
    }
}
