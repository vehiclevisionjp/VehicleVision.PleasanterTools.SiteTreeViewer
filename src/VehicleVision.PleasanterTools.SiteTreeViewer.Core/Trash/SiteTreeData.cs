using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

/// <summary>
/// ツリーの API の本文（<c>GET /api/tree</c>）。<paramref name="Sites"/> はサイトの一覧、
/// <paramref name="Gone"/> は、親がツリーに無いサイト（親が <c>Sites</c> に無い）の親について、ゴミ箱にあるか・見つからないかと、取れる情報。
/// </summary>
public sealed record SiteTreeData(IReadOnlyList<SiteNode> Sites, IReadOnlyList<GoneSiteView> Gone)
{
    /// <summary>サイトを読み、見つからない親だけ、ゴミ箱にあるかを引く（親が全部見つかるなら、ゴミ箱は読まない）。</summary>
    public static async Task<SiteTreeData> LoadAsync(IPleasanterReader reader, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var sites = await reader.GetSitesAsync(cancellationToken).ConfigureAwait(false);
        var existing = sites.Select(s => s.SiteId).ToHashSet();
        var lost = sites.Select(s => s.ParentId).Where(id => id != 0 && !existing.Contains(id)).Distinct().Order().ToList();
        var gone = await GoneSites.LoadAsync(reader, lost, cancellationToken).ConfigureAwait(false);
        return new SiteTreeData(sites, [.. lost.Select(gone.View)]);
    }
}
