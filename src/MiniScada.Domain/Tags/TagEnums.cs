namespace MiniScada.Domain.Tags;

/// <summary>Área de memória do CLP. O número é o código da função Modbus de leitura.</summary>
public enum ReadFunction : byte
{
    Coil = 1,
    DiscreteInput = 2,
    HoldingRegister = 3,
    InputRegister = 4,
}

/// <summary>O número é o código da função Modbus de escrita.</summary>
public enum WriteFunction : byte
{
    WriteSingleCoil = 5,
    WriteSingleRegister = 6,
    WriteMultipleRegisters = 16,
}

public enum TagDataType { Bool, Int16, UInt16, Int32, Float32 }

public enum TagAccess { ReadOnly, ReadWrite }

/// <summary>
/// Ordem dos 4 bytes de um valor de 32 bits em dois registradores.
/// Cada fabricante de CLP escolhe a sua; a letra A é o byte mais significativo.
/// </summary>
public enum ByteOrder
{
    /// <summary>ABCD: padrão Modbus (big-endian).</summary>
    None,
    /// <summary>CDAB: registradores trocados. O caso mais comum em CLPs.</summary>
    WordSwap,
    /// <summary>BADC: bytes trocados dentro de cada registrador.</summary>
    ByteSwap,
    /// <summary>DCBA: little-endian completo.</summary>
    WordAndByteSwap,
}
