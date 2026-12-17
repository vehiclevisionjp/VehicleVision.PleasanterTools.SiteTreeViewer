using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// レコード単位の権限の有無（Issue #52）。<c>Permissions.ReferenceId</c> がレコード（<c>Items</c> の <c>Sites</c> 以外）を指す行を持つレコードがあるサイトに、
/// 件数の印を重ねる。サイトの権限（<c>ReferenceId</c> がサイトを指す行）は数えない。定義は <c>_documents/レコード単位の権限.md</c>。
/// </summary>
public sealed class RecordPermissionLayer : ILayer
{
    public const string LayerId = "recordperm";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "レコードの権限",
        "lock_person",
        "レコード単位の権限（レコードごとの権限の行）があるサイトに、権限を持つレコードの数の印を付ける",
        75,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var reader = context.Reader as IRecordPermissionReader
            ?? throw new InvalidOperationException("The reader cannot read the record permissions.");
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var live = await reader.GetRecordPermissionSummariesAsync(cancellationToken).ConfigureAwait(false);
        var trashed = await reader.GetTrashedRecordPermissionSummariesAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, live, trashed);
    }

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<RecordPermissionSummary> live,
        IReadOnlyList<RecordPermissionSummary> trashed)
    {
        var liveBySite = live.Where(s => s.PermissionCount > 0).ToDictionary(s => s.SiteId);
        var trashedBySite = trashed.Where(s => s.PermissionCount > 0).ToDictionary(s => s.SiteId);

        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        foreach (var site in sites)
        {
            var hasLive = liveBySite.TryGetValue(site.SiteId, out var l);
            var hasTrashed = trashedBySite.TryGetValue(site.SiteId, out var t);
            if (!hasLive && !hasTrashed)
            {
                continue;
            }

            var items = new List<DetailItem>();
            if (hasLive)
            {
                items.Add(new DetailItem("レコードの権限", $"{l!.RecordCount} 件のレコードに、権限の行が {l.PermissionCount} 行", "lock_person"));
                if (l.AllUsersCount > 0)
                {
                    items.Add(new DetailItem("全ユーザーへの付与", $"権限の行のうち {l.AllUsersCount} 行が全ユーザー宛て", "public"));
                }
            }

            if (hasTrashed)
            {
                items.Add(new DetailItem(
                    "ゴミ箱のレコード",
                    $"{t!.RecordCount} 件のゴミ箱のレコードに、権限の行が {t.PermissionCount} 行残っている（戻すと有効になる）",
                    "delete"));
            }

            nodes[site.SiteId] = hasLive
                ? new NodeMark
                {
                    SubLabel = $"レコードの権限: {l!.RecordCount} 件",
                    Badge = new BadgeMark($"{l.RecordCount} 件", "lock_person"),
                }
                : new NodeMark
                {
                    SubLabel = $"ゴミ箱のレコードの権限: {t!.RecordCount} 件",
                    Badge = new BadgeMark($"ゴミ箱 {t.RecordCount}", "delete"),
                };
            details[site.SiteId] =
            [
                new DetailSection(
                    "レコード単位の権限",
                    items,
                    "レコードの権限は、サイトの権限とは別の行です。承継（サイトの権限の承継）の対象ではありません。誰のどのレコードかは、このツールでは読みません。"),
            ];
        }

        var notes = new List<string>();
        if (nodes.Count == 0)
        {
            notes.Add("レコード単位の権限は見つかりません");
        }

        return new LayerResult(LayerId, nodes, details, [], notes);
    }
}
