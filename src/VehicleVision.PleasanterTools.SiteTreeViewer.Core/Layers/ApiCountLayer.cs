using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// API 呼び出し数。サイトの <c>ApiCount</c>（1 日の呼び出し数）と <c>ApiCountDate</c>（その集計日）が 1 以上のサイトに印を付ける。
/// 定義は <c>_documents/API呼び出し数.md</c>。
/// </summary>
public sealed class ApiCountLayer : ILayer
{
    public const string LayerId = "apicount";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "API 呼び出し数",
        "api",
        "API の呼び出し数（ApiCount）が 1 以上のサイトに、数と集計日の印を付ける",
        95,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var counts = await context.SiteApiCountsAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, counts);
    }

    /// <summary>集計日が 1900 年以前（Pleasanter の既定値）なら、日付なしとして扱う。</summary>
    internal static string? DateText(DateTime? date) =>
        date is { } d && d.Year > 1900 ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    internal static LayerResult Build(IReadOnlyList<SiteNode> sites, IReadOnlyList<SiteApiCount> counts)
    {
        var inTree = sites.Select(s => s.SiteId).ToHashSet();
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();

        foreach (var count in counts.Where(c => c.ApiCount > 0 && inTree.Contains(c.SiteId)))
        {
            var date = DateText(count.ApiCountDate);
            nodes[count.SiteId] = new NodeMark
            {
                SubLabel = date is null ? $"API {count.ApiCount}" : $"API {count.ApiCount}（{date}）",
                Badge = new BadgeMark($"API {count.ApiCount}", "api"),
            };
            details[count.SiteId] =
            [
                new DetailSection(
                    "API 呼び出し数",
                    [
                        new DetailItem("呼び出し数", count.ApiCount.ToString(CultureInfo.InvariantCulture), "api"),
                        new DetailItem("集計日", date ?? "（不明）", "event"),
                    ]),
            ];
        }

        var notes = new List<string>();
        if (nodes.Count == 0)
        {
            notes.Add("API の呼び出し数が 1 以上のサイトは見つからない");
        }

        notes.Add("数は 1 日ごとの値で、次の API 呼び出しのときに、日付が変わっていれば 0 から数え直す。集計日が古い数は、その日の値で、今日の値ではない");
        notes.Add("1 サイトあたりの上限（ApiLimitPerSite・Api.json の LimitPerSite）が 0（無制限）のときは、数えないので、印は付かない。ゴミ箱のサイトは対象外");
        return new LayerResult(LayerId, nodes, details, [], notes);
    }
}
