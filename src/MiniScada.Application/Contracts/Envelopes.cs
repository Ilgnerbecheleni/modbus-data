using System.Text.Json;
using MiniScada.Domain.Common;

namespace MiniScada.Application.Contracts;

/// <summary>Tela para C#. O <c>Id</c> é criado na tela e volta na resposta, como em um RPC.</summary>
/// <param name="Payload">Fica como JSON cru até o roteador descobrir, pelo Type, qual classe usar.</param>
public sealed record BridgeRequest(string Id, string Type, JsonElement? Payload = null);

/// <summary>Resposta a exatamente uma requisição.</summary>
public sealed record BridgeResponse
{
    public string Kind => "response";
    public required string Id { get; init; }
    public required string Type { get; init; }
    public required bool Ok { get; init; }
    public object? Payload { get; init; }
    public BridgeError? Error { get; init; }

    public static BridgeResponse Success(BridgeRequest request, object? payload = null) =>
        new() { Id = request.Id, Type = request.Type, Ok = true, Payload = payload };

    public static BridgeResponse Failure(BridgeRequest request, BridgeError error) =>
        new() { Id = request.Id, Type = request.Type, Ok = false, Error = error };
}

/// <summary>C# para tela, sem requisição prévia.</summary>
public sealed record BridgeEvent(string Type, object Payload)
{
    public string Kind => "event";
}

public enum BridgeErrorCode
{
    InvalidMessage,
    UnknownType,
    Validation,
    NotFound,
    DeviceOffline,
    WriteRejected,
    Internal,
}

/// <param name="Message">Texto pronto para mostrar ao operador.</param>
/// <param name="Fields">Preenchido em erros de validação, um item por campo.</param>
public sealed record BridgeError(BridgeErrorCode Code, string Message, IReadOnlyList<ValidationError>? Fields = null);
