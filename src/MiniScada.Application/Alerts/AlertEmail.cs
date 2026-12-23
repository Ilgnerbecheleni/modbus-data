using System.Globalization;
using System.Net;
using System.Text;
using MiniScada.Domain.Alerts;
using MiniScada.Domain.Tags;

namespace MiniScada.Application.Alerts;

/// <summary>Escreve o e-mail. Vários avisos juntos viram uma mensagem só, para não lotar a caixa de entrada.</summary>
public static class AlertEmail
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("pt-BR");

    public static EmailMessage Compose(IReadOnlyList<AlertEvent> events, TimeZoneInfo zone)
    {
        var subject = events is [var only]
            ? $"[{Label(only.Kind)}] {only.Rule.Name}: {Format(only.Tag, only.Value)}"
            : $"[Alerta] {events.Count} avisos do supervisório";

        var text = new StringBuilder();
        var html = new StringBuilder();
        foreach (var e in events)
        {
            var when = TimeZoneInfo.ConvertTime(e.Timestamp, zone).ToString("dd/MM/yyyy HH:mm:ss", Culture);
            (string Name, string Value)[] rows =
            [
                ("Tag", e.Tag.Description is { Length: > 0 } about ? $"{e.Tag.Name} ({about})" : e.Tag.Name),
                ("Valor lido", Format(e.Tag, e.Value)),
                ("Condição", Describe(e.Rule, e.Tag)),
                ("Horário da leitura", when),
            ];

            text.AppendLine($"{Label(e.Kind).ToUpper(Culture)}: {e.Rule.Name}");
            foreach (var (name, value) in rows) text.AppendLine($"  {name}: {value}");
            text.AppendLine();

            var color = e.Kind is AlertEventKind.Cleared ? "#0a8f1f" : "#c92f30";
            html.Append($"""<div style="margin:0 0 16px;padding:14px 18px;border:1px solid #d5dbdd;border-left:5px solid {color};border-radius:8px">""")
                .Append($"""<div style="color:{color};font-size:13px;font-weight:600">{Encode(Label(e.Kind))}</div>""")
                .Append($"""<div style="margin:2px 0 10px;font-size:18px;font-weight:600">{Encode(e.Rule.Name)}</div><table cellpadding="0" cellspacing="0">""");
            foreach (var (name, value) in rows)
                html.Append($"""<tr><td style="padding:3px 18px 3px 0;color:#69757a">{Encode(name)}</td><td style="padding:3px 0">{Encode(value)}</td></tr>""");
            html.Append("</table></div>");
        }
        text.Append(Footer);
        return new(subject, text.ToString(), Page(html.ToString()));
    }

    public static EmailMessage Test()
    {
        const string body = "O envio de alertas do Mini-Supervisório está funcionando.";
        return new("[Teste] Alertas do supervisório", $"{body}\n\n{Footer}", Page($"<p>{body}</p>"));
    }

    private const string Footer = "Mensagem automática do Mini-Supervisório Modbus TCP.";

    private static string Page(string content) =>
        $"""<!doctype html><html lang="pt-BR"><body style="margin:0;padding:24px;font:14px/1.5 'Segoe UI',Arial,sans-serif;color:#14191b"><div style="max-width:560px">{content}<p style="color:#69757a;font-size:12px">{Footer}</p></div></body></html>""";

    public static string Label(AlertEventKind kind) => kind switch
    {
        AlertEventKind.Raised => "Alerta",
        AlertEventKind.Repeated => "Alerta continua",
        _ => "Normalizado",
    };

    private static string Describe(AlertRule rule, TagConfig tag) => rule.Condition switch
    {
        AlertCondition.Above => $"acima de {Format(tag, rule.Limit)}",
        AlertCondition.Below => $"abaixo de {Format(tag, rule.Limit)}",
        AlertCondition.On => "ligada (1)",
        _ => "desligada (0)",
    };

    public static string Format(TagConfig tag, double value) => tag.DataType is TagDataType.Bool
        ? value != 0 ? "ligada (1)" : "desligada (0)"
        : $"{value.ToString($"N{tag.DecimalPlaces}", Culture)} {tag.Unit}".TrimEnd();

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
