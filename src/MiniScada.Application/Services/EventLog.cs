using MiniScada.Application.Contracts;

namespace MiniScada.Application.Services;

/// <summary>Eventos mostrados na tela de Logs. Guarda os últimos para quem abrir a tela depois.</summary>
public sealed class EventLog(TimeProvider time)
{
    private const int Capacity = 500;
    private readonly Queue<LogEntry> _entries = new();
    private readonly Lock _lock = new();

    public event Action<LogEntry>? Added;

    public IReadOnlyList<LogEntry> Recent
    {
        get { lock (_lock) return [.. _entries]; }
    }

    public void Info(string source, string message) => Add(LogLevelKind.Info, source, message);
    public void Warning(string source, string message) => Add(LogLevelKind.Warning, source, message);
    public void Error(string source, string message) => Add(LogLevelKind.Error, source, message);

    private void Add(LogLevelKind level, string source, string message)
    {
        var entry = new LogEntry(time.GetUtcNow(), level, source, message);
        lock (_lock)
        {
            _entries.Enqueue(entry);
            if (_entries.Count > Capacity) _entries.Dequeue();
        }
        Added?.Invoke(entry);
    }
}
