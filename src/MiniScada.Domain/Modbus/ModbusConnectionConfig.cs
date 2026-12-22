using MiniScada.Domain.Common;

namespace MiniScada.Domain.Modbus;

public enum ConnectionStatus { Offline, Reconnecting, Online }

public sealed record ModbusConnectionConfig
{
    public string Host { get; init; } = "127.0.0.1";
    public int Port { get; init; } = 502;
    public byte UnitId { get; init; } = 1;
    public int TimeoutMs { get; init; } = 2000;
    public int PollingIntervalMs { get; init; } = 1000;

    /// <summary>Conecta sozinho ao abrir o programa.</summary>
    public bool AutoConnect { get; init; } = true;

    /// <summary>Usa o CLP simulado que vem no programa, ignorando IP e porta.</summary>
    public bool UseSimulator { get; init; }

    public IReadOnlyList<ValidationError> Validate()
    {
        var errors = new List<ValidationError>();
        if (string.IsNullOrWhiteSpace(Host)) errors.Add(new(nameof(Host), "Informe o IP do dispositivo."));
        if (Port is < 1 or > 65535) errors.Add(new(nameof(Port), "A porta deve estar entre 1 e 65535."));
        if (TimeoutMs is < 100 or > 60_000) errors.Add(new(nameof(TimeoutMs), "Use um timeout de 100 a 60000 ms."));
        if (PollingIntervalMs is < 50 or > 3_600_000) errors.Add(new(nameof(PollingIntervalMs), "Use um intervalo de 50 a 3600000 ms."));
        return errors;
    }
}
