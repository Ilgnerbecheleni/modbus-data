using System.Net;
using System.Net.Sockets;
using FluentModbus;
using MiniScada.Application.Contracts;
using MiniScada.Application.Modbus;
using MiniScada.Application.Services;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;
using MiniScada.Infrastructure.Modbus;

namespace MiniScada.Tests;

public class RegisterCodecTests
{
    private static TagConfig Tag(TagDataType type, ByteOrder order = ByteOrder.None, int? bit = null) => new()
    {
        Name = "T", Address = 0, ReadFunction = ReadFunction.HoldingRegister, DataType = type, ByteOrder = order, BitIndex = bit,
    };

    // 123,456 em IEEE 754 é 42 F6 E9 79 (A B C D).
    [Theory]
    [InlineData(ByteOrder.None, 0x42F6, 0xE979)]
    [InlineData(ByteOrder.WordSwap, 0xE979, 0x42F6)]
    [InlineData(ByteOrder.ByteSwap, 0xF642, 0x79E9)]
    [InlineData(ByteOrder.WordAndByteSwap, 0x79E9, 0xF642)]
    public void Float_nas_quatro_ordens(ByteOrder order, int first, int second)
    {
        var tag = Tag(TagDataType.Float32, order);
        ushort[] registers = [(ushort)first, (ushort)second];
        Assert.Equal(123.456f, (float)RegisterCodec.Decode(tag, registers));
        Assert.Equal(registers, RegisterCodec.Encode(tag, 123.456f));
    }

    [Theory]
    [InlineData(TagDataType.Int16, -1234)]
    [InlineData(TagDataType.UInt16, 65535)]
    [InlineData(TagDataType.Int32, -123456789)]
    [InlineData(TagDataType.Int32, int.MaxValue)]
    public void Inteiros_vao_e_voltam_em_todas_as_ordens(TagDataType type, double value)
    {
        foreach (var order in Enum.GetValues<ByteOrder>())
            Assert.Equal(value, RegisterCodec.Decode(Tag(type, order), RegisterCodec.Encode(Tag(type, order), value)));
    }

    [Fact]
    public void Bit_de_registrador()
    {
        Assert.Equal(1, RegisterCodec.Decode(Tag(TagDataType.Bool, bit: 15), [0x8000]));
        Assert.Equal(0, RegisterCodec.Decode(Tag(TagDataType.Bool, bit: 14), [0x8000]));
    }

    [Fact]
    public void Plano_junta_vizinhos_e_respeita_buracos_e_limite()
    {
        TagConfig At(int address, TagDataType type = TagDataType.Int16) => Tag(type) with { Address = (ushort)address };
        var blocks = ReadPlan.Build([At(2), At(0, TagDataType.Float32), At(1), At(10), At(11) with { Enabled = false }]);
        Assert.Equal([(0, 3), (10, 1)], blocks.Select(b => ((int)b.Address, (int)b.Count)));

        var many = ReadPlan.Build(Enumerable.Range(0, 300).Select(i => At(i)));
        Assert.Equal([125, 125, 50], many.Select(b => (int)b.Count));
        Assert.Equal(65535, Assert.Single(ReadPlan.Build([At(65535)])).Address);
    }
}

/// <summary>Motor completo contra um servidor Modbus TCP de verdade, na própria máquina.</summary>
public sealed class ModbusEngineTests : IAsyncDisposable
{
    private readonly int _port = FreePort();
    private readonly EventLog _log = new(TimeProvider.System);
    private readonly ModbusEngine _engine;
    private readonly List<CommandAuditEntry> _audit = [];
    private ModbusTcpServer? _server;

    private static readonly TagConfig Speed = new()
    {
        Name = "Velocidade", Address = 0, ReadFunction = ReadFunction.HoldingRegister, WriteFunction = WriteFunction.WriteSingleRegister,
        DataType = TagDataType.UInt16, Gain = 0.1, Access = TagAccess.ReadWrite, WriteMax = 100,
    };
    private static readonly TagConfig Temperature = new()
    {
        Name = "Temperatura", Address = 1, ReadFunction = ReadFunction.HoldingRegister, WriteFunction = WriteFunction.WriteMultipleRegisters,
        DataType = TagDataType.Float32, ByteOrder = ByteOrder.WordSwap, Access = TagAccess.ReadWrite,
    };
    private static readonly TagConfig Motor = new()
    {
        Name = "Motor", Address = 9, ReadFunction = ReadFunction.Coil, WriteFunction = WriteFunction.WriteSingleCoil,
        DataType = TagDataType.Bool, Access = TagAccess.ReadWrite,
    };

    public ModbusEngineTests()
    {
        _engine = new ModbusEngine(_ => new FluentModbusTransport(), _log, TimeProvider.System);
        _engine.CommandIssued += entry => { lock (_audit) _audit.Add(entry); };
        StartServer();
    }

    private ModbusConnectionConfig Config => new() { Port = _port, PollingIntervalMs = 50, TimeoutMs = 500 };

    private void StartServer()
    {
        _server = new ModbusTcpServer(isAsynchronous: true);
        _server.AddUnit(1);
        _server.RequestValidator = (_, _, address, count) =>
            address + count > 1000 ? ModbusExceptionCode.IllegalDataAddress : ModbusExceptionCode.OK;
        _server.Start(new IPEndPoint(IPAddress.Loopback, _port));
    }

    private void StopServer()
    {
        _server?.Stop();
        _server?.Dispose();
        _server = null;
    }

    public async ValueTask DisposeAsync()
    {
        await _engine.DisposeAsync();
        StopServer();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task Until(Func<bool> condition, string what, int seconds = 10)
    {
        for (var i = 0; i < seconds * 50; i++)
        {
            if (condition()) return;
            await Task.Delay(20);
        }
        Assert.Fail($"Tempo esgotado esperando: {what}");
    }

    private ModbusValue? Value(TagConfig tag) => _engine.Values.FirstOrDefault(v => v.TagId == tag.Id);
    private bool Coil(int index) { lock (_server!.Lock) return (_server.GetCoils(1)[index / 8] >> (index % 8) & 1) == 1; }

    private async Task Connect(params TagConfig[] tags)
    {
        _engine.SetTags(tags);
        await _engine.StartAsync(Config);
        await Until(() => _engine.Status.Status is ConnectionStatus.Online, "conectar");
    }

    [Fact]
    public async Task Escreve_e_le_de_volta_os_tres_tipos_de_escrita()
    {
        await Connect(Speed, Temperature, Motor);
        Assert.True((await _engine.WriteAsync(Speed.Id, 42.5)).Success);
        Assert.True((await _engine.WriteAsync(Temperature.Id, -12.25)).Success);
        Assert.True((await _engine.WriteAsync(Motor.Id, 1)).Success);

        await Until(() => Value(Speed)?.ScaledValue == 42.5 && Value(Temperature)?.ScaledValue == -12.25 && Value(Motor)?.RawValue == 1, "ler de volta");
        Assert.Equal(425, Value(Speed)!.RawValue);
        Assert.All(_audit, a => Assert.Equal(CommandStatus.Success, a.Status));
    }

    [Fact]
    public async Task Escrita_invalida_ou_sem_conexao_e_recusada_e_auditada()
    {
        _engine.SetTags([Speed]);
        Assert.Equal(BridgeErrorCode.DeviceOffline, (await _engine.WriteAsync(Speed.Id, 1)).Code);
        Assert.Equal(BridgeErrorCode.Validation, (await _engine.WriteAsync(Speed.Id, 101)).Code);
        Assert.Equal(2, _audit.Count(a => a.Status is CommandStatus.Failed));
    }

    [Fact]
    public async Task Tag_com_endereco_errado_nao_derruba_as_vizinhas()
    {
        var last = Speed with { Id = Guid.NewGuid(), Address = 999 };
        var beyond = Speed with { Id = Guid.NewGuid(), Address = 1000 };
        await Connect(last, beyond);
        await Until(() => Value(last)?.Quality is Quality.Good && Value(beyond)?.Quality is Quality.Bad, "isolar a tag ruim");
        Assert.Equal(ConnectionStatus.Online, _engine.Status.Status);
        Assert.Equal(BridgeErrorCode.WriteRejected, (await _engine.WriteAsync(beyond.Id, 1)).Code);
    }

    [Fact]
    public async Task Reconecta_sozinho_e_marca_valores_como_antigos()
    {
        await Connect(Speed);
        await Until(() => Value(Speed)?.Quality is Quality.Good, "primeira leitura");
        StopServer();
        await Until(() => _engine.Status.Status is ConnectionStatus.Reconnecting && Value(Speed)!.Quality is Quality.Stale, "perceber a queda");
        StartServer();
        await Until(() => _engine.Status.Status is ConnectionStatus.Online && Value(Speed)!.Quality is Quality.Good, "reconectar", 20);
    }

    [Fact]
    public async Task Dispositivo_mudo_gera_timeout()
    {
        StopServer();
        using var mute = new TcpListener(IPAddress.Loopback, _port);
        mute.Start(); // aceita a conexão e nunca responde
        _engine.SetTags([Speed]);
        await _engine.StartAsync(Config);
        await Until(() => _engine.Status is { Status: ConnectionStatus.Reconnecting, Message: { } m } && m.Contains("500 ms"), "timeout");
    }

    [Fact]
    public async Task Pulso_liga_e_desliga()
    {
        await Connect(Motor);
        Assert.True((await _engine.PulseAsync(Motor.Id, 1, 0, TimeSpan.FromMilliseconds(300))).Success);
        Assert.True(Coil(9));
        Assert.Equal(BridgeErrorCode.WriteRejected, (await _engine.PulseAsync(Motor.Id, 1, 0, TimeSpan.FromMilliseconds(300))).Code);
        await Until(() => !Coil(9), "desligar");
        await Until(() => _audit.Count == 2, "auditar");
    }

    [Fact]
    public async Task Desconectar_no_meio_do_pulso_desliga_a_saida()
    {
        await Connect(Motor);
        await _engine.PulseAsync(Motor.Id, 1, 0, TimeSpan.FromSeconds(30));
        Assert.True(Coil(9));
        await _engine.StopAsync();
        Assert.False(Coil(9));
        Assert.Equal(ConnectionStatus.Offline, _engine.Status.Status);
    }

    [Fact]
    public async Task Pulso_termina_mesmo_se_a_rede_cair_no_meio()
    {
        await Connect(Motor);
        await _engine.PulseAsync(Motor.Id, 1, 0, TimeSpan.FromMilliseconds(400));
        StopServer();
        await Task.Delay(600);
        StartServer();
        lock (_server!.Lock) _server.GetCoils(1)[1] = 0b10; // o CLP manteve a saída ligada
        await Until(() => !Coil(9), "desligar após reconectar", 20);
    }

    [Fact]
    public async Task Escritas_passam_na_frente_de_um_polling_pesado()
    {
        // 200 blocos separados: um ciclo de leitura longo e sem pausa.
        var tags = Enumerable.Range(0, 200).Select(i => Speed with { Id = Guid.NewGuid(), Name = $"T{i}", Address = (ushort)(i * 3 + 10) });
        _engine.SetTags(tags.Append(Speed));
        await _engine.StartAsync(Config with { PollingIntervalMs = 50 });
        await Until(() => _engine.Status.Status is ConnectionStatus.Online, "conectar");

        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(i => _engine.WriteAsync(Speed.Id, i)));
        Assert.All(results, r => Assert.True(r.Success, r.Error));
        await Until(() => Value(Speed)?.Quality is Quality.Good, "continuar lendo");
    }
}

public class PriorityGateTests
{
    [Fact]
    public async Task Escrita_que_chega_depois_passa_antes_da_leitura()
    {
        var gate = new PriorityGate();
        var order = new List<string>();
        var first = await gate.EnterReadAsync(default);
        var read = Enter(gate.EnterReadAsync(default), "leitura");
        var write = Enter(gate.EnterWriteAsync(default), "escrita");
        first.Dispose();
        await Task.WhenAll(read, write);
        Assert.Equal(["escrita", "leitura"], order);

        async Task Enter(Task<PriorityGate.Releaser> turn, string name)
        {
            using (await turn) order.Add(name);
        }
    }
}
