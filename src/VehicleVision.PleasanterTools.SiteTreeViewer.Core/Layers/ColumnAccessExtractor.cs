using System.Globalization;
using System.Text.Json;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>項目（列）の権限の 1 件。<paramref name="Kind"/> は <c>Read</c>・<c>Create</c>・<c>Update</c>。</summary>
public sealed record ColumnAccessRule(
    string Kind,
    string ColumnName,
    string? Label,
    IReadOnlyList<int> Depts,
    IReadOnlyList<int> Groups,
    IReadOnlyList<int> Users,
    IReadOnlyList<string> RecordUsers,
    long Type)
{
    /// <summary>組織・グループ・ユーザー・レコードのユーザー列・権限の種別のどれも無い（既定の制限を外している形）。</summary>
    public bool IsOpen => Depts.Count == 0 && Groups.Count == 0 && Users.Count == 0 && RecordUsers.Count == 0 && Type == 0;
}

/// <summary>
/// <c>Sites.SiteSettings</c>（JSON）から、項目（列）の権限（<c>Create・Read・UpdateColumnAccessControls</c>）を取り出す。
/// Pleasanter は、既定と同じ設定を保存しない（<c>ColumnAccessControl.IsDefault</c>）ので、配列にあることが「既定と違う設定がある」ことを意味する。
/// 壊れた JSON は、例外にせず結果で返す。定義は <c>_documents/項目の権限のレイヤー.md</c>。
/// </summary>
public static class ColumnAccessExtractor
{
    public sealed record Extracted(IReadOnlyList<ColumnAccessRule> Rules, string? Error);

    private static readonly (string Property, string Kind)[] Kinds =
    [
        ("ReadColumnAccessControls", "Read"),
        ("CreateColumnAccessControls", "Create"),
        ("UpdateColumnAccessControls", "Update"),
    ];

    private static readonly (string Name, long Bit)[] TypeNames =
    [
        ("Read", 1), ("Create", 2), ("Update", 4), ("Delete", 8), ("SendMail", 16), ("Export", 32),
        ("Import", 64), ("ManageSite", 128), ("ManagePermission", 256), ("ManageTenant", 1073741824), ("ManageService", 2147483648),
    ];

    public static Extracted Extract(string? siteSettings)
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

            var labels = Labels(root);
            var rules = new List<ColumnAccessRule>();
            foreach (var (property, kind) in Kinds)
            {
                if (!root.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGetProperty("ColumnName", out var name)
                        || name.ValueKind != JsonValueKind.String
                        || string.IsNullOrEmpty(name.GetString()))
                    {
                        continue;
                    }

                    var columnName = name.GetString()!;
                    rules.Add(new ColumnAccessRule(
                        kind,
                        columnName,
                        labels.GetValueOrDefault(columnName),
                        Ints(item, "Depts"),
                        Ints(item, "Groups"),
                        Ints(item, "Users"),
                        Strings(item, "RecordUsers"),
                        TypeOf(item)));
                }
            }

            return new Extracted(rules, null);
        }
    }

    private static Dictionary<string, string> Labels(JsonElement root)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("Columns", out var columns) && columns.ValueKind == JsonValueKind.Array)
        {
            foreach (var column in columns.EnumerateArray())
            {
                if (column.ValueKind == JsonValueKind.Object
                    && column.TryGetProperty("ColumnName", out var name) && name.ValueKind == JsonValueKind.String
                    && column.TryGetProperty("LabelText", out var label) && label.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(label.GetString()))
                {
                    labels.TryAdd(name.GetString()!, label.GetString()!);
                }
            }
        }

        return labels;
    }

    private static List<int> Ints(JsonElement item, string property)
    {
        var result = new List<int>();
        if (item.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in list.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
                {
                    result.Add(number);
                }
            }
        }

        return result;
    }

    private static List<string> Strings(JsonElement item, string property)
    {
        var result = new List<string>();
        if (item.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in list.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(value.GetString()))
                {
                    result.Add(value.GetString()!);
                }
            }
        }

        return result;
    }

    /// <summary>権限の種別は、数値（既定の保存）でも、名前（<c>Read, Update</c> の形）でも読む。読めない値は 0（種別の指定なし）。</summary>
    private static long TypeOf(JsonElement item)
    {
        if (!item.TryGetProperty("Type", out var type))
        {
            return 0;
        }

        if (type.ValueKind == JsonValueKind.Number && type.TryGetInt64(out var number))
        {
            return number;
        }

        if (type.ValueKind != JsonValueKind.String)
        {
            return 0;
        }

        var text = type.GetString() ?? string.Empty;
        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        long bits = 0;
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var (name, bit) in TypeNames)
            {
                if (string.Equals(name, part, StringComparison.Ordinal))
                {
                    bits |= bit;
                }
            }
        }

        return bits;
    }
}
