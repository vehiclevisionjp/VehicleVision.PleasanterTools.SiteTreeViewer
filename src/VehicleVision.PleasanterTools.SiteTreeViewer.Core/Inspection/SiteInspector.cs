using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Inspection;

/// <summary>
/// 点検の判定。読み取り（<see cref="InspectAsync"/>）と、判定（<see cref="Inspect"/>。画面にも DB にも依存しない純粋な関数）を分ける。
/// 壊れた JSON・<c>Links</c> の無い設定・存在しない <c>SiteId</c> は、例外にせず、所見として返す。
/// </summary>
public static class SiteInspector
{
    public static async Task<InspectionReport> InspectAsync(IPleasanterReader reader, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var sites = await reader.GetSitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await reader.GetInheritancesAsync(cancellationToken).ConfigureAwait(false);
        var permissions = await reader.GetSitePermissionsAsync(cancellationToken).ConfigureAwait(false);
        var depts = await reader.GetDeptsAsync(cancellationToken).ConfigureAwait(false);
        var groups = await reader.GetGroupsAsync(cancellationToken).ConfigureAwait(false);
        var users = await reader.GetUsersAsync(cancellationToken).ConfigureAwait(false);
        var links = await LinkInspector.InspectAsync(reader, cancellationToken).ConfigureAwait(false);

        // 参照先が Sites に無いものだけ、ゴミ箱（Sites_deleted）にあるかを引く
        var gone = await GoneSites.LoadAsync(reader, GoneSites.LostIds(sites, inheritances), cancellationToken, users).ConfigureAwait(false);
        return Inspect(new InspectionInput(sites, inheritances, permissions, depts, groups, users, gone, links));
    }

    public static InspectionReport Inspect(InspectionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var byId = input.Sites.ToDictionary(s => s.SiteId);
        var holderOf = input.Inheritances.ToDictionary(i => i.SiteId, i => i.InheritPermission);
        long Holder(long id) => holderOf.GetValueOrDefault(id, id);

        // 輪（親子・承継元）
        var parentCycles = FindCycles(input.Sites
            .Where(s => s.ParentId != 0 && byId.ContainsKey(s.ParentId))
            .ToDictionary(s => s.SiteId, s => s.ParentId));
        var inheritCycles = FindCycles(input.Sites
            .Where(s => Holder(s.SiteId) != s.SiteId && byId.ContainsKey(Holder(s.SiteId)))
            .ToDictionary(s => s.SiteId, s => Holder(s.SiteId)));
        var inCycle = inheritCycles.SelectMany(c => c).ToHashSet();

        var rowsByHolder = input.Permissions.GroupBy(r => r.ReferenceId).ToDictionary(g => g.Key, g => g.ToList());
        var inheritorCount = input.Sites
            .Where(s => Holder(s.SiteId) != s.SiteId)
            .GroupBy(s => Holder(s.SiteId))
            .ToDictionary(g => g.Key, g => g.Count());

        string TitleOf(long id) => byId.TryGetValue(id, out var s) ? s.Title : string.Empty;
        string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
        // 「ゴミ箱にある」と「見つからない」を区別する（ゴミ箱にあれば、削除前のタイトルと、削除した時刻・利用者も添える）
        string GoneReason(long id) => input.Gone.InTrash(id) ? InspectionReasons.Deleted : InspectionReasons.Missing;
        string GoneText(string role, long id) =>
            $"{role}（ID {Id(id)}）が{input.Gone.Status(id)}" + (input.Gone.Facts(id) is { } facts ? $"。{facts}" : string.Empty);

        var noPermission = new List<InspectionFinding>();
        var inheritMissing = new List<InspectionFinding>();
        var parentMissing = new List<InspectionFinding>();
        foreach (var site in input.Sites)
        {
            var holder = Holder(site.SiteId);
            var own = holder == site.SiteId;
            if (!own && !byId.ContainsKey(holder))
            {
                inheritMissing.Add(new InspectionFinding(
                    site.SiteId, site.Title, GoneReason(holder), GoneText("承継元", holder)));
            }
            else if (!inCycle.Contains(site.SiteId) && !rowsByHolder.ContainsKey(holder))
            {
                // 承継元が見つからない・承継の輪のサイトは、原因が別の項目に出るので、ここには入れない
                noPermission.Add(new InspectionFinding(
                    site.SiteId,
                    site.Title,
                    InspectionReasons.Empty,
                    own ? "権限の行が 1 件もない" : $"承継元「{TitleOf(holder)}」（ID {Id(holder)}）に権限の行が 1 件もない",
                    own ? null : holder));
            }

            if (site.ParentId != 0 && site.ParentId != site.SiteId && !byId.ContainsKey(site.ParentId))
            {
                parentMissing.Add(new InspectionFinding(
                    site.SiteId, site.Title, GoneReason(site.ParentId), GoneText("親", site.ParentId)));
            }
        }

        var cycles = new List<InspectionFinding>();
        foreach (var cycle in parentCycles)
        {
            cycles.AddRange(CycleFindings(cycle, InspectionReasons.ParentCycle, "親子が輪になっている", "自分自身を親にしている", byId));
        }

        foreach (var cycle in inheritCycles)
        {
            cycles.AddRange(CycleFindings(cycle, InspectionReasons.InheritCycle, "権限の承継元が輪になっている", "自分自身を承継元にしている", byId));
        }

        var invalid = InvalidPrincipals(input, byId, inheritorCount);

        var links = new List<InspectionFinding>();
        foreach (var b in input.Links.Broken)
        {
            var title = byId.TryGetValue(b.SourceSiteId, out var s) ? s.Title : b.SourceTitle;
            var reason = b.Reason == InspectionReasons.Deleted ? InspectionReasons.Deleted : InspectionReasons.Missing;
            links.Add(new InspectionFinding(b.SourceSiteId, title, reason, BrokenLinkText(b, reason)));
        }

        foreach (var u in input.Links.Unreadable)
        {
            links.Add(new InspectionFinding(u.SiteId, u.Title, InspectionReasons.Unreadable, $"設定を読めない（{u.Reason}）"));
        }

        var items = new List<InspectionItem>
        {
            Item(InspectionKinds.NoPermission, "誰にも権限がないサイト", "権限なし", "lock_open", "権限の持ち主に、権限の行が 1 件もない（承継を含む）", noPermission),
            Item(InspectionKinds.InheritMissing, "承継元が見つからない", "承継元なし", "link_off", "権限の承継元が、ゴミ箱にある、または見つからない（物理的に削除済み・存在しない）サイトを指している", inheritMissing),
            Item(InspectionKinds.InheritCycle, "承継の循環", "循環", "sync_problem", "親子、または権限の承継元をたどると、自分へ戻る", cycles),
            Item(InspectionKinds.ParentMissing, "親が見つからない", "親なし", "folder_off", "親のサイトが、ゴミ箱にある、または見つからない（物理的に削除済み・存在しない）", parentMissing),
            Item(InspectionKinds.InvalidPrincipal, "無効な対象への権限", "無効な対象", "person_off", "無効・削除済みの組織・グループ・利用者に、権限が付いている", invalid),
            Item(InspectionKinds.BrokenLink, "リンク切れ", "リンク切れ", "heart_broken", "リンク先のサイトが、ゴミ箱にある、または見つからない（物理的に削除済み・存在しない）。設定を読めないサイトも含む", links),
        };

        return new InspectionReport(
            items,
            new InspectionSummary(input.Sites.Count, input.Links.Relations.Count, items.Sum(i => i.Findings.Count)));
    }

    /// <summary>
    /// 「自分 → 次」の対応から、輪を探す（輪に入っているサイトだけ。輪へ着くだけの枝は含めない）。
    /// 各輪は、いちばん小さい ID から始まる順序で返す。自分自身を指すもの（長さ 1）も輪。
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<long>> FindCycles(IReadOnlyDictionary<long, long> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var state = new Dictionary<long, int>(); // 1: いまの経路上、2: 判定済み
        var cycles = new List<IReadOnlyList<long>>();
        foreach (var start in next.Keys.Order())
        {
            var path = new List<long>();
            var current = start;
            while (true)
            {
                var s = state.GetValueOrDefault(current);
                if (s == 2)
                {
                    break;
                }

                if (s == 1)
                {
                    var ring = path.Skip(path.IndexOf(current)).ToList();
                    var min = ring.IndexOf(ring.Min());
                    cycles.Add(ring.Skip(min).Concat(ring.Take(min)).ToList());
                    break;
                }

                state[current] = 1;
                path.Add(current);
                if (!next.TryGetValue(current, out var following))
                {
                    break;
                }

                current = following;
            }

            foreach (var id in path)
            {
                state[id] = 2;
            }
        }

        return cycles.OrderBy(c => c[0]).ToList();
    }

    private static IEnumerable<InspectionFinding> CycleFindings(
        IReadOnlyList<long> cycle, string reason, string text, string selfText, IReadOnlyDictionary<long, SiteNode> byId)
    {
        string Name(long id) => $"{(byId.TryGetValue(id, out var s) ? s.Title : "?")}（{id.ToString(CultureInfo.InvariantCulture)}）";
        var route = string.Join(" → ", cycle.Append(cycle[0]).Select(Name));
        for (var i = 0; i < cycle.Count; i++)
        {
            var site = byId[cycle[i]];
            yield return new InspectionFinding(
                site.SiteId,
                site.Title,
                reason,
                cycle.Count == 1 ? selfText : $"{text}: {route}",
                cycle.Count == 1 ? null : cycle[(i + 1) % cycle.Count]);
        }
    }

    private static List<InspectionFinding> InvalidPrincipals(
        InspectionInput input, IReadOnlyDictionary<long, SiteNode> byId, IReadOnlyDictionary<long, int> inheritorCount)
    {
        var depts = input.Depts.ToDictionary(d => d.DeptId);
        var groups = input.Groups.ToDictionary(g => g.GroupId);
        var users = input.Users.ToDictionary(u => u.UserId);
        var found = new List<InspectionFinding>();
        foreach (var row in input.Permissions.OrderBy(r => r.ReferenceId))
        {
            // 権限の持ち主のサイトの行だけを見る（承継しているサイトは、持ち主の行をそのまま使う）
            if (!byId.TryGetValue(row.ReferenceId, out var site) || row.UserId == -1)
            {
                continue;
            }

            var problem = Problem(row, depts, groups, users);
            if (problem is null)
            {
                continue;
            }

            var inheritors = inheritorCount.GetValueOrDefault(site.SiteId);
            var detail = $"{problem.Value.Text}（権限: {PermissionBits.Describe(row.PermissionType)}）";
            if (inheritors > 0)
            {
                detail += $"。承継している {inheritors} 件のサイトにも及ぶ";
            }

            found.Add(new InspectionFinding(site.SiteId, site.Title, problem.Value.Reason, detail));
        }

        return found;
    }

    private static (string Reason, string Text)? Problem(
        PermissionRow row,
        Dictionary<int, DeptInfo> depts,
        Dictionary<int, GroupInfo> groups,
        Dictionary<int, UserInfo> users)
    {
        if (row.UserId > 0)
        {
            return users.TryGetValue(row.UserId, out var user)
                ? user.Disabled ? (InspectionReasons.Disabled, $"ユーザー「{user.Name}（{user.LoginId}）」が無効") : null
                : (InspectionReasons.Missing, $"ユーザー（ID {row.UserId}）が存在しない・削除済み");
        }

        if (row.GroupId > 0)
        {
            return groups.TryGetValue(row.GroupId, out var group)
                ? group.Disabled ? (InspectionReasons.Disabled, $"グループ「{group.GroupName}」が無効") : null
                : (InspectionReasons.Missing, $"グループ（ID {row.GroupId}）が存在しない・削除済み");
        }

        if (row.DeptId > 0)
        {
            return depts.TryGetValue(row.DeptId, out var dept)
                ? dept.Disabled ? (InspectionReasons.Disabled, $"組織「{dept.DeptName}」が無効") : null
                : (InspectionReasons.Missing, $"組織（ID {row.DeptId}）が存在しない・削除済み");
        }

        return (InspectionReasons.NoTarget, "権限の対象（組織・グループ・利用者）が指定されていない");
    }

    /// <summary>リンク切れの内容。ゴミ箱にあるリンク先は、削除前のタイトル・削除した時刻と利用者も添える。</summary>
    private static string BrokenLinkText(BrokenLink b, string reason)
    {
        var id = b.TargetSiteId.ToString(CultureInfo.InvariantCulture);
        if (reason != InspectionReasons.Deleted)
        {
            return $"列「{b.ColumnName}」のリンク先（サイト ID {id}）が見つからない（物理的に削除済み、または存在しない）";
        }

        var facts = new List<string>();
        if (!string.IsNullOrEmpty(b.TargetTitle))
        {
            facts.Add($"タイトル「{b.TargetTitle}」");
        }

        if (GoneSites.DeletedPhrase(b.DeletedAt, b.DeletedBy) is { } phrase)
        {
            facts.Add(phrase);
        }

        facts.Add("ゴミ箱から戻せる");
        return $"列「{b.ColumnName}」のリンク先（サイト ID {id}）がゴミ箱にある。{string.Join("、", facts)}";
    }

    private static InspectionItem Item(
        string kind, string name, string shortName, string icon, string description, List<InspectionFinding> findings) =>
        new(kind, name, shortName, icon, description,
            findings.OrderBy(f => f.SiteId).ThenBy(f => f.Detail, StringComparer.Ordinal).ToList());
}
