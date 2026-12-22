using System.Diagnostics.CodeAnalysis;
using MiniScada.Domain.Common;

namespace MiniScada.Domain.Tags;

/// <summary>Cadastro de uma variável do CLP. Imutável: para editar, crie uma cópia com <c>with</c>.</summary>
public sealed record TagConfig
{
    /// <summary>Tamanho da coluna TagName no banco.</summary>
    public const int MaxNameLength = 100;

    /// <summary>Identidade estável: os widgets apontam para cá, então renomear a tag não quebra telas.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Nome único, também gravado no histórico.</summary>
    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>Endereço do protocolo, começando em 0 (o "40001" do manual é o endereço 0).</summary>
    public required ushort Address { get; init; }

    public required ReadFunction ReadFunction { get; init; }

    /// <summary>Obrigatória quando <see cref="Access"/> é ReadWrite; nula nos demais casos.</summary>
    public WriteFunction? WriteFunction { get; init; }

    public required TagDataType DataType { get; init; }

    public ByteOrder ByteOrder { get; init; } = ByteOrder.None;

    /// <summary>Bit (0 a 15) lido quando a tag é Bool e está em um registrador.</summary>
    public int? BitIndex { get; init; }

    public double Gain { get; init; } = 1;
    public double Offset { get; init; }
    public string Unit { get; init; } = "";
    public int DecimalPlaces { get; init; } = 2;

    public TagAccess Access { get; init; } = TagAccess.ReadOnly;

    /// <summary>Limites de escrita em unidade de engenharia, conferidos no C# além da tela.</summary>
    public double? WriteMin { get; init; }
    public double? WriteMax { get; init; }

    public bool Enabled { get; init; } = true;

    /// <summary>Se a tag participa do histórico quando a gravação geral está ligada.</summary>
    public bool Historize { get; init; } = true;

    /// <summary>Banda morta própria da tag; nula usa o padrão do historiador.</summary>
    public double? Deadband { get; init; }

    public bool IsBitArea => ReadFunction is ReadFunction.Coil or ReadFunction.DiscreteInput;

    /// <summary>Quantos registradores (ou bits) a tag ocupa no CLP.</summary>
    public int Length => DataType is TagDataType.Int32 or TagDataType.Float32 ? 2 : 1;

    /// <summary>Referência no formato de 6 dígitos dos manuais, por exemplo 400001.</summary>
    public string ModiconReference
    {
        get
        {
            var prefix = ReadFunction switch
            {
                ReadFunction.Coil => 0,
                ReadFunction.DiscreteInput => 1,
                ReadFunction.InputRegister => 3,
                _ => 4,
            };
            return $"{prefix}{Address + 1:D5}";
        }
    }

    /// <summary>Valor bruto do CLP para unidade de engenharia.</summary>
    public double ToEngineering(double raw) => DataType is TagDataType.Bool ? raw : raw * Gain + Offset;

    /// <summary>
    /// Valor digitado pelo operador para valor bruto. Recusa em vez de truncar:
    /// um estouro silencioso enviaria um setpoint errado para o equipamento.
    /// </summary>
    public bool TryToRaw(double engineering, out double raw, [NotNullWhen(false)] out string? error)
    {
        raw = 0;
        error = null;

        if (Access is not TagAccess.ReadWrite)
            error = $"A tag '{Name}' é somente leitura.";
        else if (!double.IsFinite(engineering))
            error = "Valor numérico inválido.";
        else if (DataType is TagDataType.Bool && engineering is not (0 or 1))
            error = "Uma tag Bool aceita apenas 0 ou 1.";
        else if (engineering < WriteMin)
            error = $"Valor abaixo do mínimo permitido ({WriteMin} {Unit}).";
        else if (engineering > WriteMax)
            error = $"Valor acima do máximo permitido ({WriteMax} {Unit}).";

        if (error is not null) return false;

        if (DataType is TagDataType.Bool)
        {
            raw = engineering;
            return true;
        }

        var candidate = (engineering - Offset) / Gain;
        if (DataType is not TagDataType.Float32)
            candidate = Math.Round(candidate, MidpointRounding.AwayFromZero);

        var (min, max) = RawRange(DataType);
        // A negação também barra NaN, para o qual toda comparação é falsa.
        if (!(candidate >= min && candidate <= max))
        {
            error = $"O valor não cabe no tipo {DataType} da tag '{Name}'.";
            return false;
        }

        raw = candidate;
        return true;
    }

    public IReadOnlyList<ValidationError> Validate()
    {
        var errors = new List<ValidationError>();
        void Check(bool ok, string field, string message)
        {
            if (!ok) errors.Add(new ValidationError(field, message));
        }

        Check(!string.IsNullOrWhiteSpace(Name), nameof(Name), "Informe o nome da tag.");
        Check(Name is null || Name.Length <= MaxNameLength, nameof(Name), $"Use no máximo {MaxNameLength} caracteres.");
        Check(Address + Length - 1 <= ushort.MaxValue, nameof(Address), "A tag de 32 bits ultrapassa o último endereço (65535).");
        Check(double.IsFinite(Gain) && Gain != 0, nameof(Gain), "O ganho deve ser diferente de zero.");
        Check(double.IsFinite(Offset), nameof(Offset), "Offset inválido.");
        Check(DecimalPlaces is >= 0 and <= 10, nameof(DecimalPlaces), "Use de 0 a 10 casas decimais.");
        Check(Deadband is null or >= 0, nameof(Deadband), "A banda morta não pode ser negativa.");
        Check(!(WriteMin > WriteMax), nameof(WriteMin), "O mínimo de escrita é maior que o máximo.");

        if (IsBitArea)
        {
            Check(DataType is TagDataType.Bool, nameof(DataType), "Coils e discrete inputs só aceitam o tipo Bool.");
            Check(BitIndex is null, nameof(BitIndex), "O índice de bit só se aplica a registradores.");
        }
        else if (DataType is TagDataType.Bool)
        {
            Check(BitIndex is >= 0 and <= 15, nameof(BitIndex), "Informe o bit de 0 a 15 do registrador.");
        }
        else
        {
            Check(BitIndex is null, nameof(BitIndex), "O índice de bit só se aplica ao tipo Bool.");
        }

        ValidateWrite(Check);
        return errors;
    }

    private void ValidateWrite(Action<bool, string, string> check)
    {
        if (Access is TagAccess.ReadOnly)
        {
            check(WriteFunction is null, nameof(WriteFunction), "Tag somente leitura não usa função de escrita.");
            return;
        }

        check(ReadFunction is ReadFunction.Coil or ReadFunction.HoldingRegister, nameof(Access),
            "No Modbus, só coils e holding registers aceitam escrita.");

        // Gravar um único bit exigiria ler, alterar e regravar a palavra inteira,
        // podendo desfazer uma mudança que o CLP fez no meio do caminho.
        check(!(ReadFunction is ReadFunction.HoldingRegister && DataType is TagDataType.Bool), nameof(Access),
            "Bit de registrador é somente leitura. Para comandar, use um coil ou o registrador inteiro.");

        switch (WriteFunction)
        {
            case null:
                check(false, nameof(WriteFunction), "Escolha a função de escrita.");
                break;
            case Tags.WriteFunction.WriteSingleCoil:
                check(ReadFunction is ReadFunction.Coil, nameof(WriteFunction), "A função 05 só escreve em coils.");
                break;
            default:
                check(ReadFunction is ReadFunction.HoldingRegister, nameof(WriteFunction), "As funções 06 e 16 só escrevem em holding registers.");
                check(!(WriteFunction is Tags.WriteFunction.WriteSingleRegister && Length > 1), nameof(WriteFunction),
                    "Valores de 32 bits exigem a função 16, que grava os dois registradores juntos.");
                break;
        }
    }

    private static (double Min, double Max) RawRange(TagDataType type) => type switch
    {
        TagDataType.Int16 => (short.MinValue, short.MaxValue),
        TagDataType.UInt16 => (ushort.MinValue, ushort.MaxValue),
        TagDataType.Int32 => (int.MinValue, int.MaxValue),
        TagDataType.Float32 => (float.MinValue, float.MaxValue),
        _ => (0, 1),
    };
}
