using MiniScada.Domain.Tags;

namespace MiniScada.Application.Modbus;

/// <summary>Um pedido de leitura que atende várias tags vizinhas.</summary>
public sealed record ReadBlock(ReadFunction Function, ushort Address, ushort Count, IReadOnlyList<TagConfig> Tags);

/// <summary>Junta tags de endereços vizinhos: 50 tags seguidas viram 1 pedido na rede em vez de 50.</summary>
public static class ReadPlan
{
    // Limites do protocolo por pedido.
    private const int MaxRegisters = 125;
    private const int MaxBits = 2000;

    public static IReadOnlyList<ReadBlock> Build(IEnumerable<TagConfig> tags)
    {
        var blocks = new List<ReadBlock>();
        foreach (var area in tags.Where(t => t.Enabled).GroupBy(t => t.ReadFunction))
        {
            var limit = area.Key is ReadFunction.Coil or ReadFunction.DiscreteInput ? MaxBits : MaxRegisters;
            var current = new List<TagConfig>();
            int start = 0, end = 0;

            foreach (var tag in area.OrderBy(t => t.Address))
            {
                var tagEnd = Math.Max(end, tag.Address + tag.Length);
                // Só junta endereços sem buraco: muitos CLPs recusam o pedido inteiro se um endereço não existe.
                if (current.Count > 0 && (tag.Address > end || tagEnd - start > limit))
                {
                    blocks.Add(new(area.Key, (ushort)start, (ushort)(end - start), current));
                    current = [];
                }
                if (current.Count == 0)
                {
                    start = tag.Address;
                    tagEnd = tag.Address + tag.Length;
                }
                current.Add(tag);
                end = tagEnd;
            }
            if (current.Count > 0) blocks.Add(new(area.Key, (ushort)start, (ushort)(end - start), current));
        }
        return blocks;
    }

    /// <summary>Uma leitura por tag, para descobrir qual delas o dispositivo recusa.</summary>
    public static IEnumerable<ReadBlock> Split(ReadBlock block) =>
        block.Tags.Select(tag => new ReadBlock(block.Function, tag.Address, (ushort)tag.Length, [tag]));
}
