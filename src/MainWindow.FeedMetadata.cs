using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace Efur.Desktop;

public partial class MainWindow
{
    private readonly HashSet<string> shownApiWarnings = [];

    private FrameworkElement PostSafetyLabels(Post post)
    {
        var row = new WrapPanel { Margin = new(13, 1, 13, 6) };
        if (ApiShapeMonitor.TryNumber(post.Data["r"], out long rating))
        {
            string label = rating switch
            {
                0 => T("Безопасное", "Safe"),
                1 => T("Сомнительное", "Suggestive"),
                2 => T("Откровенное", "Explicit"),
                _ => T("Неизвестный рейтинг", "Unknown rating")
            };
            var badge = new Border
            {
                Background = Brush(rating == 0 ? "#253D37" : "#4D342C"), CornerRadius = new(7),
                Padding = new(8, 3, 8, 3), Margin = new(0, 2, 7, 2),
                Child = Text(label, 12, rating == 0 ? "#BCE8D1" : "#FFDDAD")
            };
            row.Children.Add(badge);
        }

        var warnings = new List<string>();
        foreach (long id in (post.Data["cw"] as JsonArray ?? []).Select(item =>
                     ApiShapeMonitor.TryNumber(item, out long number) ? number : -1).Where(i => i >= 0).Distinct())
        {
            var definition = Api.SensitiveContent.FirstOrDefault(item => item.Id == id);
            warnings.Add(definition is not null && !string.IsNullOrWhiteSpace(definition.Name)
                ? Locale.Get("post_theme_" + id, definition.Name)
                : Locale.Get("post_theme_" + id, T($"Предупреждение №{id}", $"Warning #{id}")));
        }
        if (post.Data["cw"] is JsonNode && warnings.Count == 0 &&
            (post.Data["cw"] is not JsonArray entries || entries.Count > 0))
            warnings.Add(T("Нераспознанное предупреждение", "Unrecognized content warning"));

        if (warnings.Count > 0)
        {
            var label = Text(string.Join(" · ", warnings), 12, "#FFD797");
            label.Margin = new(0, 4, 0, 4);
            row.Children.Add(label);
        }
        if (row.Children.Count == 0) row.Visibility = Visibility.Collapsed;
        return row;
    }

    private TextBlock? PostTagLabels(Post post)
    {
        var tags = (post.Data["t"] as JsonArray ?? []).OfType<JsonValue>()
            .Select(item => item.TryGetValue<string>(out var value) ? value?.Trim().TrimStart('#') ?? "" : "")
            .Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (tags.Length == 0) return null;
        string summary = string.Join("  ", tags.Take(12).Select(tag => "#" + tag));
        if (tags.Length > 12) summary += $"  +{tags.Length - 12}";
        var label = Text(summary, 13, "#E2C677");
        label.Margin = new(14, 6, 14, 4);
        return label;
    }

    private void ShowFeedContractWarning()
    {
        var issues = Api.ApiShape.Reports().Where(report => report.Issues.Length > 0);
        bool newIssue = false;
        foreach (var report in issues)
            foreach (string issue in report.Issues)
                newIssue |= shownApiWarnings.Add($"{report.Endpoint}:{issue}");
        if (newIssue) Notify(T("Формат ответа eFur изменился.",
            "eFur returned a different response format."), false);
    }
}
