using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;

/// <summary>リンクを取り出し、リンク切れ（リンク先が存在しない・削除済み）を点検する。</summary>
public static class LinkInspector
{
    public static async Task<LinkReport> InspectAsync(IPleasanterReader reader, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var sites = await reader.GetSitesAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await reader.GetLinkCandidatesAsync(cancellationToken).ConfigureAwait(false);
        var existing = sites.ToDictionary(s => s.SiteId);

        var relations = new List<ErRelation>();
        var unreadable = new List<UnreadableSettings>();
        foreach (var candidate in candidates)
        {
            var extracted = LinkExtractor.Extract(candidate.SiteId, candidate.SiteSettings);
            if (extracted.Error is not null)
            {
                unreadable.Add(new UnreadableSettings(candidate.SiteId, candidate.Title, extracted.Error));
            }

            relations.AddRange(extracted.Relations);
        }

        var missing = relations.Select(r => r.TargetSiteId).Where(id => !existing.ContainsKey(id)).Distinct().ToList();
        var deleted = await reader.GetDeletedSiteIdsAsync(missing, cancellationToken).ConfigureAwait(false);
        return Build(sites, candidates, relations, unreadable, deleted);
    }

    internal static LinkReport Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteSettingsRaw> candidates,
        IReadOnlyList<ErRelation> relations,
        IReadOnlyList<UnreadableSettings> unreadable,
        IReadOnlySet<long> deletedSiteIds)
    {
        var byId = sites.ToDictionary(s => s.SiteId);
        var titles = candidates.ToDictionary(c => c.SiteId, c => c.Title);
        var broken = relations
            .Where(r => !byId.ContainsKey(r.TargetSiteId))
            .Select(r => new BrokenLink(
                r.SourceSiteId,
                titles.GetValueOrDefault(r.SourceSiteId, string.Empty),
                r.ColumnName,
                r.TargetSiteId,
                deletedSiteIds.Contains(r.TargetSiteId) ? "Deleted" : "Missing"))
            .OrderBy(b => b.SourceSiteId)
            .ThenBy(b => b.ColumnName, StringComparer.Ordinal)
            .ToList();

        // ER に描くサイト: リンクの出元か先になっている、存在するテーブルサイト
        var ids = relations.SelectMany(r => new[] { r.SourceSiteId, r.TargetSiteId }).Where(byId.ContainsKey).ToHashSet();
        var entities = ids
            .Select(id => byId[id])
            .Where(s => s.ReferenceType is "Issues" or "Results")
            .OrderBy(s => s.SiteId)
            .Select(s => new ErEntity(s.SiteId, s.Title, s.ReferenceType))
            .ToList();
        return new LinkReport(entities, relations, broken, unreadable);
    }
}
