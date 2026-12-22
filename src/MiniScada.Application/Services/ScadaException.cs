using MiniScada.Application.Contracts;
using MiniScada.Domain.Common;

namespace MiniScada.Application.Services;

/// <summary>Falha esperada, com texto pronto para o operador. Vira uma resposta de erro na ponte.</summary>
public sealed class ScadaException(BridgeError error) : Exception(error.Message)
{
    public BridgeError Error { get; } = error;

    public static void ThrowIfInvalid(IReadOnlyList<ValidationError> errors)
    {
        if (errors.Count > 0)
            throw new ScadaException(new(BridgeErrorCode.Validation, string.Join(" ", errors.Select(e => e.Message)), errors));
    }
}
