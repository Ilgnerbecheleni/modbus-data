using System.Globalization;
using MiniScada.Application.Contracts;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.History;

/// <summary>
/// Escreve o histórico em CSV, linha a linha: o tamanho do período não aumenta o uso de memória.
/// Recebe um <see cref="TextWriter"/>, então não sabe se o destino é um arquivo ou um texto em um teste.
/// </summary>
public sealed class HistoryCsv(TextWriter output, IReadOnlyList<TagConfig> tags, CsvFormat format, TimeZoneInfo zone)
{
    // As tags de um mesmo ciclo são lidas em blocos, com alguns milissegundos de diferença.
    private static readonly TimeSpan SameCycle = TimeSpan.FromMilliseconds(500);

    private readonly bool _brazilian = format is CsvFormat.Brazilian;
    private readonly char _separator = format is CsvFormat.Brazilian ? ';' : ',';
    private readonly NumberFormatInfo _numbers = new() { NumberDecimalSeparator = format is CsvFormat.Brazilian ? "," : "." };

    // Alguns bancos não diferenciam maiúsculas e podem devolver o nome antigo de uma tag renomeada.
    private readonly Dictionary<string, int> _columns =
        tags.Select((tag, i) => (tag.Name, i)).ToDictionary(p => p.Name, p => p.i, StringComparer.OrdinalIgnoreCase);

    /// <returns>Linhas de dados escritas, sem contar o cabeçalho.</returns>
    public Task<long> WriteAsync(IAsyncEnumerable<TagHistoryEntry> entries, CsvLayout layout, CancellationToken cancellationToken) =>
        layout is CsvLayout.TagPerColumn ? WriteColumnsAsync(entries, cancellationToken) : WriteRowsAsync(entries, cancellationToken);

    private async Task<long> WriteColumnsAsync(IAsyncEnumerable<TagHistoryEntry> entries, CancellationToken cancellationToken)
    {
        await WriteLineAsync([.. TimeHeader(), .. tags.Select(t => t.Unit.Length > 0 ? $"{t.Name} ({t.Unit})" : t.Name)]);

        var rows = 0L;
        var cells = new TagHistoryEntry?[tags.Count];
        DateTimeOffset? rowTime = null;

        await foreach (var entry in entries.WithCancellation(cancellationToken))
        {
            if (!_columns.TryGetValue(entry.TagName, out var column)) continue;
            // Uma tag que se repete sempre abre outra linha; por isso nenhuma leitura é descartada.
            if (rowTime is { } start && (cells[column] is not null || entry.Timestamp - start > SameCycle))
            {
                await FlushAsync(start);
                rowTime = null;
            }
            rowTime ??= entry.Timestamp;
            cells[column] = entry;
        }
        if (rowTime is { } last) await FlushAsync(last);
        return rows;

        async Task FlushAsync(DateTimeOffset time)
        {
            // Célula vazia = sem leitura válida naquele horário. Repetir o valor anterior inventaria um dado.
            await WriteLineAsync([.. Time(time), .. cells.Select(c => c?.Quality is Quality.Good ? Number(c.ScaledValue) : "")]);
            Array.Clear(cells);
            rows++;
        }
    }

    private async Task<long> WriteRowsAsync(IAsyncEnumerable<TagHistoryEntry> entries, CancellationToken cancellationToken)
    {
        await WriteLineAsync([.. TimeHeader(), "Tag", "Endereço", "Valor", "Unidade", "Qualidade"]);
        var rows = 0L;
        await foreach (var entry in entries.WithCancellation(cancellationToken))
        {
            if (!_columns.TryGetValue(entry.TagName, out var column)) continue;
            await WriteLineAsync([.. Time(entry.Timestamp), entry.TagName, entry.Address, Number(entry.ScaledValue), tags[column].Unit, Label(entry.Quality)]);
            rows++;
        }
        return rows;
    }

    // No Excel em português, um horário com milissegundos na mesma célula aparece como "00:05,1".
    private string[] TimeHeader() => _brazilian ? ["Data/hora", "Milissegundos"] : ["Data/hora"];

    private string[] Time(DateTimeOffset value)
    {
        var local = TimeZoneInfo.ConvertTime(value, zone);
        return _brazilian
            ? [local.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture), local.Millisecond.ToString(CultureInfo.InvariantCulture)]
            : [local.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture)];
    }

    // Este formato usa até 15 dígitos significativos: 23.400000000000002 sai como 23,4.
    private string Number(double? value) => value?.ToString("0.###############", _numbers) ?? "";

    private static string Label(Quality quality) => quality switch
    {
        Quality.Good => "Boa",
        Quality.Stale => "Desatualizada",
        _ => "Ruim",
    };

    private Task WriteLineAsync(IEnumerable<string> fields) => output.WriteAsync(string.Join(_separator, fields.Select(Escape)) + "\r\n");

    private string Escape(string field) =>
        field.Contains(_separator) || field.AsSpan().ContainsAny('"', '\r', '\n') ? $"\"{field.Replace("\"", "\"\"")}\"" : field;
}
