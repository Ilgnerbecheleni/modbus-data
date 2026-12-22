using MiniScada.Domain.Modbus;

namespace MiniScada.Domain.History;

/// <summary>Uma linha da tabela TagHistory. O Id é gerado pelo banco.</summary>
/// <param name="Address">Referência completa (ex.: 400011), porque só o número não diz a área de memória.</param>
public sealed record TagHistoryEntry(
    DateTimeOffset Timestamp,
    string TagName,
    string Address,
    double? RawValue,
    double? ScaledValue,
    Quality Quality);

public enum CommandStatus { Success, Failed }

/// <summary>Uma linha da tabela CommandAuditLog: tudo o que o operador tentou escrever no dispositivo.</summary>
/// <param name="CommandValue">Em unidade de engenharia, como o operador digitou.</param>
public sealed record CommandAuditEntry(
    DateTimeOffset Timestamp,
    string TagName,
    double CommandValue,
    CommandStatus Status,
    string? ErrorMessage);
