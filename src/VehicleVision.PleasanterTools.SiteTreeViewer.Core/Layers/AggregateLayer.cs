using System.Text.Json;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>集計 1 件が、実際に働くか。</summary>
public enum AggregateState
{
    /// <summary>働く。</summary>
    Active,

    /// <summary>元サイトの <c>Links</c> に、集計先・リンク列の組が無く、同期されない。</summary>
    NoLink,

    /// <summary>集計先がゴミ箱にある。</summary>
    DestinationTrash,

    /// <summary>集計先が見つからない。</summary>
    DestinationMissing,
}

/// <summary>集計 1 件（元サイトの <c>Summaries</c>）。<paramref name="DestinationSiteId"/> は集計先。</summary>
public sealed record SummaryEntry(
    int Id,
    long DestinationSiteId,
    string DestinationColumn,
    string LinkColumn,
    string Type,
    string SourceColumn,
    AggregateState State);

/// <summary>1 サイトの設定から取り出した集計。<paramref name="Error"/> があれば、設定を読めなかった。</summary>
public sealed record SiteSummaries(IReadOnlyList<SummaryEntry> Summaries, string? Error);

/// <summary>
/// 集計・コピーの関係。集計は、元サイトの設定（<c>Sites.SiteSettings</c>）の <c>Summaries</c>（<c>SiteId</c> が集計先）から、
/// コピーは、<c>Links</c> のルックアップ（<c>Lookups</c>。リンク先の列の値を自分の列へ入れる）から読む。
/// 定義は <c>_documents/集計とコピーの関係.md</c>。
/// </summary>
public sealed class AggregateLayer : ILayer
{
    public const string LayerId = "aggregate";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "集計・コピー",
        "functions",
        "集計（集計先へ値を書く）・コピー（ルックアップ）でつながるサイトに、向きと件数の印を付ける。働かない集計・見つからない相手は警告",
        140,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await context.AggregateCandidatesAsync(cancellationToken).ConfigureAwait(false);
        var inTree = sites.Select(s => s.SiteId).ToHashSet();
        var missing = candidates
            .Where(c => inTree.Contains(c.SiteId))
            .SelectMany(c => TargetIds(c.SiteSettings))
            .Where(id => !inTree.Contains(id))
            .Distinct()
            .ToList();
        var gone = missing.Count == 0
            ? GoneSites.None
            : await GoneSites.LoadAsync(context.Reader, missing, cancellationToken).ConfigureAwait(false);
        return Build(sites, candidates, gone);
    }

    private static IEnumerable<long> TargetIds(string? siteSettings)
    {
        var parsed = Parse(siteSettings);
        return parsed.Summaries.Select(s => s.DestinationSiteId)
            .Concat(LinkExtractor.Extract(0, siteSettings).Relations.Where(r => r.LookupCount > 0).Select(r => r.TargetSiteId));
    }

    /// <summary>設定の JSON から、集計を取り出す。壊れた JSON は、例外にせず <see cref="SiteSummaries.Error"/> で返す。状態は集計先・ゴミ箱を見る前の暫定（<c>Active</c> か <c>NoLink</c>）。</summary>
    public static SiteSummaries Parse(string? siteSettings)
    {
        if (string.IsNullOrWhiteSpace(siteSettings))
        {
            return new SiteSummaries([], null);
        }

        try
        {
            using var document = JsonDocument.Parse(siteSettings);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new SiteSummaries([], "設定が JSON のオブジェクトではない");
            }

            var linked = LinkExtractor.Extract(0, siteSettings).Relations.Select(r => (r.ColumnName, r.TargetSiteId)).ToHashSet();
            var list = new List<SummaryEntry>();
            if (root.TryGetProperty("Summaries", out var array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGetProperty("SiteId", out var dest)
                        || dest.ValueKind != JsonValueKind.Number
                        || !dest.TryGetInt64(out var destId)
                        || destId <= 0)
                    {
                        continue;
                    }

                    var id = item.TryGetProperty("Id", out var idValue) && idValue.ValueKind == JsonValueKind.Number && idValue.TryGetInt32(out var parsed) ? parsed : 0;
                    var linkColumn = Text(item, "LinkColumn");
                    var state = linked.Contains((linkColumn, destId)) ? AggregateState.Active : AggregateState.NoLink;
                    list.Add(new SummaryEntry(id, destId, Text(item, "DestinationColumn"), linkColumn, Text(item, "Type"), Text(item, "SourceColumn"), state));
                }
            }

            return new SiteSummaries(list, null);
        }
        catch (JsonException ex)
        {
            return new SiteSummaries([], $"JSON を解釈できない（{ex.GetType().Name}）");
        }
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static string TypeText(string type) => type switch
    {
        "Count" => "件数",
        "Total" => "合計",
        "Average" => "平均",
        "Min" => "最小",
        "Max" => "最大",
        _ => type.Length > 0 ? type : "（種別なし）",
    };

    private static string StateText(AggregateState state) => state switch
    {
        AggregateState.Active => "働く",
        AggregateState.NoLink => "働かない（元サイトのリンクに、集計先とリンク列の組がない）",
        AggregateState.DestinationTrash => "集計先がゴミ箱にある",
        _ => "集計先が見つからない",
    };

    internal static LayerResult Build(IReadOnlyList<SiteNode> sites, IReadOnlyList<SiteSettingsRaw> candidates, GoneSites gone)
    {
        ArgumentNullException.ThrowIfNull(gone);
        var titles = sites.ToDictionary(s => s.SiteId, s => s.Title);
        var outSummaries = new Dictionary<long, List<SummaryEntry>>();
        var inSummaries = new Dictionary<long, List<(long Source, SummaryEntry Entry)>>();
        var outCopies = new Dictionary<long, List<ErRelation>>();
        var inCopies = new Dictionary<long, List<ErRelation>>();
        var unreadable = new Dictionary<long, string>();
        var broken = new HashSet<long>();

        foreach (var candidate in candidates.Where(c => titles.ContainsKey(c.SiteId)))
        {
            var summaries = Parse(candidate.SiteSettings);
            var extracted = LinkExtractor.Extract(candidate.SiteId, candidate.SiteSettings);
            if (summaries.Error is not null || extracted.Error is not null)
            {
                unreadable[candidate.SiteId] = summaries.Error ?? extracted.Error!;
                continue;
            }

            foreach (var raw in summaries.Summaries)
            {
                var entry = raw.State == AggregateState.Active && !titles.ContainsKey(raw.DestinationSiteId)
                    ? raw with { State = gone.InTrash(raw.DestinationSiteId) ? AggregateState.DestinationTrash : AggregateState.DestinationMissing }
                    : raw;
                Add(outSummaries, candidate.SiteId, entry);
                if (titles.ContainsKey(entry.DestinationSiteId))
                {
                    if (!inSummaries.TryGetValue(entry.DestinationSiteId, out var list))
                    {
                        inSummaries[entry.DestinationSiteId] = list = [];
                    }

                    list.Add((candidate.SiteId, entry));
                }

                if (entry.State != AggregateState.Active)
                {
                    broken.Add(candidate.SiteId);
                }
            }

            foreach (var relation in extracted.Relations.Where(r => r.LookupCount > 0))
            {
                Add(outCopies, candidate.SiteId, relation);
                if (titles.ContainsKey(relation.TargetSiteId))
                {
                    Add(inCopies, relation.TargetSiteId, relation);
                }
                else
                {
                    broken.Add(candidate.SiteId);
                }
            }
        }

        var ids = outSummaries.Keys.Concat(inSummaries.Keys).Concat(outCopies.Keys).Concat(inCopies.Keys).Concat(unreadable.Keys).Distinct().Order().ToList();
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        foreach (var id in ids)
        {
            if (unreadable.TryGetValue(id, out var error))
            {
                nodes[id] = new NodeMark { SubLabel = "設定を読めない", Badge = new BadgeMark("不明", "error") };
                details[id] = [new DetailSection("集計・コピー", [new DetailItem("設定を読めない", error, "error")])];
                continue;
            }

            var sumOut = outSummaries.GetValueOrDefault(id) ?? [];
            var sumIn = inSummaries.GetValueOrDefault(id) ?? [];
            var copyOut = outCopies.GetValueOrDefault(id) ?? [];
            var copyIn = inCopies.GetValueOrDefault(id) ?? [];
            var parts = new List<string>();
            AddPart(parts, "集計先", sumOut.Count);
            AddPart(parts, "集計元", sumIn.Count);
            AddPart(parts, "コピー元", copyOut.Count);
            AddPart(parts, "コピー先", copyIn.Count);
            nodes[id] = new NodeMark
            {
                SubLabel = string.Join("・", parts),
                Badge = new BadgeMark($"関係 {sumOut.Count + sumIn.Count + copyOut.Count + copyIn.Count}", "functions"),
                Corner = broken.Contains(id) ? new CornerMark("warn", "warning", "働かない集計、または見つからない相手がある") : null,
            };

            var sections = new List<DetailSection>();
            if (sumOut.Count > 0)
            {
                sections.Add(new DetailSection(
                    "集計（このサイトの記録を、集計先へ書く）",
                    sumOut.Select(e => new DetailItem(
                        $"→ {Name(e.DestinationSiteId, titles, gone)}",
                        $"{TypeText(e.Type)}{(e.SourceColumn.Length > 0 ? $" {e.SourceColumn}" : string.Empty)} → {e.DestinationColumn}・リンク列 {e.LinkColumn}・{StateText(e.State)}",
                        e.State == AggregateState.Active ? "functions" : "warning",
                        titles.ContainsKey(e.DestinationSiteId) ? e.DestinationSiteId : null)).ToList()));
            }

            if (sumIn.Count > 0)
            {
                sections.Add(new DetailSection(
                    "集計（ほかのサイトが、このサイトへ書く）",
                    sumIn.Select(x => new DetailItem(
                        $"← {Name(x.Source, titles, gone)}",
                        $"{TypeText(x.Entry.Type)}{(x.Entry.SourceColumn.Length > 0 ? $" {x.Entry.SourceColumn}" : string.Empty)} → {x.Entry.DestinationColumn}・{StateText(x.Entry.State)}",
                        x.Entry.State == AggregateState.Active ? "functions" : "warning",
                        x.Source)).ToList()));
            }

            if (copyOut.Count > 0)
            {
                sections.Add(new DetailSection(
                    "コピー（リンク先から、このサイトの列へ）",
                    copyOut.SelectMany(r => r.Lookups.Select(l => new DetailItem(
                        $"{l.To} ← {Name(r.TargetSiteId, titles, gone)}.{l.From}",
                        $"リンク列 {r.ColumnName}・{(l.Type == "DisplayName" ? "表示名" : "値")}{(l.Overwrite ? string.Empty : "・入力済みは上書きしない")}",
                        titles.ContainsKey(r.TargetSiteId) ? "manage_search" : "warning",
                        titles.ContainsKey(r.TargetSiteId) ? r.TargetSiteId : null))).ToList()));
            }

            if (copyIn.Count > 0)
            {
                sections.Add(new DetailSection(
                    "コピー（ほかのサイトが、このサイトの値を写す）",
                    copyIn.SelectMany(r => r.Lookups.Select(l => new DetailItem(
                        $"{Name(r.SourceSiteId, titles, gone)}.{l.To} ← {l.From}",
                        $"リンク列 {r.ColumnName}・{(l.Type == "DisplayName" ? "表示名" : "値")}{(l.Overwrite ? string.Empty : "・入力済みは上書きしない")}",
                        "manage_search",
                        r.SourceSiteId))).ToList()));
            }

            details[id] = sections;
        }

        var notes = new List<string>();
        if (nodes.Count == 0)
        {
            notes.Add("集計・コピー（ルックアップ）は見つからない");
        }

        if (unreadable.Count > 0)
        {
            notes.Add($"設定を読めないサイトが {unreadable.Count} 件ある");
        }

        notes.Add("サイトの設定の分だけを見る。コピーは、リンクのルックアップ（Lookups）だけで、サイトの複製・記録のコピー（手動の操作）は、DB に残らないので見ない。ゴミ箱のサイトは対象外（相手がゴミ箱にあるときは、警告）");
        return new LayerResult(LayerId, nodes, details, [], notes);
    }

    private static void Add<T>(Dictionary<long, List<T>> map, long key, T value)
    {
        if (!map.TryGetValue(key, out var list))
        {
            map[key] = list = [];
        }

        list.Add(value);
    }

    private static void AddPart(List<string> parts, string label, int count)
    {
        if (count > 0)
        {
            parts.Add($"{label} {count}");
        }
    }

    private static string Name(long siteId, IReadOnlyDictionary<long, string> titles, GoneSites gone)
    {
        if (titles.TryGetValue(siteId, out var title))
        {
            return $"{title}（#{siteId}）";
        }

        return $"{gone.TitleOf(siteId)}（#{siteId}・{gone.Short(siteId)}）";
    }
}
