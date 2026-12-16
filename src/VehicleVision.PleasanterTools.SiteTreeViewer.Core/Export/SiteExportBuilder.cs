using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Export;

/// <summary>
/// サイトごとの承継元と、実効の権限の中身を、書き出し用の構造にする（純粋な組み立て。DB は読まない）。
/// 承継の判定は <see cref="InheritanceLayer"/> と同じ。承継は連鎖せず、各サイトは権限の持ち主を直接指す。
/// </summary>
public static class SiteExportBuilder
{
    /// <summary>読み取り専用の読み取り（SELECT だけ）から、書き出しの一覧を作る。</summary>
    public static async Task<SiteExport> LoadAsync(IPleasanterReader reader, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var context = new LayerContext(reader);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await context.InheritancesAsync(cancellationToken).ConfigureAwait(false);
        var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
        // 親・承継元が見つからないとき、ゴミ箱にあるか（タイトルも取る）を区別する
        var gone = await GoneSites.LoadAsync(reader, GoneSites.LostIds(sites, inheritances), cancellationToken, users).ConfigureAwait(false);
        return Build(
            sites,
            inheritances,
            await context.PermissionsAsync(cancellationToken).ConfigureAwait(false),
            await context.DeptsAsync(cancellationToken).ConfigureAwait(false),
            await context.GroupsAsync(cancellationToken).ConfigureAwait(false),
            users,
            gone);
    }

    /// <summary>サイトを、ツリーの順（親の次に子、同じ親の中は ID 順）に並べて返す。親をたどると輪になるサイトは、末尾に ID 順で付ける。</summary>
    public static SiteExport Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteInheritance> inheritances,
        IReadOnlyList<PermissionRow> rows,
        IReadOnlyList<DeptInfo> depts,
        IReadOnlyList<GroupInfo> groups,
        IReadOnlyList<UserInfo> users,
        GoneSites? gone = null)
    {
        ArgumentNullException.ThrowIfNull(sites);
        gone ??= GoneSites.None;
        ArgumentNullException.ThrowIfNull(inheritances);
        ArgumentNullException.ThrowIfNull(rows);
        var names = new PrincipalNames(depts, groups, users);
        var byId = sites.ToDictionary(s => s.SiteId);
        var holderOf = inheritances.ToDictionary(i => i.SiteId, i => i.InheritPermission);
        long Holder(long id) => holderOf.GetValueOrDefault(id, id);
        var permissionsByHolder = rows
            .GroupBy(r => r.ReferenceId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ExportPermission>)g
                    .OrderBy(PrincipalNames.Order)
                    .ThenBy(r => names.Describe(r).Name, StringComparer.Ordinal)
                    .Select(r => ToExport(r, names))
                    .ToList());

        var result = new List<ExportSite>(sites.Count);
        foreach (var site in OrderForTree(sites, byId))
        {
            var holder = Holder(site.SiteId);
            var own = holder == site.SiteId;
            var holderSite = byId.GetValueOrDefault(holder);
            var parent = byId.GetValueOrDefault(site.ParentId);
            var path = PathOf(site, byId);
            var state = own ? "own" : holderSite is null ? (gone.InTrash(holder) ? "trash" : "missing") : "inherited";
            result.Add(new ExportSite(
                site.SiteId,
                site.ParentId,
                parent?.Title ?? gone.TitleOf(site.ParentId),
                site.Title,
                site.ReferenceType,
                path,
                path.Count - 1,
                state,
                holder,
                holderSite?.Title ?? (own ? null : gone.TitleOf(holder)),
                RelationOf(site, own, holderSite, parent, parent is null ? null : Holder(parent.SiteId), holder, gone),
                permissionsByHolder.GetValueOrDefault(holder) ?? []));
        }

        return new SiteExport(result);
    }

    private static string RelationOf(SiteNode site, bool own, SiteNode? holderSite, SiteNode? parent, long? parentHolder, long holder, GoneSites gone)
    {
        if (!own && holderSite is null)
        {
            return gone.InTrash(holder) ? "holderTrash" : "unknown";
        }

        if (parent is null)
        {
            return site.ParentId == 0 ? "top" : gone.InTrash(site.ParentId) ? "parentTrash" : "parentMissing";
        }

        if (own)
        {
            return "cut";
        }

        return parentHolder == holder ? "kept" : "elsewhere";
    }

    private static ExportPermission ToExport(PermissionRow row, PrincipalNames names)
    {
        var p = names.Resolve(row);
        return new ExportPermission(
            p.Type,
            p.Id,
            p.Name,
            p.LoginId,
            p.Status,
            row.PermissionType,
            PermissionBits.Keys(row.PermissionType),
            PermissionBits.PatternName(row.PermissionType));
    }

    /// <summary>サイトトップからそのサイトまでの名前（自分を含む）。輪になっていたら、そこで止める。</summary>
    private static List<string> PathOf(SiteNode site, Dictionary<long, SiteNode> byId)
    {
        var titles = new List<string> { site.Title };
        var seen = new HashSet<long> { site.SiteId };
        var current = site;
        while (byId.TryGetValue(current.ParentId, out var parent) && seen.Add(parent.SiteId))
        {
            titles.Add(parent.Title);
            current = parent;
        }

        titles.Reverse();
        return titles;
    }

    private static List<SiteNode> OrderForTree(IReadOnlyList<SiteNode> sites, Dictionary<long, SiteNode> byId)
    {
        var children = sites
            .Where(s => byId.ContainsKey(s.ParentId) && s.ParentId != s.SiteId)
            .GroupBy(s => s.ParentId)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.SiteId).ToList());
        var ordered = new List<SiteNode>(sites.Count);
        var seen = new HashSet<long>();
        var stack = new Stack<SiteNode>();
        var roots = sites.Where(s => !byId.ContainsKey(s.ParentId) || s.ParentId == s.SiteId).OrderBy(s => s.SiteId).ToList();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push(roots[i]);
        }

        while (stack.Count > 0)
        {
            var site = stack.Pop();
            if (!seen.Add(site.SiteId))
            {
                continue;
            }

            ordered.Add(site);
            if (children.TryGetValue(site.SiteId, out var kids))
            {
                for (var i = kids.Count - 1; i >= 0; i--)
                {
                    stack.Push(kids[i]);
                }
            }
        }

        // 親をたどると輪になるサイト（根からたどれない）
        ordered.AddRange(sites.Where(s => !seen.Contains(s.SiteId)).OrderBy(s => s.SiteId));
        return ordered;
    }
}
