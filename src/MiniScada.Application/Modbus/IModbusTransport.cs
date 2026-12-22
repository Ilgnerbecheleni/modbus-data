using MiniScada.Domain.Modbus;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Modbus;

/// <summary>
/// Uma conexão com o dispositivo. Aceita uma operação por vez; quem usa controla a vez.
/// Qualquer falha que não seja <see cref="ModbusDeviceException"/> inutiliza a conexão: uma resposta
/// atrasada poderia ser lida como se fosse a do pedido seguinte.
/// </summary>
public interface IModbusTransport : IAsyncDisposable
{
    Task ConnectAsync(ModbusConnectionConfig config, CancellationToken cancellationToken);

    /// <summary>Coils e discrete inputs (funções 01 e 02).</summary>
    Task<bool[]> ReadBitsAsync(ReadFunction function, ushort address, ushort count, CancellationToken cancellationToken);

    /// <summary>Holding e input registers (funções 03 e 04).</summary>
    Task<ushort[]> ReadRegistersAsync(ReadFunction function, ushort address, ushort count, CancellationToken cancellationToken);

    /// <summary>Um elemento por registrador; em coil, um único elemento 0 ou 1.</summary>
    Task WriteAsync(WriteFunction function, ushort address, ushort[] values, CancellationToken cancellationToken);
}

/// <summary>O dispositivo respondeu recusando o pedido. A conexão continua boa.</summary>
/// <param name="isAddressProblem">Endereço ou quantidade fora do que o dispositivo oferece.</param>
public sealed class ModbusDeviceException(string message, bool isAddressProblem, Exception? inner = null) : Exception(message, inner)
{
    public bool IsAddressProblem { get; } = isAddressProblem;
}
