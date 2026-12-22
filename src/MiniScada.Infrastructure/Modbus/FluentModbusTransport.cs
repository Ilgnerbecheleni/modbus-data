using System.Buffers.Binary;
using System.Net.Sockets;
using FluentModbus;
using MiniScada.Application.Modbus;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;

namespace MiniScada.Infrastructure.Modbus;

/// <summary>Adapta a biblioteca FluentModbus à interface do sistema.</summary>
public sealed class FluentModbusTransport : IModbusTransport
{
    private readonly ModbusTcpClient _client = new();
    private TcpClient? _tcp;
    private byte _unit;
    private TimeSpan _timeout;

    public async Task ConnectAsync(ModbusConnectionConfig config, CancellationToken cancellationToken)
    {
        _unit = config.UnitId;
        _timeout = TimeSpan.FromMilliseconds(config.TimeoutMs);
        _client.ReadTimeout = _client.WriteTimeout = config.TimeoutMs;

        // NoDelay: comandos são pacotes pequenos e não devem esperar para viajar juntos.
        _tcp = new TcpClient { NoDelay = true };
        await RunAsync(async token =>
        {
            await _tcp.ConnectAsync(config.Host, config.Port, token);
            _client.Initialize(_tcp, ModbusEndianness.BigEndian);
            return true;
        }, cancellationToken);
    }

    public Task<bool[]> ReadBitsAsync(ReadFunction function, ushort address, ushort count, CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            var bytes = function is ReadFunction.Coil
                ? await _client.ReadCoilsAsync(_unit, address, count, token)
                : await _client.ReadDiscreteInputsAsync(_unit, address, count, token);
            // Os bits chegam empacotados, 8 por byte, do menos para o mais significativo.
            var bits = new bool[count];
            for (var i = 0; i < count; i++) bits[i] = (bytes.Span[i / 8] >> (i % 8) & 1) == 1;
            return bits;
        }, cancellationToken);

    public Task<ushort[]> ReadRegistersAsync(ReadFunction function, ushort address, ushort count, CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            var bytes = function is ReadFunction.HoldingRegister
                ? await _client.ReadHoldingRegistersAsync(_unit, address, count, token)
                : await _client.ReadInputRegistersAsync(_unit, address, count, token);
            var registers = new ushort[count];
            for (var i = 0; i < count; i++) registers[i] = BinaryPrimitives.ReadUInt16BigEndian(bytes.Span[(i * 2)..]);
            return registers;
        }, cancellationToken);

    public Task WriteAsync(WriteFunction function, ushort address, ushort[] values, CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            switch (function)
            {
                case WriteFunction.WriteSingleCoil:
                    await _client.WriteSingleCoilAsync(_unit, address, values[0] != 0, token);
                    break;
                case WriteFunction.WriteSingleRegister:
                    await _client.WriteSingleRegisterAsync(_unit, address, ToBytes(values), token);
                    break;
                default:
                    await _client.WriteMultipleRegistersAsync(_unit, address, ToBytes(values), token);
                    break;
            }
            return true;
        }, cancellationToken);

    public ValueTask DisposeAsync()
    {
        _tcp?.Dispose();
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            // WaitAsync devolve o controle no prazo mesmo se a biblioteca demorar a notar o cancelamento.
            return await operation(timeout.Token).WaitAsync(timeout.Token);
        }
        // O código 255 é interno da biblioteca (resposta malformada), não uma recusa do dispositivo.
        catch (ModbusException ex) when ((int)ex.ExceptionCode is > 0 and < 255)
        {
            var isAddress = ex.ExceptionCode is ModbusExceptionCode.IllegalDataAddress or ModbusExceptionCode.IllegalDataValue;
            throw new ModbusDeviceException(Describe(ex.ExceptionCode), isAddress, ex);
        }
        catch (Exception ex)
        {
            // Fecha o socket: a resposta deste pedido ainda pode chegar e confundir o próximo.
            _tcp?.Dispose();
            if (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                throw new TimeoutException($"O dispositivo não respondeu em {_timeout.TotalMilliseconds:0} ms.", ex);
            throw;
        }
    }

    private static byte[] ToBytes(ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), values[i]);
        return bytes;
    }

    private static string Describe(ModbusExceptionCode code) => code switch
    {
        ModbusExceptionCode.IllegalFunction => "O dispositivo não aceita esta função Modbus (exceção 01).",
        ModbusExceptionCode.IllegalDataAddress => "Endereço inexistente no dispositivo (exceção 02).",
        ModbusExceptionCode.IllegalDataValue => "Valor ou quantidade recusados pelo dispositivo (exceção 03).",
        ModbusExceptionCode.ServerDeviceFailure => "Falha interna do dispositivo (exceção 04).",
        ModbusExceptionCode.ServerDeviceBusy => "Dispositivo ocupado (exceção 06).",
        _ => $"O dispositivo recusou o pedido (exceção {(int)code:D2}).",
    };
}
