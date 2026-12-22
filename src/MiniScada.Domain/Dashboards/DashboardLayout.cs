using MiniScada.Domain.Common;
using MiniScada.Domain.Tags;

namespace MiniScada.Domain.Dashboards;

/// <summary>Uma tela do supervisório.</summary>
public sealed record DashboardLayout
{
    /// <summary>Versão do formato salvo em disco, para migrar arquivos antigos no futuro.</summary>
    public int SchemaVersion { get; init; } = 1;
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; init; }

    /// <summary>Posição da aba.</summary>
    public int Order { get; init; }

    /// <summary>Colunas da grade do GridStack.</summary>
    public int Columns { get; init; } = 12;
    public int CellHeightPx { get; init; } = 80;
    public IReadOnlyList<WidgetConfig> Widgets { get; init; } = [];

    public IReadOnlyList<ValidationError> Validate(IReadOnlyDictionary<Guid, TagConfig> tags)
    {
        var errors = new List<ValidationError>();
        if (string.IsNullOrWhiteSpace(Name)) errors.Add(new(nameof(Name), "Informe o nome da tela."));
        if (Columns is < 1 or > 24) errors.Add(new(nameof(Columns), "Use de 1 a 24 colunas."));

        var ids = new HashSet<Guid>();
        foreach (var widget in Widgets)
        {
            var field = $"Widgets[{widget.Id}]";
            var name = widget.Title.Length > 0 ? $"Widget \"{widget.Title}\"" : "Widget sem título";
            if (!ids.Add(widget.Id)) errors.Add(new(field, "Widget duplicado."));

            var (x, y, w, h) = widget.Position;
            if (x < 0 || y < 0 || w < 1 || h < 1 || x + w > Columns)
                errors.Add(new(field, $"{name}: está fora da grade."));

            errors.AddRange(widget.CheckOptions().Select(message => new ValidationError(field, $"{name}: {message}")));

            if (widget.TagId is not { } tagId) continue;
            // Tag excluída não impede salvar a tela: o widget aparece como "sem tag".
            if (tags.TryGetValue(tagId, out var tag) && widget.CheckTag(tag) is { } problem)
                errors.Add(new(field, $"{name}: {problem}"));
        }
        return errors;
    }
}
