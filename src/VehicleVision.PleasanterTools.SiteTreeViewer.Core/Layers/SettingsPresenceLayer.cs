using System.Text.Json;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>サイトの設定の 1 区分（エディタ・一覧・通知など）の有無。<b>中身（通知先・トークン・本文・メッセージなど）は持たない</b>。</summary>
/// <param name="Key">区分の識別子。</param>
/// <param name="Count">件数（列の並びは項目数、それ以外は設定の件数）。</param>
/// <param name="Disabled">停止中（<c>Disabled</c>）の件数。停止の概念がない区分は 0。</param>
public sealed record SettingEntry(string Key, int Count, int Disabled);

/// <summary>1 サイトの設定から取り出した、設定の有無。<paramref name="Error"/> があれば、設定を読めなかった。</summary>
public sealed record SiteSettingsPresence(IReadOnlyList<SettingEntry> Entries, string? Error);

/// <summary>
/// エディタ・一覧・ビュー・通知・リマインダー・プロセス・ステータスコントロール・エクスポートの設定の有無。
/// サイトの設定（<c>Sites.SiteSettings</c>）に、既定と違う設定があるサイトへ、区分ごとの件数を重ねる。
/// 定義は <c>_documents/設定の有無.md</c>。中身は読まない・出さない。
/// </summary>
public sealed class SettingsPresenceLayer : ILayer
{
    public const string LayerId = "settings";

    private enum Kind
    {
        /// <summary>文字列の配列（列の並び）。要素の数が件数。</summary>
        Columns,

        /// <summary>タブごとの列の並びを持つ辞書。全タブの要素数の合計が件数。</summary>
        ColumnHash,

        /// <summary>設定の項目の配列。<c>Disabled</c> を数える。</summary>
        Items,
    }

    private sealed record Spec(string Key, string Label, string Short, string Icon, Kind Kind);

    private static readonly Spec[] Specs =
    [
        new("EditorColumnHash", "エディタの項目", "エディタ", "edit_note", Kind.ColumnHash),
        new("Tabs", "エディタのタブ", "タブ", "tab", Kind.Items),
        new("Sections", "エディタのセクション", "セクション", "view_agenda", Kind.Items),
        new("GridColumns", "一覧の項目", "一覧", "view_list", Kind.Columns),
        new("FilterColumns", "絞り込みの項目", "絞り込み", "filter_alt", Kind.Columns),
        new("TitleColumns", "タイトルの項目", "タイトル", "title", Kind.Columns),
        new("Views", "ビュー", "ビュー", "visibility", Kind.Items),
        new("Notifications", "通知", "通知", "notifications", Kind.Items),
        new("Reminders", "リマインダー", "リマインダー", "alarm", Kind.Items),
        new("Processes", "プロセス", "プロセス", "account_tree", Kind.Items),
        new("StatusControls", "ステータスコントロール", "ステータス", "toggle_on", Kind.Items),
        new("Exports", "エクスポート", "エクスポート", "file_download", Kind.Items),
    ];

    private const int SubLabelLimit = 4;

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "設定の有無",
        "tune",
        "エディタ・一覧・ビュー・通知・リマインダー・プロセス・ステータスコントロール・エクスポートの設定があるサイトに印を付ける（中身は読まない・出さない）",
        95,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await context.SettingsPresenceCandidatesAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, candidates);
    }

    /// <summary>設定の JSON から、区分ごとの有無を取り出す。壊れた JSON は、例外にせず <see cref="SiteSettingsPresence.Error"/> で返す。</summary>
    public static SiteSettingsPresence Parse(string? siteSettings)
    {
        if (string.IsNullOrWhiteSpace(siteSettings))
        {
            return new SiteSettingsPresence([], null);
        }

        try
        {
            using var document = JsonDocument.Parse(siteSettings);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new SiteSettingsPresence([], "設定が JSON のオブジェクトではない");
            }

            var entries = new List<SettingEntry>();
            foreach (var spec in Specs)
            {
                if (!root.TryGetProperty(spec.Key, out var value))
                {
                    continue;
                }

                var entry = Read(spec, value);
                if (entry.Count > 0)
                {
                    entries.Add(entry);
                }
            }

            return new SiteSettingsPresence(entries, null);
        }
        catch (JsonException ex)
        {
            return new SiteSettingsPresence([], $"JSON を解釈できない（{ex.GetType().Name}）");
        }
    }

    private static SettingEntry Read(Spec spec, JsonElement value)
    {
        switch (spec.Kind)
        {
            case Kind.Columns:
                return new SettingEntry(spec.Key, value.ValueKind == JsonValueKind.Array ? value.GetArrayLength() : 0, 0);
            case Kind.ColumnHash:
                var total = 0;
                if (value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var tab in value.EnumerateObject())
                    {
                        total += tab.Value.ValueKind == JsonValueKind.Array ? tab.Value.GetArrayLength() : 0;
                    }
                }

                return new SettingEntry(spec.Key, total, 0);
            default:
                var count = 0;
                var disabled = 0;
                if (value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        count++;
                        if (item.TryGetProperty("Disabled", out var flag) && flag.ValueKind == JsonValueKind.True)
                        {
                            disabled++;
                        }
                    }
                }

                return new SettingEntry(spec.Key, count, disabled);
        }
    }

    private static Spec SpecOf(string key) => Specs.First(s => s.Key == key);

    internal static LayerResult Build(IReadOnlyList<SiteNode> sites, IReadOnlyList<SiteSettingsRaw> candidates)
    {
        var inTree = sites.Select(s => s.SiteId).ToHashSet();
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var unreadable = 0;

        foreach (var candidate in candidates.Where(c => inTree.Contains(c.SiteId)))
        {
            var parsed = Parse(candidate.SiteSettings);
            if (parsed.Error is not null)
            {
                unreadable++;
                nodes[candidate.SiteId] = new NodeMark { SubLabel = "設定を読めない", Badge = new BadgeMark("不明", "error") };
                details[candidate.SiteId] = [new DetailSection("設定の有無", [new DetailItem("設定を読めない", parsed.Error, "error")])];
                continue;
            }

            if (parsed.Entries.Count == 0)
            {
                continue;
            }

            var shorts = parsed.Entries.Select(e => SpecOf(e.Key).Short).ToList();
            var sub = string.Join("・", shorts.Take(SubLabelLimit)) + (shorts.Count > SubLabelLimit ? $" ほか {shorts.Count - SubLabelLimit}" : string.Empty);
            nodes[candidate.SiteId] = new NodeMark
            {
                SubLabel = "設定: " + sub,
                Badge = new BadgeMark($"設定 {parsed.Entries.Count}", "tune"),
            };
            details[candidate.SiteId] =
            [
                new DetailSection(
                    $"設定の有無（{parsed.Entries.Count} 区分）",
                    parsed.Entries.Select(e => ToItem(e)).ToList(),
                    "既定と違う設定がある区分だけを出す。中身（通知先・トークン・本文・メッセージなど）は読まない・出さない"),
            ];
        }

        var notes = new List<string>();
        if (nodes.Count == 0)
        {
            notes.Add("エディタ・一覧・通知などの設定があるサイトは見つからない");
        }

        if (unreadable > 0)
        {
            notes.Add($"設定を読めないサイトが {unreadable} 件ある");
        }

        notes.Add("Pleasanter は既定と同じ設定を保存しないので、保存されている設定は、変更されたものを表す。サイトごとの設定で、承継の対象ではない");
        notes.Add("スクリプト・項目の権限は別のレイヤーが示す。ゴミ箱のサイトは対象外");
        return new LayerResult(LayerId, nodes, details, [], notes);
    }

    private static DetailItem ToItem(SettingEntry entry)
    {
        var spec = SpecOf(entry.Key);
        var unit = spec.Kind == Kind.Items ? "件" : "項目";
        var value = $"{entry.Count} {unit}";
        if (entry.Disabled > 0)
        {
            value += entry.Disabled == entry.Count ? "（すべて停止中）" : $"（停止中 {entry.Disabled}）";
        }

        return new DetailItem(spec.Label, value, entry.Disabled > 0 && entry.Disabled == entry.Count ? "block" : spec.Icon);
    }
}
