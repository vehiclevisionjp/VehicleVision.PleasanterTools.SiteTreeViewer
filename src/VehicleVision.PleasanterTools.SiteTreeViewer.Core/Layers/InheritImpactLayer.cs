using System.Globalization;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 承継の影響範囲（Issue #49）。サイトを承継元にしている子のサイト（<c>InheritPermission</c> がそのサイトの ID を指すサイト。直接のみ）と、
/// 承継元を切る・変える・削除するときの影響を示す。定義は <c>_documents/承継の影響範囲.md</c>。
/// 承継状態レイヤーが、全サイトの承継の状態を示すのに対し、このレイヤーは、子を持つ承継元と、削除を止める子に絞り、子の一覧・読み取りの可否への影響を出す。
/// </summary>
public sealed class InheritImpactLayer : ILayer
{
    public const string LayerId = "inheritimpact";

    private const int ChildListLimit = 50;
    private const int ReaderSample = 8;

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "承継の影響範囲",
        "device_hub",
        "サイトを承継元にしている子のサイトと、承継元を切る・変える・削除するときの影響を示す",
        50,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await context.InheritancesAsync(cancellationToken).ConfigureAwait(false);
        var holderOf = InheritImpact.HolderMap(inheritances);
        var childrenByHolder = InheritImpact.ChildrenByHolder(sites, holderOf);
        var byId = sites.ToDictionary(s => s.SiteId);
        var holderIds = childrenByHolder.Keys.Where(byId.ContainsKey).Order().ToList();

        Dictionary<long, HolderReaders> readers = [];
        if (holderIds.Count > 0)
        {
            var rows = await context.PermissionsAsync(cancellationToken).ConfigureAwait(false);
            var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
            var depts = await context.DeptsAsync(cancellationToken).ConfigureAwait(false);
            var groups = await context.GroupsAsync(cancellationToken).ConfigureAwait(false);
            var members = await context.GroupMembersAsync(cancellationToken).ConfigureAwait(false);
            readers = InheritImpact.ReadersByHolder(holderIds, rows, users, depts, groups, members);
        }

        return Build(sites, holderOf, readers);
    }

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyDictionary<long, long> holderOf,
        IReadOnlyDictionary<long, HolderReaders> readers)
    {
        var byId = sites.ToDictionary(s => s.SiteId);
        var childrenByHolder = InheritImpact.ChildrenByHolder(sites, holderOf);
        var blockers = InheritImpact.DeleteBlockers(sites, childrenByHolder);
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();

        foreach (var site in sites)
        {
            var children = childrenByHolder.GetValueOrDefault(site.SiteId) ?? [];
            var blocked = blockers.GetValueOrDefault(site.SiteId) ?? [];
            var holder = holderOf.GetValueOrDefault(site.SiteId, site.SiteId);

            if (children.Count > 0)
            {
                nodes[site.SiteId] = new NodeMark
                {
                    Badge = new BadgeMark(
                        blocked.Count > 0 ? $"子 {children.Count}・削除不可" : $"承継の子 {children.Count}",
                        blocked.Count > 0 ? "block" : "device_hub"),
                };
            }
            else if (blocked.Count > 0)
            {
                nodes[site.SiteId] = new NodeMark { Badge = new BadgeMark("削除不可", "block") };
            }

            var sections = new List<DetailSection>();
            if (children.Count > 0)
            {
                sections.Add(ChildrenSection(children, byId));
                sections.Add(ImpactSection(site, children, blocked, readers.GetValueOrDefault(site.SiteId)));
            }
            else
            {
                sections.Add(NoChildrenSection(site, holder, byId, childrenByHolder, blocked));
            }

            details[site.SiteId] = sections;
        }

        return new LayerResult(
            LayerId,
            nodes,
            details,
            [],
            [
                "承継の子は、承継元のサイトの ID を直接指すサイト（親ではない）。承継は連鎖しないので、直接の子だけを数える",
                .. AccessScope.Unverified.Select(n => "未確認: " + n),
            ]);
    }

    private static DetailSection ChildrenSection(List<SiteNode> children, Dictionary<long, SiteNode> byId)
    {
        var items = new List<DetailItem> { new("承継の子（直接）", $"{children.Count} 件", "device_hub") };
        items.AddRange(children.Take(ChildListLimit).Select(c => new DetailItem(
            $"ID {c.SiteId}",
            $"{c.Title}（親: {ParentText(c, byId)}）",
            "subdirectory_arrow_right",
            c.SiteId)));
        if (children.Count > ChildListLimit)
        {
            items.Add(new DetailItem("　", $"ほか {children.Count - ChildListLimit} 件", "more_horiz"));
        }

        return new DetailSection("承継の子", items, "このサイトの権限の行を、そのまま使っているサイト");
    }

    private static string ParentText(SiteNode child, Dictionary<long, SiteNode> byId) =>
        child.ParentId == 0
            ? "最上位"
            : byId.TryGetValue(child.ParentId, out var parent)
                ? $"{parent.Title}（ID {parent.SiteId}）"
                : $"見つからない（ID {child.ParentId}）";

    private static DetailSection ImpactSection(SiteNode site, List<SiteNode> children, List<DeleteBlocker> blocked, HolderReaders? readers)
    {
        var n = children.Count;
        var items = new List<DetailItem>
        {
            new("権限の行を変える", $"承継の子 {n} 件すべてに反映される", "edit"),
            new("子を切る（複製）", "子の読み取りの可否は変わらない。以後、このサイトの権限の変更は、その子に反映されない", "content_cut"),
            new("子を付け替える", "付け替え先の権限の行で、読み取りの可否が決まる。付け替え先ごとの変化は、承継の操作のプレビューで確かめる", "link"),
            new("このサイト自身を付け替える・切る", "子は動かず、このサイトの権限の行に従い続ける（行は使われなくなり、アプリからは編集できない）。Pleasanter の画面は、子を持つサイトの承継の変更を拒否する", "warning"),
        };

        if (blocked.Count == 0)
        {
            items.Add(new("削除", $"削除できる。承継の子 {n} 件は、削除の範囲（このサイトと子孫）の中にあり、いっしょに削除される", "delete"));
        }
        else
        {
            items.Add(new("削除", $"削除できない。削除の範囲の外に、承継の子が {blocked.Count} 件ある（{Sample(blocked)}）", "block"));
        }

        items.AddRange(ReaderItems(readers, n));
        return new DetailSection(
            "承継元を変えたときの影響",
            items,
            "Pleasanter は、削除するサイトと子孫を承継元にしているサイトが、その外にあれば、削除させない");
    }

    private static IEnumerable<DetailItem> ReaderItems(HolderReaders? readers, int childCount)
    {
        if (readers is null || readers.Skipped)
        {
            yield return new DetailItem("影響を受ける利用者", "利用者と承継元の数が多いため、計算していない。承継の操作のプレビューを使う", "help");
            yield break;
        }

        var names = string.Join("、", readers.Readers.Take(ReaderSample).Select(u => $"{u.Name}（{u.LoginId}）"));
        var more = readers.Readers.Count > ReaderSample ? $" ほか {readers.Readers.Count - ReaderSample} 人" : string.Empty;
        yield return new DetailItem(
            "読み取りを、この権限に頼る利用者",
            readers.Readers.Count == 0
                ? "なし（有効な利用者で、読み取りができる人がいない）"
                : $"{readers.Readers.Count.ToString(CultureInfo.InvariantCulture)} 人（{names}{more}）。これらの人は、このサイトと、承継の子 {childCount} 件を読める。権限を変える・子を付け替える・削除すると、読めなくなる可能性がある",
            "how_to_reg");
        if (readers.Undecidable > 0)
        {
            yield return new DetailItem("判定できない利用者", $"{readers.Undecidable} 人（相手を解決できない権限の行がある）", "help");
        }
    }

    private static DetailSection NoChildrenSection(
        SiteNode site,
        long holder,
        Dictionary<long, SiteNode> byId,
        Dictionary<long, List<SiteNode>> childrenByHolder,
        List<DeleteBlocker> blocked)
    {
        var items = new List<DetailItem>();
        if (holder != site.SiteId && byId.TryGetValue(holder, out var holderSite))
        {
            var siblings = (childrenByHolder.GetValueOrDefault(holder)?.Count ?? 1) - 1;
            items.Add(new DetailItem("承継元", holderSite.Title, "key", holder));
            items.Add(new DetailItem("同じ承継元の子", $"ほか {siblings} 件", "device_hub"));
            items.Add(new DetailItem("承継元の権限を変える", "このサイトに反映される", "edit"));
            items.Add(new DetailItem("このサイトを切る（複製）", "読み取りの可否は変わらない", "content_cut"));
            items.Add(new DetailItem("このサイトを付け替える", "付け替え先の権限の行で、読み取りの可否が決まる（承継の操作のプレビューで確かめる）", "link"));
        }
        else
        {
            items.Add(new DetailItem("承継の子", "なし（このサイトを承継元にしているサイトはない）", "device_hub"));
        }

        if (blocked.Count > 0)
        {
            items.Add(new DetailItem("削除", $"削除できない。削除の範囲（このサイトと子孫）の外に、承継の子が {blocked.Count} 件ある（{Sample(blocked)}）", "block"));
        }

        return new DetailSection("承継の影響範囲", items);
    }

    private static string Sample(List<DeleteBlocker> blocked)
    {
        var shown = string.Join("、", blocked.Take(5).Select(b => $"{b.ChildTitle}（ID {b.ChildId}）"));
        return blocked.Count > 5 ? $"{shown} ほか {blocked.Count - 5} 件" : shown;
    }
}
