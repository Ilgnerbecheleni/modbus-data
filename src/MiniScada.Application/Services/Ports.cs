using MiniScada.Domain.Alerts;
using MiniScada.Domain.Dashboards;
using MiniScada.Domain.Modbus;
using MiniScada.Domain.Storage;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Services;

/// <summary>Tudo o que o usuário configura. Imutável: cada alteração gera uma cópia.</summary>
public sealed record ScadaProject
{
    public ModbusConnectionConfig Connection { get; init; } = new();
    public IReadOnlyList<TagConfig> Tags { get; init; } = [];
    public IReadOnlyList<DashboardLayout> Dashboards { get; init; } = [];
    public DbConfig Database { get; init; } = new();
    public HistorianConfig Historian { get; init; } = new();
    public EmailConfig Email { get; init; } = new();
    public IReadOnlyList<AlertRule> AlertRules { get; init; } = [];
}

/// <summary>Guarda o projeto entre uma execução e outra.</summary>
public interface IProjectStore
{
    /// <summary>Devolve um projeto vazio na primeira execução.</summary>
    Task<ScadaProject> LoadAsync();
    Task SaveAsync(ScadaProject project);
}

/// <summary>Janela de escolha de arquivo, que só o Desktop sabe abrir.</summary>
public interface IFilePicker
{
    Task<string?> PickSqliteFileAsync();
    /// <summary>Nulo quando o usuário cancela.</summary>
    Task<string?> PickCsvFileAsync(string suggestedName);
}

/// <summary>CLP simulado, para experimentar o sistema sem equipamento.</summary>
public interface IDeviceSimulator
{
    /// <summary>Liga, se preciso, e devolve a porta local em que atende.</summary>
    int Start();
    void Stop();
}
