using System.Globalization;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal sealed record ApiShapeReport(string Endpoint, DateTimeOffset CheckedAt, string[] Issues);

internal sealed class ApiShapeMonitor
{
    private readonly Dictionary<string, ApiShapeReport> reports = [];
    private readonly object sync = new();

    internal ApiShapeReport[] Reports()
    {
        lock (sync) return reports.Values.OrderByDescending(report => report.CheckedAt).ToArray();
    }

    internal void Record(string endpoint, IEnumerable<string> issues)
    {
        lock (sync) reports[endpoint] = new(endpoint, DateTimeOffset.UtcNow, issues.Distinct().ToArray());
    }

    internal void CheckFeed(string endpoint, JsonNode? result)
    {
        var issues = new HashSet<string>();
        if (result is not JsonArray rows)
        {
            issues.Add("result[]");
        }
        else
        {
            foreach (var row in rows)
            {
                var post = row is JsonObject wrapper
                    ? (wrapper["p"] as JsonObject ?? (wrapper.S("className") == "Post" ? wrapper : null))
                    : null;
                if (post is null || post.S("objectId").Length == 0)
                {
                    issues.Add("post.objectId");
                    continue;
                }
                CheckArray(post, "t", item => item is JsonValue value && value.TryGetValue<string>(out _), issues);
                foreach (var field in new[] { "c", "cf", "cw" })
                    CheckArray(post, field, item => TryNumber(item, out _), issues);
                if (post["r"] is JsonNode rating && (!TryNumber(rating, out long value) || value is < 0 or > 2))
                    issues.Add("post.r");
            }
        }
        Record(endpoint, issues);
    }

    internal void CheckContentDefinitions(JsonNode? response)
    {
        if (response is not JsonObject body || body["results"] is not JsonArray groups)
        {
            Record("content config", ["results[]"]);
            return;
        }
        var issues = new HashSet<string>();
        var seen = new HashSet<long>();
        foreach (var group in groups)
        {
            if (group is not JsonObject definition || !TryNumber(definition["i"], out long kind))
            {
                issues.Add("results[].i");
                continue;
            }
            if (kind is < 0 or > 2) continue;
            seen.Add(kind);
            if (definition["d"] is not JsonArray entries ||
                entries.Any(entry => entry is not JsonObject item || !TryNumber(item["i"], out _) || item.S("n").Length == 0))
                issues.Add($"group {kind}: d[].i/n");
        }
        // Guest configuration may omit the sensitive-content group.
        foreach (long group in new long[] { 0, 1 })
            if (!seen.Contains(group)) issues.Add($"group {group}");
        Record("content config", issues);
    }

    private static void CheckArray(JsonObject post, string field, Func<JsonNode?, bool> valid, HashSet<string> issues)
    {
        if (post[field] is JsonNode node && (node is not JsonArray values || values.Any(item => !valid(item))))
            issues.Add($"post.{field}[]");
    }

    internal static bool TryNumber(JsonNode? node, out long number) =>
        long.TryParse(node?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
}
