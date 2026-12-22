using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;

namespace MiniScada.Tests;

public class TagConfigTests
{
    private static readonly TagConfig Setpoint = new()
    {
        Name = "SP_Temperatura",
        Address = 10,
        ReadFunction = ReadFunction.HoldingRegister,
        WriteFunction = WriteFunction.WriteSingleRegister,
        DataType = TagDataType.Int16,
        Gain = 0.1,
        Offset = -50,
        Unit = "°C",
        Access = TagAccess.ReadWrite,
        WriteMin = 0,
        WriteMax = 200,
    };

    [Fact]
    public void Escala_ida_e_volta_preserva_o_valor()
    {
        Assert.Empty(Setpoint.Validate());
        Assert.True(Setpoint.TryToRaw(85.5, out var raw, out _));
        Assert.Equal(1355, raw);
        Assert.Equal(85.5, Setpoint.ToEngineering(raw), 10);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(201)]
    [InlineData(double.NaN)]
    public void Escrita_fora_dos_limites_e_recusada(double value)
    {
        Assert.False(Setpoint.TryToRaw(value, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Valor_que_nao_cabe_no_registrador_e_recusado() =>
        Assert.False((Setpoint with { WriteMax = null }).TryToRaw(5000, out _, out _));

    [Fact]
    public void Tag_somente_leitura_recusa_escrita() =>
        Assert.False((Setpoint with { Access = TagAccess.ReadOnly }).TryToRaw(10, out _, out _));

    public static TheoryData<TagConfig, string> Invalidas => new()
    {
        { Setpoint with { Gain = 0 }, "Gain" },
        { Setpoint with { DataType = TagDataType.Float32 }, "WriteFunction" },
        { Setpoint with { WriteFunction = WriteFunction.WriteSingleCoil }, "WriteFunction" },
        { Setpoint with { WriteFunction = null }, "WriteFunction" },
        { Setpoint with { ReadFunction = ReadFunction.InputRegister }, "Access" },
        { Setpoint with { DataType = TagDataType.Bool, BitIndex = 3 }, "Access" },
        { Setpoint with { ReadFunction = ReadFunction.Coil }, "DataType" },
        { Setpoint with { Address = 65535, DataType = TagDataType.Int32 }, "Address" },
    };

    [Theory]
    [MemberData(nameof(Invalidas))]
    public void Combinacoes_impossiveis_no_Modbus_sao_apontadas(TagConfig tag, string field) =>
        Assert.Contains(tag.Validate(), e => e.Field == field);

    [Fact]
    public void Referencia_segue_a_numeracao_dos_manuais()
    {
        Assert.Equal("400011", Setpoint.ModiconReference);
        Assert.Equal("000001", (Setpoint with { ReadFunction = ReadFunction.Coil, Address = 0 }).ModiconReference);
        Assert.Equal("465536", (Setpoint with { Address = 65535 }).ModiconReference);
    }

    [Fact]
    public void Float_corrompido_vira_qualidade_ruim_em_vez_de_NaN()
    {
        var value = ModbusValue.Good(Setpoint, double.NaN, DateTimeOffset.UnixEpoch);
        Assert.Equal(Quality.Bad, value.Quality);
        Assert.Null(value.ScaledValue);
    }

    [Fact]
    public void Valor_velho_mantem_leitura_e_horario()
    {
        var stale = ModbusValue.Good(Setpoint, 1000, DateTimeOffset.UnixEpoch).AsStale("Sem conexão");
        Assert.Equal((Quality.Stale, 1000d, DateTimeOffset.UnixEpoch), (stale.Quality, stale.RawValue!.Value, stale.Timestamp));
    }
}
