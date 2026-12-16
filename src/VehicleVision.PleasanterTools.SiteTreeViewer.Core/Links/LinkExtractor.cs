using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;

/// <summary>
/// <c>Sites.SiteSettings</c>（JSON）から、サイトのリンクを取り出す。
/// Pleasanter は <c>Links</c>（保存された項目）と、列の <c>ChoicesText</c> の <c>[[サイトID]]</c> の両方からリンクを導くので、両方を見る。
/// 壊れた JSON・<c>Links</c> が無い設定は、例外にせず結果で返す。
/// </summary>
public static partial class LinkExtractor
{
    public sealed record Extracted(IReadOnlyList<ErRelation> Relations, string? Error);

    public static Extracted Extract(long siteId, string? siteSettings)
    {
        if (string.IsNullOrWhiteSpace(siteSettings))
        {
            return new Extracted([], null);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(siteSettings);
        }
        catch (JsonException ex)
        {
            return new Extracted([], $"JSON を解釈できない（{ex.GetType().Name}）");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new Extracted([], "設定が JSON のオブジェクトではない");
            }

            var found = new Dictionary<(string Column, long Target), ErRelation>();

            // Links（ルックアップなどの詳細を持つ。先に入れて、ChoicesText 側で上書きしない）
            if (root.TryGetProperty("Links", out var links) && links.ValueKind == JsonValueKind.Array)
            {
                foreach (var link in links.EnumerateArray())
                {
                    AddLink(siteId, link, "Links", found);
                }
            }

            if (root.TryGetProperty("Columns", out var columns) && columns.ValueKind == JsonValueKind.Array)
            {
                foreach (var column in columns.EnumerateArray())
                {
                    AddChoices(siteId, column, found);
                }
            }

            return new Extracted(found.Values.OrderBy(r => r.ColumnName, StringComparer.Ordinal).ThenBy(r => r.TargetSiteId).ToList(), null);
        }
    }

    private static void AddLink(long siteId, JsonElement link, string origin, Dictionary<(string, long), ErRelation> found)
    {
        if (link.ValueKind != JsonValueKind.Object
            || !link.TryGetProperty("ColumnName", out var columnName)
            || columnName.ValueKind != JsonValueKind.String
            || !link.TryGetProperty("SiteId", out var target)
            || target.ValueKind != JsonValueKind.Number
            || !target.TryGetInt64(out var targetId)
            || targetId <= 0)
        {
            return;
        }

        // TableName（Depts・Groups・Users）は、サイトではなく Pleasanter の組織・グループ・ユーザーへのリンク
        if (link.TryGetProperty("TableName", out var table) && table.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(table.GetString()))
        {
            return;
        }

        var lookups = link.TryGetProperty("Lookups", out var l) ? ReadLookups(l) : [];
        found.TryAdd((columnName.GetString()!, targetId), new ErRelation(siteId, columnName.GetString()!, targetId, origin, lookups));
    }

    /// <summary>Lookups の配列。From・To が文字列でない項目は読み飛ばす。Type は文字列（Value・DisplayName）でも数値（0・1）でもよい。</summary>
    private static List<ErLookup> ReadLookups(JsonElement lookups)
    {
        var result = new List<ErLookup>();
        if (lookups.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in lookups.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("From", out var from) || from.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("To", out var to) || to.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var type = "Value";
            if (item.TryGetProperty("Type", out var t))
            {
                if (t.ValueKind == JsonValueKind.String && string.Equals(t.GetString(), "DisplayName", StringComparison.OrdinalIgnoreCase))
                {
                    type = "DisplayName";
                }
                else if (t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var n) && n == 1)
                {
                    type = "DisplayName";
                }
            }

            // Overwrite は、偽のときだけ保存される（既定は上書きする）
            var overwrite = !(item.TryGetProperty("Overwrite", out var o) && o.ValueKind == JsonValueKind.False);
            result.Add(new ErLookup(from.GetString()!, to.GetString()!, type, overwrite));
        }

        return result;
    }

    private static void AddChoices(long siteId, JsonElement column, Dictionary<(string, long), ErRelation> found)
    {
        if (column.ValueKind != JsonValueKind.Object
            || !column.TryGetProperty("ColumnName", out var name)
            || name.ValueKind != JsonValueKind.String
            || !column.TryGetProperty("ChoicesText", out var choices)
            || choices.ValueKind != JsonValueKind.String)
        {
            return;
        }

        var text = choices.GetString() ?? string.Empty;
        var columnName = name.GetString()!;

        // ChoicesText が JSON 配列の形（[{"SiteId":…}]）の場合
        if (text.TrimStart().StartsWith('['))
        {
            try
            {
                using var json = JsonDocument.Parse(text);
                if (json.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var link in json.RootElement.EnumerateArray())
                    {
                        if (link.ValueKind == JsonValueKind.Object && link.TryGetProperty("SiteId", out _))
                        {
                            using var withColumn = JsonDocument.Parse(WithColumn(link, columnName));
                            AddLink(siteId, withColumn.RootElement, "ChoicesText", found);
                        }
                    }

                    return;
                }
            }
            catch (JsonException)
            {
                // JSON ではない（[[…]] の書き方）。行ごとに読む
            }
        }

        foreach (var line in text.Split('\n'))
        {
            var match = ChoiceLink().Match(line.Trim());
            if (match.Success
                && long.TryParse(match.Groups["id"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var targetId)
                && targetId > 0)
            {
                found.TryAdd((columnName, targetId), new ErRelation(siteId, columnName, targetId, "ChoicesText", []));
            }
        }
    }

    private static string WithColumn(JsonElement link, string columnName)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("ColumnName", columnName);
            foreach (var property in link.EnumerateObject().Where(p => p.Name != "ColumnName"))
            {
                property.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    // [[7]]、[[7,NoAddButton]] のように、行全体が [[サイトID(,オプション)*]]
    [GeneratedRegex(@"^\[\[(?<id>\d+)(,[^\]]*)?\]\]$")]
    private static partial Regex ChoiceLink();
}
