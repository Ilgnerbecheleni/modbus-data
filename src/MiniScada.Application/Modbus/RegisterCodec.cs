using System.Buffers.Binary;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Modbus;

/// <summary>Converte registradores de 16 bits no valor da tag e vice-versa, respeitando a ordem dos bytes.</summary>
public static class RegisterCodec
{
    public static double Decode(TagConfig tag, ReadOnlySpan<ushort> registers)
    {
        // stackalloc reserva os 4 bytes na pilha, sem trabalho para o garbage collector.
        Span<ushort> words = stackalloc ushort[tag.Length];
        registers[..tag.Length].CopyTo(words);
        Reorder(words, tag.ByteOrder);

        // Os (double) são necessários: sem eles, o switch assume float como tipo comum
        // e um Int32 grande perderia os últimos dígitos.
        return tag.DataType switch
        {
            TagDataType.Bool => (double)((words[0] >> (tag.BitIndex ?? 0)) & 1),
            TagDataType.Int16 => (double)(short)words[0],
            TagDataType.UInt16 => (double)words[0],
            TagDataType.Int32 => (double)(int)Combine(words),
            TagDataType.Float32 => (double)BitConverter.UInt32BitsToSingle(Combine(words)),
            _ => throw new ArgumentOutOfRangeException(nameof(tag), tag.DataType, null),
        };
    }

    /// <param name="raw">Valor já validado por <see cref="TagConfig.TryToRaw"/>.</param>
    public static ushort[] Encode(TagConfig tag, double raw)
    {
        ushort[] words = tag.DataType switch
        {
            TagDataType.Bool => [raw != 0 ? (ushort)1 : (ushort)0],
            TagDataType.Int16 => [(ushort)(short)raw],
            TagDataType.UInt16 => [(ushort)raw],
            TagDataType.Int32 => Split((uint)(int)raw),
            TagDataType.Float32 => Split(BitConverter.SingleToUInt32Bits((float)raw)),
            _ => throw new ArgumentOutOfRangeException(nameof(tag), tag.DataType, null),
        };
        // Coil é um bit, não um registrador: não há bytes para trocar.
        if (!tag.IsBitArea) Reorder(words, tag.ByteOrder);
        return words;
    }

    // A troca é o seu próprio inverso, então serve para ler e para escrever.
    private static void Reorder(Span<ushort> words, ByteOrder order)
    {
        if (order is ByteOrder.ByteSwap or ByteOrder.WordAndByteSwap)
            foreach (ref var word in words) word = BinaryPrimitives.ReverseEndianness(word);

        if (order is ByteOrder.WordSwap or ByteOrder.WordAndByteSwap && words.Length == 2)
            (words[0], words[1]) = (words[1], words[0]);
    }

    private static uint Combine(ReadOnlySpan<ushort> words) => (uint)words[0] << 16 | words[1];
    private static ushort[] Split(uint value) => [(ushort)(value >> 16), (ushort)value];
}
