using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 権限の中身（組織・グループ・ユーザー × 権限種別）。独自の権限を持つサイトのカードに「権限 N」のピルを重ねる。
/// 承継しているサイトは、詳細欄で承継元の中身を参照できる。
/// </summary>
public sealed class PermissionsLayer : ILayer
{
    public const string LayerId = "permissions";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "権限の中身",
        "key",
        "独自の権限を持つサイトに、組織・グループ・ユーザーと権限種別の中身を重ねる",
        20,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await context.InheritancesAsync(cancellationToken).ConfigureAwait(false);
        var rows = await context.PermissionsAsync(cancellationToken).ConfigureAwait(false);
        var names = new PrincipalNames(
            await context.DeptsAsync(cancellationToken).ConfigureAwait(false),
            await context.GroupsAsync(cancellationToken).ConfigureAwait(false),
            await context.UsersAsync(cancellationToken).ConfigureAwait(false));
        var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
        var gone = await GoneSites.LoadAsync(context.Reader, GoneSites.LostIds(sites, inheritances), cancellationToken, users).ConfigureAwait(false);
        return Build(sites, inheritances, rows, names, gone);
    }

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteInheritance> inheritances,
        IReadOnlyList<PermissionRow> rows,
        PrincipalNames names,
        GoneSites? gone = null)
    {
        gone ??= GoneSites.None;
        var byId = sites.ToDictionary(s => s.SiteId);
        var holderOf = inheritances.ToDictionary(i => i.SiteId, i => i.InheritPermission);
        var rowsByHolder = rows.GroupBy(r => r.ReferenceId).ToDictionary(g => g.Key, g => g.OrderBy(PrincipalNames.Order).ThenBy(r => names.Describe(r).Name, StringComparer.Ordinal).ToList());
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();

        foreach (var site in sites)
        {
            var holder = holderOf.GetValueOrDefault(site.SiteId, site.SiteId);
            var own = holder == site.SiteId;
            var holderRows = rowsByHolder.GetValueOrDefault(holder) ?? [];
            if (own)
            {
                nodes[site.SiteId] = new NodeMark { Badge = new BadgeMark($"権限 {holderRows.Count}", "key") };
            }

            var title = own
                ? "権限の中身"
                : byId.TryGetValue(holder, out var holderSite) ? $"権限の中身（{holderSite.Title} から承継）" : $"権限の中身（承継元 ID {holder} が{gone.Status(holder)}）";
            var items = holderRows
                .Select(row =>
                {
                    var (kind, icon, name) = names.Describe(row);
                    return new DetailItem($"{kind}: {name}", PermissionBits.Describe(row.PermissionType), icon);
                })
                .ToList();
            var note = holderRows.Count == 0 ? "権限の行がない（誰にも権限が付いていない）" : null;
            details[site.SiteId] = [new DetailSection(title, items, note)];
        }

        return new LayerResult(LayerId, nodes, details, [], []);
    }
}
