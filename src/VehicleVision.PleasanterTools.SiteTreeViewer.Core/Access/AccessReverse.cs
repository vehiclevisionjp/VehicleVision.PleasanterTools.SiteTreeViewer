using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Access;

/// <summary>
/// 逆引き。利用者・組織・グループを 1 つ選び、アクセスできるサイトを求める（Issue #9）。
/// 画面・DB から分けた純粋な関数。評価の規則は <see cref="AccessEvaluator"/>（利用者のアクセスのレイヤーと同じ）。
/// 読み取り（ビット 1）があるサイトを「アクセス可」とし、<b>決められないものは「可」にせず</b>「判定できない」として分けて返す。
/// </summary>
public static class AccessReverse
{
    /// <summary>入れ子を遡る深さの上限（Pleasanter の <c>GroupsDepthMax</c> の既定）。</summary>
    internal const int GroupsDepthMax = 30;

    /// <summary>利用者を選ぶ。本人の行・所属組織・グループ・全ユーザーの行を合わせる。</summary>
    public static ReverseResult ForUser(AccessData data, int userId)
    {
        ArgumentNullException.ThrowIfNull(data);
        var user = data.Users.FirstOrDefault(u => u.UserId == userId)
            ?? throw new ArgumentException("The user was not found.");
        var evaluator = new AccessEvaluator(user, data.Depts, data.Groups, data.Members);
        var notes = new List<string> { "全ユーザーの行も含む" };
        if (user.Disabled)
        {
            notes.Add("無効な利用者はログインできないため、アクセスできるサイトは無い");
        }

        var target = new ReverseTarget("user", user.UserId, user.Name, user.Disabled ? "disabled" : "active", user.LoginId);
        return Build(data, target, notes, rows => evaluator.Evaluate(rows));
    }

    /// <summary>組織を選ぶ。その組織に所属する利用者全員に共通の権限（組織の行・組織が構成員のグループ）。</summary>
    public static ReverseResult ForDept(AccessData data, int deptId)
    {
        ArgumentNullException.ThrowIfNull(data);
        var dept = data.Depts.FirstOrDefault(d => d.DeptId == deptId)
            ?? throw new ArgumentException("The department was not found.");
        var members = data.Users.Count(u => u.DeptId == deptId && !u.Disabled);
        var notes = new List<string>
        {
            $"所属する有効な利用者 {members} 人に共通の権限だけ（利用者個別の行・個別に入っているグループ・全ユーザーの行は含まない）",
            "組織の階層は Pleasanter に無い（親の組織の権限は、子の組織に効かない）",
        };
        if (dept.Disabled)
        {
            notes.Add("無効な組織の行・組織が構成員のグループは、効かない");
        }

        var evaluator = new AccessEvaluator(new UserInfo(0, string.Empty, string.Empty, deptId, false), data.Depts, data.Groups, data.Members, includeAllUsers: false);
        var target = new ReverseTarget("dept", dept.DeptId, dept.DeptName, dept.Disabled ? "disabled" : "active", null);
        return Build(data, target, notes, rows => evaluator.Evaluate(rows));
    }

    /// <summary>グループを選ぶ。グループ自身の行と、入れ子の親グループの行（親に、このグループの構成員が展開されているものだけ）。</summary>
    public static ReverseResult ForGroup(AccessData data, int groupId)
    {
        ArgumentNullException.ThrowIfNull(data);
        var group = data.Groups.FirstOrDefault(g => g.GroupId == groupId)
            ?? throw new ArgumentException("The group was not found.");
        var notes = new List<string> { "全ユーザーの行は含まない" };
        var target = new ReverseTarget("group", group.GroupId, group.GroupName, group.Disabled ? "disabled" : "active", null);
        if (group.Disabled)
        {
            notes.Add("無効なグループの行は、効かない");
            return Build(data, target, notes, _ => new AccessResult(0, [], []));
        }

        var own = data.Members.Where(m => m.GroupId == groupId && !m.ChildGroup).ToList();
        notes.Add($"直接の構成員: 利用者 {own.Count(m => m.UserId != 0)}・組織 {own.Count(m => m.DeptId != 0)}");

        var groupsById = data.Groups.ToDictionary(g => g.GroupId);
        var parents = ParentsOf(data, groupId, groupsById, notes);
        var groupIds = parents.Keys.Append(groupId).ToHashSet();
        return Build(data, target, notes, rows =>
        {
            long bits = 0;
            var reasons = new List<AccessReason>();
            foreach (var row in rows.Where(r => r.UserId == 0 && r.GroupId > 0 && groupIds.Contains(r.GroupId)))
            {
                var name = groupsById[row.GroupId].GroupName;
                bits |= row.PermissionType;
                reasons.Add(row.GroupId == groupId
                    ? new AccessReason(AccessSource.Group, $"グループ {name}（このグループの行）", row.PermissionType, GroupVia.Direct)
                    : new AccessReason(AccessSource.Group, $"グループ {name}（入れ子: 親グループの行）", row.PermissionType, GroupVia.Nested));
            }

            return new AccessResult(bits, reasons, []);
        });
    }

    /// <summary>
    /// 入れ子の親グループ（<c>GroupChildren</c> を遡る。途中・親が無効なら通らない）。
    /// 親の <c>GroupMembers</c> に、このグループの直接の構成員が <c>ChildGroup = true</c> で展開されていなければ、権限は渡らない（Pleasanter と同じ）ので、含めずに注記する。
    /// </summary>
    private static Dictionary<int, int> ParentsOf(AccessData data, int groupId, Dictionary<int, GroupInfo> groupsById, List<string> notes)
    {
        var parentsOf = data.GroupChildren.ToLookup(c => c.ChildId, c => c.GroupId);
        var own = data.Members.Where(m => m.GroupId == groupId && !m.ChildGroup).Select(m => (m.DeptId, m.UserId)).ToHashSet();
        var found = new Dictionary<int, int>(); // 親 → 深さ
        var queue = new Queue<(int Id, int Depth)>();
        queue.Enqueue((groupId, 0));
        while (queue.Count > 0)
        {
            var (id, depth) = queue.Dequeue();
            if (depth >= GroupsDepthMax)
            {
                continue;
            }

            foreach (var parent in parentsOf[id])
            {
                if (parent == groupId || found.ContainsKey(parent) || !groupsById.TryGetValue(parent, out var info) || info.Disabled)
                {
                    continue;
                }

                found[parent] = depth + 1;
                queue.Enqueue((parent, depth + 1));
            }
        }

        var granted = new Dictionary<int, int>();
        foreach (var (parent, depth) in found)
        {
            var expanded = data.Members.Where(m => m.GroupId == parent && m.ChildGroup).Select(m => (m.DeptId, m.UserId)).ToHashSet();
            if (own.IsSubsetOf(expanded))
            {
                granted[parent] = depth;
            }
            else
            {
                notes.Add($"親グループ「{groupsById[parent].GroupName}」には、入れ子の定義があるが、このグループの構成員が展開されていない。Pleasanter は権限を渡さないので、含めていない");
            }
        }

        if (granted.Count > 0)
        {
            notes.Add("入れ子の親グループ: " + string.Join("・", granted.Keys.Select(p => groupsById[p].GroupName)));
        }

        return granted;
    }

    private static ReverseResult Build(
        AccessData data,
        ReverseTarget target,
        List<string> notes,
        Func<IEnumerable<PermissionRow>, AccessResult> evaluate)
    {
        var holderOf = data.Inheritances.ToDictionary(i => i.SiteId, i => i.InheritPermission);
        var rowsByHolder = data.Permissions.ToLookup(r => r.ReferenceId);
        var sitesById = data.Sites.ToDictionary(s => s.SiteId);
        var resultByHolder = new Dictionary<long, AccessResult>();
        var sites = new List<ReverseSite>();
        var inTrash = 0;
        var missing = 0;
        var gone = data.Gone ?? GoneSites.None;
        foreach (var site in data.Sites)
        {
            var holder = holderOf.GetValueOrDefault(site.SiteId, site.SiteId);
            if (!sitesById.ContainsKey(holder))
            {
                // 承継元が見つからない（判定できない）。ゴミ箱にあるものと、見つからないものを分けて数える
                if (gone.InTrash(holder))
                {
                    inTrash++;
                }
                else
                {
                    missing++;
                }

                continue;
            }

            if (!resultByHolder.TryGetValue(holder, out var result))
            {
                result = evaluate(rowsByHolder[holder]);
                resultByHolder[holder] = result;
            }

            if (!result.CanRead && !result.Undecidable)
            {
                continue;
            }

            sites.Add(new ReverseSite(
                site.SiteId,
                site.Title,
                PathOf(site, sitesById),
                site.ReferenceType,
                result.CanRead ? "ok" : "unknown",
                result.Bits,
                PermissionBits.Keys(result.Bits),
                [.. result.Reasons.Select(r => new ReverseReason(r.Kind, r.Icon, r.Label, r.Bits, PermissionBits.Keys(r.Bits)))],
                [.. result.Unresolved.Select(u => u.Label)]));
        }

        if (inTrash > 0)
        {
            notes.Add($"承継元がゴミ箱にあるサイトが {inTrash} 件あり、判定できないため、一覧に含めていない（ゴミ箱から戻せる）");
        }

        if (missing > 0)
        {
            notes.Add($"承継元が見つからないサイト（物理的に削除済み、または存在しない）が {missing} 件あり、判定できないため、一覧に含めていない");
        }

        var ordered = sites.OrderBy(s => s.State == "ok" ? 0 : 1).ThenBy(s => s.Path, StringComparer.CurrentCulture).ThenBy(s => s.SiteId).ToList();
        return new ReverseResult(target, data.Sites.Count, ordered, notes, AccessScope.Unverified);
    }

    private static string PathOf(SiteNode site, Dictionary<long, SiteNode> sitesById)
    {
        var parts = new List<string> { site.Title };
        var current = site;
        for (var i = 0; i < 50 && current.ParentId != 0 && sitesById.TryGetValue(current.ParentId, out var parent); i++)
        {
            parts.Add(parent.Title);
            current = parent;
        }

        parts.Reverse();
        return string.Join(" / ", parts);
    }
}
