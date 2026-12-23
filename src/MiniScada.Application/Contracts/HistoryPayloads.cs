using MiniScada.Domain.Modbus;

namespace MiniScada.Application.Contracts;

/// <summary>Tags e período. Enviado por history.query e history.list.</summary>
public sealed record HistoryQuery(IReadOnlyList<Guid> TagIds, DateTimeOffset From, DateTimeOffset To);

/// <summary>Um ponto do gráfico. V nulo interrompe a linha, porque ali não houve leitura.</summary>
/// <param name="T">Milissegundos desde 1970, o formato de data do JavaScript.</param>
public sealed record HistoryPoint(long T, double? V);

/// <param name="Average">Ponderada pelo tempo: um valor que durou uma hora pesa mais que um que durou um segundo.</param>
public sealed record HistoryStats(long Count, double Min, double Max, double Average);

/// <summary>Resposta de history.query, uma por tag. Os pontos são resumidos; as estatísticas usam todas as leituras.</summary>
/// <param name="Stats">Nulo quando não há leitura boa no período.</param>
public sealed record HistorySeries(Guid TagId, IReadOnlyList<HistoryPoint> Points, HistoryStats? Stats);

/// <summary>Resposta de history.list, da leitura mais nova para a mais antiga.</summary>
public sealed record HistoryReading(Guid TagId, DateTimeOffset Timestamp, double? Value, Quality Quality);

public enum CsvLayout
{
    /// <summary>Uma linha por horário e uma coluna por tag.</summary>
    TagPerColumn,
    /// <summary>Uma linha por leitura, com endereço e qualidade.</summary>
    ReadingPerRow,
}

public enum CsvFormat
{
    /// <summary>Ponto e vírgula entre colunas e vírgula decimal, como o Excel em português espera.</summary>
    Brazilian,
    /// <summary>Vírgula entre colunas, ponto decimal e data ISO 8601.</summary>
    International,
}

/// <summary>history.export.</summary>
public sealed record HistoryExport(IReadOnlyList<Guid> TagIds, DateTimeOffset From, DateTimeOffset To, CsvLayout Layout, CsvFormat Format);

/// <summary>Resposta de history.export; FilePath é nulo quando o usuário cancela.</summary>
public sealed record ExportedFile(string? FilePath, long Rows);
