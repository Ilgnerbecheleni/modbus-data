using MiniScada.Application.Contracts;
using MiniScada.Application.History;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;

namespace MiniScada.Tests;

public class HistoryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 1, 12, 0, 0, 7, TimeSpan.Zero);
    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.CreateCustomTimeZone("BR", TimeSpan.FromHours(-3), "BR", "BR");

    private static TagHistoryEntry Entry(string tag, double ms, double? value, Quality quality = Quality.Good) =>
        new(T0.AddMilliseconds(ms), tag, "400001", value, value, quality);
    private static TagConfig Tag(string name, string unit = "") =>
        new() { Name = name, Unit = unit, Address = 0, ReadFunction = ReadFunction.HoldingRegister, DataType = TagDataType.Int16 };

    private static HistorySeries Reduce(IEnumerable<TagHistoryEntry> entries, TimeSpan period, int buckets = 500, bool breakOnSilence = true)
    {
        var reducer = new SeriesReducer(T0, T0 + period, buckets, breakOnSilence);
        foreach (var entry in entries) reducer.Add(entry);
        return reducer.ToSeries(Guid.Empty);
    }

    private static async Task<string[]> Csv(CsvLayout layout, CsvFormat format, TagConfig[] tags, params TagHistoryEntry[] entries)
    {
        var output = new StringWriter();
        var rows = await new HistoryCsv(output, tags, format, Brasilia).WriteAsync(Stream(), layout, CancellationToken.None);
        var lines = output.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(lines.Length - 1, rows);
        return lines;

        async IAsyncEnumerable<TagHistoryEntry> Stream()
        {
            await Task.Yield();
            foreach (var entry in entries) yield return entry;
        }
    }

    [Fact]
    public void Resumo_e_pequeno_e_preserva_o_pico()
    {
        var entries = Enumerable.Range(0, 100_000).Select(i => Entry("T", i * 1000.0, i == 54_321 ? 999 : i % 10));
        var series = Reduce(entries, TimeSpan.FromSeconds(100_000));
        Assert.InRange(series.Points.Count, 500, 2000);
        Assert.Contains(new HistoryPoint(T0.AddSeconds(54_321).ToUnixTimeMilliseconds(), 999), series.Points);
        Assert.Equal(series.Points.OrderBy(p => p.T), series.Points);
        Assert.Equal((100_000, 0, 999), (series.Stats!.Count, series.Stats.Min, series.Stats.Max));
    }

    [Fact]
    public void Media_considera_o_tempo_em_cada_valor() =>
        Assert.Equal(10, Reduce([Entry("T", 0, 0), Entry("T", 9000, 100), Entry("T", 10_000, 0)], TimeSpan.FromMinutes(1), breakOnSilence: false).Stats!.Average);

    [Fact]
    public void Leitura_ruim_interrompe_a_linha_e_fica_fora_das_estatisticas()
    {
        var series = Reduce([Entry("T", 0, 5), Entry("T", 1000, 5, Quality.Stale), Entry("T", 2000, 7)], TimeSpan.FromMinutes(1));
        Assert.Equal([5, null, 7], series.Points.Select(p => p.V));
        Assert.Equal(2, series.Stats!.Count);
        Assert.Null(Reduce([Entry("T", 0, null, Quality.Bad)], TimeSpan.FromMinutes(1)).Stats);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Silencio_so_interrompe_a_linha_na_gravacao_por_intervalo(bool breakOnSilence, int breaks)
    {
        double[] seconds = [0, 5, 10, 3600, 3605, 3665, 3725]; // parada de uma hora e, depois, intervalo maior
        var series = Reduce(seconds.Select(s => Entry("T", s * 1000, 1)), TimeSpan.FromHours(2), breakOnSilence: breakOnSilence);
        // A troca do intervalo de 5 s para 60 s também conta, uma única vez.
        Assert.Equal(breaks * 2, series.Points.Count(p => p.V is null));
    }

    [Fact]
    public async Task Csv_por_coluna_junta_o_ciclo_e_nao_perde_leitura()
    {
        var lines = await Csv(CsvLayout.TagPerColumn, CsvFormat.Brazilian, [Tag("Nível", "%"), Tag("Bomba")],
            Entry("Nível", 0, 23.400000000000002), Entry("Bomba", 12, 1), // mesmo ciclo
            Entry("Nível", 100, -0.5), Entry("Bomba", 110, 1, Quality.Stale), // tag repetida abre outra linha
            Entry("Bomba", 5000, 0));
        Assert.Equal(
        [
            "Data/hora;Milissegundos;Nível (%);Bomba",
            "01/03/2026 09:00:00;7;23,4;1",
            "01/03/2026 09:00:00;107;-0,5;",
            "01/03/2026 09:00:05;7;;0",
        ], lines);
    }

    [Fact]
    public async Task Csv_por_leitura_traz_qualidade_e_protege_o_separador()
    {
        var lines = await Csv(CsvLayout.ReadingPerRow, CsvFormat.International, [Tag("Forno, \"A\"", "°C")],
            Entry("Forno, \"A\"", 0, 1.5), Entry("Forno, \"A\"", 1000, null, Quality.Bad));
        Assert.Equal(
        [
            "Data/hora,Tag,Endereço,Valor,Unidade,Qualidade",
            "2026-03-01T09:00:00.007-03:00,\"Forno, \"\"A\"\"\",400001,1.5,°C,Boa",
            "2026-03-01T09:00:01.007-03:00,\"Forno, \"\"A\"\"\",400001,,°C,Ruim",
        ], lines);
    }
}
