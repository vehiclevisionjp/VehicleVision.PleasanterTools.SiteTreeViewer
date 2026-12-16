using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 承継状態。<c>InheritPermission</c> の行き先（承継元）が同じサイトをまとまりにし、独自設定か承継かを示す。
/// Pleasanter は承継元の権限の行をそのまま使うので、承継は連鎖せず、各サイトは承継元（独自の権限を持つサイト）を直接指す。
/// </summary>
public sealed class InheritanceLayer : ILayer
{
    public const string LayerId = "inheritance";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "承継状態",
        "schema",
        "権限の承継元ごとに、サイトをまとまりと色で示す。独自設定のサイトと、承継を切った枝を見分ける",
        10,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await context.InheritancesAsync(cancellationToken).ConfigureAwait(false);
        var gone = await GoneSites.LoadAsync(context.Reader, GoneSites.LostIds(sites, inheritances), cancellationToken).ConfigureAwait(false);
        return Build(sites, inheritances, gone);
    }

    /// <param name="gone">見つからない承継元が、ゴミ箱にあるか、見つからないか（省略すると、すべて「見つからない」）。</param>
    internal static LayerResult Build(IReadOnlyList<SiteNode> sites, IReadOnlyList<SiteInheritance> inheritances, GoneSites? gone = null)
    {
        gone ??= GoneSites.None;
        var byId = sites.ToDictionary(s => s.SiteId);
        var holderOf = inheritances.ToDictionary(i => i.SiteId, i => i.InheritPermission);
        long Holder(long id) => holderOf.GetValueOrDefault(id, id);

        var membersByHolder = sites.GroupBy(s => Holder(s.SiteId)).ToDictionary(g => g.Key, g => g.Select(s => s.SiteId).ToList());
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var groups = new List<GroupDefinition>();

        foreach (var (holderId, members) in membersByHolder.OrderBy(p => p.Key))
        {
            if (members.Count >= 2 && byId.ContainsKey(holderId))
            {
                groups.Add(new GroupDefinition(
                    holderId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    $"{byId[holderId].Title} の権限",
                    holderId));
            }
        }

        foreach (var site in sites)
        {
            var holder = Holder(site.SiteId);
            var own = holder == site.SiteId;
            var holderSite = byId.GetValueOrDefault(holder);
            var parent = byId.GetValueOrDefault(site.ParentId);
            var parentHolder = parent is null ? (long?)null : Holder(parent.SiteId);
            var grouped = membersByHolder[holder].Count >= 2 && holderSite is not null;

            nodes[site.SiteId] = Mark(site, own, holderSite, parent, parentHolder, holder, grouped, gone);
            details[site.SiteId] = Detail(site, own, holderSite, parent, parentHolder, holder, membersByHolder, byId, Holder, gone);
        }

        return new LayerResult(LayerId, nodes, details, groups, []);
    }

    private static NodeMark Mark(SiteNode site, bool own, SiteNode? holderSite, SiteNode? parent, long? parentHolder, long holder, bool grouped, GoneSites gone)
    {
        var group = grouped ? holder.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        if (own)
        {
            return new NodeMark
            {
                SubLabel = "独自設定",
                Group = group,
                Branch = "dotted",
                BranchSymbol = parent is null ? null : "✂",
                BranchSymbolLabel = parent is null ? null : "親の承継を切っている（独自の権限を持つ）",
            };
        }

        if (holderSite is null)
        {
            // ゴミ箱にある（戻せる）と、見つからない（物理的に削除済み・存在しない）を、文言と記号で分ける
            var inTrash = gone.InTrash(holder);
            return new NodeMark
            {
                SubLabel = inTrash ? "承継元がゴミ箱" : "承継元不明",
                Branch = "dotted",
                BranchSymbol = inTrash ? "✕" : "？",
                BranchSymbolLabel = $"承継元（ID {holder}）が{gone.Status(holder)}",
            };
        }

        var elsewhere = parentHolder is { } ph && ph != holder;
        return new NodeMark
        {
            SubLabel = $"{holderSite.Title}から承継",
            Group = group,
            Branch = "solid",
            BranchSymbol = elsewhere ? "↗" : null,
            BranchSymbolLabel = elsewhere ? "親とは別のサイトから承継している" : null,
        };
    }

    private static List<DetailSection> Detail(
        SiteNode site,
        bool own,
        SiteNode? holderSite,
        SiteNode? parent,
        long? parentHolder,
        long holder,
        Dictionary<long, List<long>> membersByHolder,
        Dictionary<long, SiteNode> byId,
        Func<long, long> holderOf,
        GoneSites gone)
    {
        var state = new List<DetailItem>
        {
            new("状態", own ? "独自設定（自分の権限を持つ）" : "承継（ほかのサイトの権限を使う）", own ? "lock" : "schema"),
        };

        if (holderSite is null)
        {
            state.Add(new DetailItem("承継元", gone.Describe(holder), gone.InTrash(holder) ? "delete" : "search_off"));
        }
        else
        {
            state.Add(new DetailItem("承継元", own ? "自分自身" : holderSite.Title, "key", holder));
        }

        if (parent is null && site.ParentId != 0)
        {
            // 親のサイトがツリーに無い（ゴミ箱にあるか、見つからない）。最上位とは別に示す
            state.Add(new DetailItem("親との関係", $"親が{gone.Describe(site.ParentId)}", gone.InTrash(site.ParentId) ? "delete" : "search_off"));
        }
        else if (parent is null)
        {
            state.Add(new DetailItem("親との関係", "最上位のサイト", "account_tree"));
        }
        else if (own)
        {
            state.Add(new DetailItem("親との関係", $"親（{parent.Title}）の承継を切っている", "content_cut", parent.SiteId));
        }
        else if (parentHolder == holder)
        {
            state.Add(new DetailItem("親との関係", $"親（{parent.Title}）の承継を続けている", "link", parent.SiteId));
        }
        else
        {
            state.Add(new DetailItem("親との関係", $"親（{parent.Title}）とは別のサイトから承継している", "north_east", parent.SiteId));
        }

        var sections = new List<DetailSection> { new("承継状態", state) };

        var chain = new List<DetailItem> { new("このサイト", site.Title, "article", site.SiteId) };
        if (holderSite is not null && !own)
        {
            chain.Add(new DetailItem("承継元", holderSite.Title, "key", holder));
            if (holderOf(holder) != holder)
            {
                sections.Add(new DetailSection(
                    "注意",
                    [new DetailItem("承継元の状態", "承継元自身が、ほかのサイトを承継している", "warning", holder)],
                    "Pleasanter は承継元の権限の行をそのまま使うため、権限の中身は承継元のものになる"));
            }
        }

        if (own)
        {
            var inheritors = membersByHolder.GetValueOrDefault(site.SiteId)?.Where(id => id != site.SiteId).ToList() ?? [];
            chain.Add(new DetailItem("承継しているサイト", $"{inheritors.Count} 件", "schema"));
            chain.AddRange(inheritors.Take(20).Select(id => new DetailItem("　", byId[id].Title, "subdirectory_arrow_right", id)));
            if (inheritors.Count > 20)
            {
                chain.Add(new DetailItem("　", $"ほか {inheritors.Count - 20} 件", "more_horiz"));
            }
        }

        sections.Add(new DetailSection(
            "承継の連鎖",
            chain,
            "承継は連鎖しない。子は、親ではなく、権限の持ち主（独自設定のサイト）を直接指す"));
        return sections;
    }
}
