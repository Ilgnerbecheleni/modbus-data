using MiniScada.Application.Persistence;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;

namespace MiniScada.Tests;

public class RecordingFilterTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TagConfig Tag = new()
    {
        Name = "Nivel", Address = 0, ReadFunction = ReadFunction.InputRegister, DataType = TagDataType.Int16,
    };

    private static int Count(RecordingFilter filter, double value, double seconds, TagConfig? tag = null)
    {
        tag ??= Tag;
        var now = T0.AddSeconds(seconds);
        return filter.Select([ModbusValue.Good(tag, value, now)], new Dictionary<Guid, TagConfig> { [tag.Id] = tag }, now).Count;
    }

    private static RecordingFilter OnChange(double deadband) =>
        new(new() { Enabled = true, Mode = RecordingMode.OnChange, DefaultDeadband = deadband });

    [Fact]
    public void Chave_geral_desligada_nao_grava_nada() =>
        Assert.Equal(0, Count(new(new() { Enabled = false }), 1, 0));

    [Fact]
    public void Intervalo_nao_acumula_o_atraso_do_polling()
    {
        var filter = new RecordingFilter(new() { Enabled = true, IntervalMs = 5000 });
        // Polling de 1,1 s durante 55 s: um registro a cada 5 s, mais o inicial.
        var recorded = Enumerable.Range(0, 51).Sum(i => Count(filter, i, i * 1.1));
        Assert.Equal(12, recorded);
    }

    [Fact]
    public void Intervalo_sobrevive_a_relogio_atrasado()
    {
        var filter = new RecordingFilter(new() { Enabled = true, IntervalMs = 5000 });
        Assert.Equal(1, Count(filter, 1, 3600));
        Assert.Equal(1, Count(filter, 1, 0));
        Assert.Equal(0, Count(filter, 1, 1));
    }

    [Fact]
    public void Deadband_ignora_ruido_mas_registra_deriva_lenta()
    {
        var filter = OnChange(2);
        Assert.Equal([1, 0, 0, 1, 0], new double[] { 10, 11, 12, 13, 12 }.Select((v, i) => Count(filter, v, i)));
    }

    [Fact]
    public void Deadband_da_tag_vence_o_padrao()
    {
        var filter = OnChange(100);
        var tag = Tag with { Deadband = 0 };
        Assert.Equal([1, 1, 0], new double[] { 1, 2, 2 }.Select((v, i) => Count(filter, v, i, tag)));
    }

    [Fact]
    public void Tag_sem_historico_e_ignorada() => Assert.Equal(0, Count(OnChange(0), 1, 0, Tag with { Historize = false }));

    [Fact]
    public void Queda_de_conexao_e_gravada_uma_vez_com_o_horario_da_queda()
    {
        var filter = OnChange(0);
        var tags = new Dictionary<Guid, TagConfig> { [Tag.Id] = Tag };
        var good = ModbusValue.Good(Tag, 7, T0);
        filter.Select([good], tags, T0);
        var stale = good.AsStale("Sem conexão");
        var entry = Assert.Single(filter.Select([stale], tags, T0.AddSeconds(3)));
        Assert.Equal((Quality.Stale, T0.AddSeconds(3)), (entry.Quality, entry.Timestamp));
        Assert.Empty(filter.Select([stale], tags, T0.AddSeconds(4)));
    }
}
