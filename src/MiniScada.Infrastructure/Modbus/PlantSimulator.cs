using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using FluentModbus;
using MiniScada.Application.Services;

namespace MiniScada.Infrastructure.Modbus;

/// <summary>
/// CLP simulado: um servidor Modbus TCP de verdade, só nesta máquina, com uma caldeira que reage aos comandos.
/// O mapa de endereços é o usado em DemoProject.
/// </summary>
public sealed class PlantSimulator : IDeviceSimulator, IDisposable
{
    private const double StepSeconds = 0.1;

    private readonly Lock _lock = new();
    private ModbusTcpServer? _server;
    private Timer? _timer;
    private int _port;

    private double _level = 62, _temperature = 28, _flow, _total, _noise;

    public int Start()
    {
        lock (_lock)
        {
            if (_server is not null) return _port;

            _port = FreePort();
            _server = new ModbusTcpServer(isAsynchronous: true);
            _server.AddUnit(1);
            // Endereços que não existem são recusados, como em um CLP real.
            _server.RequestValidator = (_, _, address, count) =>
                address + count > 100 ? ModbusExceptionCode.IllegalDataAddress : ModbusExceptionCode.OK;

            var holding = _server.GetHoldingRegisterBuffer(1);
            BinaryPrimitives.WriteUInt16BigEndian(holding, 1100);     // SP 110,0 °C
            BinaryPrimitives.WriteUInt16BigEndian(holding[2..], 60);  // bomba a 60 %
            _server.GetCoils(1)[0] = 0b011;                           // bomba e queimador ligados
            Step();
            _server.Start(new IPEndPoint(IPAddress.Loopback, _port));
            _timer = new Timer(_ => { lock (_lock) if (_server is not null) Step(); }, null, TimeSpan.Zero, TimeSpan.FromSeconds(StepSeconds));
            return _port;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _server?.Stop();
            _server?.Dispose();
            _timer = null;
            _server = null;
        }
    }

    public void Dispose() => Stop();

    private void Step()
    {
        lock (_server!.Lock)
        {
            var coils = _server.GetCoils(1);
            var holding = _server.GetHoldingRegisterBuffer(1);
            var inputs = _server.GetInputRegisterBuffer(1);

            var pump = (coils[0] & 1) != 0;
            var burner = (coils[0] & 2) != 0;
            if ((coils[0] & 4) != 0) _total = 0;
            var setpoint = BinaryPrimitives.ReadUInt16BigEndian(holding) / 10.0;
            var speed = Math.Min(100, (int)BinaryPrimitives.ReadUInt16BigEndian(holding[2..]));

            // Física aproximada: enche com a bomba, esvazia com o consumo, aquece até o setpoint e perde calor.
            _noise = _noise * 0.9 + (Random.Shared.NextDouble() - 0.5) * 0.4;
            var targetFlow = pump ? speed : 0;
            _flow += (targetFlow - _flow) * 0.08;
            _level = Math.Clamp(_level + (_flow * 0.035 - 0.3 - _level * 0.028) * StepSeconds, 0, 100);
            var lowLevel = _level < 15;
            var heating = burner && !lowLevel ? Math.Clamp((setpoint - _temperature) * 0.25, 0, 4) : 0;
            _temperature += (heating - (_temperature - 25) * 0.008) * StepSeconds;
            var pressure = Math.Max(0, (_temperature - 60) * 0.075) + 0.4 + _noise * 0.05;
            var current = _flow < 1 ? 0 : 2.5 + _flow * 0.14 + _noise * 0.3;
            _total += _flow * 0.05 * StepSeconds;

            _server.GetDiscreteInputs(1)[0] = (byte)((_flow > 2 ? 1 : 0) | (lowLevel ? 2 : 0));
            BinaryPrimitives.WriteUInt16BigEndian(inputs, (ushort)Math.Round(_level * 10));
            // Float com registradores trocados (CDAB), para a demonstração exercitar o Word Swap.
            var bits = BitConverter.SingleToUInt32Bits((float)(_temperature + _noise * 0.4));
            BinaryPrimitives.WriteUInt16BigEndian(inputs[2..], (ushort)bits);
            BinaryPrimitives.WriteUInt16BigEndian(inputs[4..], (ushort)(bits >> 16));
            BinaryPrimitives.WriteUInt16BigEndian(inputs[6..], (ushort)Math.Round(pressure * 100));
            BinaryPrimitives.WriteUInt16BigEndian(inputs[8..], (ushort)Math.Round(Math.Max(0, current) * 10));
            BinaryPrimitives.WriteInt32BigEndian(inputs[10..], (int)_total);
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
