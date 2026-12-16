using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Inspection;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 点検。点検ビューの所見があるサイトに、ツリー上で、警告のアイコン（角の丸印）と、項目の短い名前（サブ行）を重ねる。
/// 判定は <see cref="SiteInspector"/>（点検ビューと同じ）。
/// </summary>
public sealed class InspectionLayer : ILayer
{
    public const string LayerId = "inspection";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "点検",
        "fact_check",
        "権限の異常とリンク切れのあるサイトに、警告の印を付ける（一覧は「点検」ビュー）",
        30,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        // 読み取りは要求ごと（複数テナントでは、要求したテナントだけを読むもの）を、コンテキストから受け取る。レイヤーは読み取りを持たない
        ArgumentNullException.ThrowIfNull(context);
        var report = await SiteInspector.InspectAsync(context.Reader, cancellationToken).ConfigureAwait(false);
        return Build(report);
    }

    internal static LayerResult Build(InspectionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var perSite = report.Items
            .SelectMany(item => item.Findings.Select(f => (Item: item, Finding: f)))
            .GroupBy(x => x.Finding.SiteId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        foreach (var (siteId, entries) in perSite)
        {
            var shorts = entries.Select(e => e.Item.ShortName).Distinct().ToList();
            var label = $"点検: {string.Join("・", shorts)}";
            nodes[siteId] = new NodeMark
            {
                SubLabel = label,
                Corner = new CornerMark("warn", "warning", label),
            };
            details[siteId] =
            [
                new DetailSection(
                    $"点検（{entries.Count} 件）",
                    entries.Select(e => new DetailItem(e.Item.Name, e.Finding.Detail, e.Item.Icon, e.Finding.RelatedSiteId)).ToList()),
            ];
        }

        var notes = perSite.Count == 0 ? new[] { "点検で見つかった問題はない" } : [];
        return new LayerResult(LayerId, nodes, details, [], notes);
    }
}
