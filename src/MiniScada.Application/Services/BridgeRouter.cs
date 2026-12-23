using System.Text.Json;
using MiniScada.Application.Contracts;
using MiniScada.Application.Serialization;
using MiniScada.Domain.Alerts;
using MiniScada.Domain.Dashboards;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;
using R = MiniScada.Application.Contracts.MessageTypes.Requests;

namespace MiniScada.Application.Services;

/// <summary>
/// Recebe o JSON da tela, chama o caso de uso e devolve o JSON da resposta.
/// Não conhece o WebView2, por isso pode ser testado sem abrir janela.
/// </summary>
public sealed class BridgeRouter
{
    private readonly Dictionary<string, Func<BridgeRequest, CancellationToken, Task<object?>>> _handlers;
    private readonly EventLog _log;

    public BridgeRouter(ScadaService scada, IFilePicker files, EventLog log)
    {
        _log = log;
        _handlers = new()
        {
            [R.AppGetState] = Run(() => Task.FromResult(scada.GetState())),
            [R.ConnectionSave] = Run<ModbusConnectionConfig, ModbusConnectionConfig>(scada.SaveConnectionAsync),
            [R.ConnectionStart] = Run(scada.StartAsync),
            [R.ConnectionStop] = Run(scada.StopAsync),
            [R.TagSave] = Run<TagConfig, TagConfig>(scada.SaveTagAsync),
            [R.TagDelete] = Run<DeleteById>(p => scada.DeleteTagAsync(p.Id)),
            [R.CommandWrite] = Run<WriteTagCommand>(scada.WriteAsync),
            [R.CommandPulse] = Run<PulseTagCommand>(scada.PulseAsync),
            [R.DashboardSave] = Run<DashboardLayout, DashboardLayout>(scada.SaveDashboardAsync),
            [R.DashboardDelete] = Run<DeleteById>(p => scada.DeleteDashboardAsync(p.Id)),
            [R.DbSave] = Run<DbConfigInput, DbConfigView>(scada.SaveDatabaseAsync),
            [R.DbTest] = async (request, token) => await scada.TestDatabaseAsync(Payload<DbConfigInput>(request), token),
            [R.DbPickSqliteFile] = Run(async () => new PickedFile(await files.PickSqliteFileAsync())),
            [R.HistorianSave] = Run<HistorianConfig, HistorianConfig>(scada.SaveHistorianAsync),
            [R.HistoryQuery] = async (request, token) => await scada.History.QueryAsync(Payload<HistoryQuery>(request), token),
            [R.HistoryList] = async (request, token) => await scada.History.ListAsync(Payload<HistoryQuery>(request), token),
            [R.HistoryExport] = async (request, token) => await scada.History.ExportAsync(Payload<HistoryExport>(request), files, token),
            [R.AlertSaveEmail] = Run<EmailConfigInput, EmailConfigView>(scada.SaveEmailAsync),
            [R.AlertTestEmail] = async (request, token) => await scada.TestEmailAsync(Payload<EmailConfigInput>(request), token),
            [R.AlertSaveRule] = Run<AlertRule, AlertRule>(scada.SaveAlertRuleAsync),
            [R.AlertDeleteRule] = Run<DeleteById>(p => scada.DeleteAlertRuleAsync(p.Id)),
            [R.AuditList] = async (request, token) => await scada.GetAuditAsync(Payload<AuditQuery>(request).Limit, token),
            [R.DemoLoad] = Run(scada.LoadDemoAsync),
        };
        scada.EventRaised += e => Outgoing?.Invoke(JsonSerializer.Serialize(e, ScadaJson.Options));
    }

    /// <summary>JSON de um evento, disparado em uma thread de trabalho.</summary>
    public event Action<string>? Outgoing;

    public IEnumerable<string> HandledTypes => _handlers.Keys;

    /// <summary>Nunca lança exceção: toda falha vira uma resposta que a tela sabe mostrar.</summary>
    public async Task<string> HandleAsync(string json, CancellationToken cancellationToken = default)
    {
        BridgeRequest? request = null;
        BridgeResponse response;
        try
        {
            request = JsonSerializer.Deserialize<BridgeRequest>(json, ScadaJson.Options) ?? throw new JsonException("Mensagem vazia.");
            response = _handlers.TryGetValue(request.Type, out var handler)
                ? BridgeResponse.Success(request, await handler(request, cancellationToken))
                : BridgeResponse.Failure(request, new(BridgeErrorCode.UnknownType, $"Mensagem desconhecida: {request.Type}."));
        }
        catch (Exception ex)
        {
            response = BridgeResponse.Failure(request ?? new("", "", null), ToError(ex));
        }
        return JsonSerializer.Serialize(response, ScadaJson.Options);
    }

    private BridgeError ToError(Exception exception)
    {
        switch (exception)
        {
            case ScadaException expected:
                return expected.Error;
            case JsonException json:
                return new(BridgeErrorCode.InvalidMessage, $"Dados inválidos: {json.Message}");
            default:
                _log.Error("Sistema", $"Erro inesperado: {exception.Message}");
                return new(BridgeErrorCode.Internal, exception.Message);
        }
    }

    private static T Payload<T>(BridgeRequest request) =>
        (request.Payload is { } payload ? payload.Deserialize<T>(ScadaJson.Options) : default)
        ?? throw new JsonException($"A mensagem {request.Type} exige payload.");

    // Adaptadores: transformam métodos com assinaturas diferentes no formato único da tabela.
    private static Func<BridgeRequest, CancellationToken, Task<object?>> Run(Func<Task> action) =>
        async (_, _) => { await action(); return null; };
    private static Func<BridgeRequest, CancellationToken, Task<object?>> Run<TOut>(Func<Task<TOut>> action) =>
        async (_, _) => await action();
    private static Func<BridgeRequest, CancellationToken, Task<object?>> Run<TIn>(Func<TIn, Task> action) =>
        async (request, _) => { await action(Payload<TIn>(request)); return null; };
    private static Func<BridgeRequest, CancellationToken, Task<object?>> Run<TIn, TOut>(Func<TIn, Task<TOut>> action) =>
        async (request, _) => await action(Payload<TIn>(request));
}
