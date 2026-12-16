namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>承継の子を持つサイトを削除しようとしたとき、削除を止める子（削除の範囲の外にいる承継の子）。</summary>
internal sealed record DeleteBlocker(long HolderId, long ChildId, string ChildTitle);

/// <summary>承継元のサイトの権限を読める利用者。<paramref name="Skipped"/> が <c>true</c> なら、規模が大きいため計算していない。</summary>
internal sealed record HolderReaders(IReadOnlyList<UserInfo> Readers, int Undecidable, bool Skipped);

/// <summary>
/// 承継の影響範囲（Issue #49）の、純粋な計算。承継状態レイヤー（<see cref="InheritImpactLayer"/>）と、書き込みの承継の操作のプレビュー
/// （<c>InheritPermissionOperation</c>）が、同じ計算を共有する。DB は読まない。
/// 定義は <c>_documents/承継の影響範囲.md</c>。
/// </summary>
/// <remarks>
/// <b>承継の子</b>は、<c>InheritPermission</c> がそのサイトの絶対 ID（親ではない）を指す、自分以外のサイト。直接の子だけを数える（承継は連鎖しない）。
/// </remarks>
internal static class InheritImpact
{
    /// <summary>1 回の計算で評価する「利用者 × 承継元」の上限。超えたら、利用者の読み取りの可否は計算しない。</summary>
    internal const int ReaderEvaluationLimit = 200_000;

    /// <summary>サイト ID → 承継元の ID（<c>InheritPermission</c>）。</summary>
    public static Dictionary<long, long> HolderMap(IEnumerable<SiteInheritance> inheritances)
    {
        var map = new Dictionary<long, long>();
        foreach (var i in inheritances)
        {
            map[i.SiteId] = i.InheritPermission;
        }

        return map;
    }

    /// <summary>承継元ごとの、承継の子（自分以外。サイト ID 順）。子のいない承継元は含まない。</summary>
    public static Dictionary<long, List<SiteNode>> ChildrenByHolder(IEnumerable<SiteNode> sites, IReadOnlyDictionary<long, long> holderOf)
    {
        var result = new Dictionary<long, List<SiteNode>>();
        foreach (var site in sites.OrderBy(s => s.SiteId))
        {
            var holder = holderOf.GetValueOrDefault(site.SiteId, site.SiteId);
            if (holder == site.SiteId || holder <= 0)
            {
                continue;
            }

            if (!result.TryGetValue(holder, out var list))
            {
                list = [];
                result[holder] = list;
            }

            list.Add(site);
        }

        return result;
    }

    /// <summary>指定の承継元の、承継の子（直接。自分以外。サイト ID 順）。</summary>
    public static List<SiteNode> Children(IEnumerable<SiteNode> sites, IReadOnlyDictionary<long, long> holderOf, long holderId) =>
        sites
            .Where(s => s.SiteId != holderId && holderOf.GetValueOrDefault(s.SiteId, s.SiteId) == holderId)
            .OrderBy(s => s.SiteId)
            .ToList();

    /// <summary>サイトと、親子（<c>ParentId</c>）をたどった子孫の ID。輪になっていても、止まる。Pleasanter の削除の範囲と同じ。</summary>
    public static HashSet<long> Subtree(IEnumerable<SiteNode> sites, long siteId)
    {
        var children = sites.ToLookup(s => s.ParentId, s => s.SiteId);
        var seen = new HashSet<long> { siteId };
        var queue = new Queue<long>([siteId]);
        while (queue.Count > 0)
        {
            foreach (var child in children[queue.Dequeue()])
            {
                if (seen.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        return seen;
    }

    /// <summary>
    /// サイトごとの、削除を止める承継の子。Pleasanter は、削除するサイトと子孫（削除の範囲）のどれかを承継元にしていて、
    /// 範囲の外にあるサイトがあれば、削除させない。範囲の中の承継の子は、いっしょに削除される。
    /// 承継元 H の子 C について、H の祖先（H を含む）のうち、C の祖先（C を含む）でないサイトの削除が、C に止められる。
    /// </summary>
    public static Dictionary<long, List<DeleteBlocker>> DeleteBlockers(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyDictionary<long, List<SiteNode>> childrenByHolder)
    {
        var byId = sites.ToDictionary(s => s.SiteId);
        var result = new Dictionary<long, List<DeleteBlocker>>();
        foreach (var (holderId, children) in childrenByHolder)
        {
            if (!byId.ContainsKey(holderId))
            {
                continue;
            }

            var holderPath = AncestorsOrSelf(byId, holderId);
            foreach (var child in children)
            {
                var childPath = AncestorsOrSelf(byId, child.SiteId).ToHashSet();
                foreach (var siteId in holderPath.Where(id => !childPath.Contains(id)))
                {
                    if (!result.TryGetValue(siteId, out var list))
                    {
                        list = [];
                        result[siteId] = list;
                    }

                    list.Add(new DeleteBlocker(holderId, child.SiteId, child.Title));
                }
            }
        }

        return result;
    }

    /// <summary>自分から、親をたどった ID（自分を含む）。輪になっていても、止まる。</summary>
    private static List<long> AncestorsOrSelf(Dictionary<long, SiteNode> byId, long siteId)
    {
        var path = new List<long>();
        var seen = new HashSet<long>();
        var current = siteId;
        while (byId.TryGetValue(current, out var site) && seen.Add(current))
        {
            path.Add(current);
            current = site.ParentId;
        }

        return path;
    }

    /// <summary>
    /// 承継元ごとに、その権限の行で、読み取りができる有効な利用者を求める（利用者のアクセスと同じ規則）。
    /// 決められない利用者（相手を解決できない行）は、読める人に入れず、数だけ返す。規模が大きければ <see cref="HolderReaders.Skipped"/>。
    /// </summary>
    public static Dictionary<long, HolderReaders> ReadersByHolder(
        IReadOnlyCollection<long> holderIds,
        IReadOnlyList<PermissionRow> rows,
        IReadOnlyList<UserInfo> users,
        IReadOnlyList<DeptInfo> depts,
        IReadOnlyList<GroupInfo> groups,
        IReadOnlyList<GroupMember> members)
    {
        var active = users.Where(u => !u.Disabled).ToList();
        if ((long)active.Count * holderIds.Count > ReaderEvaluationLimit)
        {
            return holderIds.ToDictionary(id => id, _ => new HolderReaders([], 0, true));
        }

        var rowsByHolder = rows.ToLookup(r => r.ReferenceId);
        var readers = holderIds.ToDictionary(id => id, _ => new List<UserInfo>());
        var undecidable = holderIds.ToDictionary(id => id, _ => 0);
        foreach (var user in active)
        {
            var evaluator = new AccessEvaluator(user, depts, groups, members);
            foreach (var holderId in holderIds)
            {
                var result = evaluator.Evaluate(rowsByHolder[holderId]);
                if (result.CanRead)
                {
                    readers[holderId].Add(user);
                }
                else if (result.Undecidable)
                {
                    undecidable[holderId]++;
                }
            }
        }

        return holderIds.ToDictionary(id => id, id => new HolderReaders(readers[id], undecidable[id], false));
    }
}
