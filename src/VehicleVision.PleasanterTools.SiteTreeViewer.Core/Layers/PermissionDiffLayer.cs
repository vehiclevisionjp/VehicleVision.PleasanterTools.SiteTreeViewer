using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 権限の差分（Issue #50）。(1) 比べる相手のサイト（基準）を選ぶと、各サイトの権限が、基準と、どの相手のどの権限で違うかを示す。
/// 承継しているサイトは、承継元の行を実効の権限として比べる。(2) 承継しているサイトに、承継を切ったとき（複製したとき）に変わる内容を、
/// 基準を選ばなくても出す。基準を選ぶと、各サイトの承継元を基準の権限へ変えたとき（承継の復活・付け替え）の、
/// 権限の行の違いと、読み取りの可否が変わる利用者も出す。定義は <c>_documents/権限の差分.md</c>。
/// </summary>
public sealed class PermissionDiffLayer : ILayer
{
    public const string LayerId = "permissiondiff";
    public const string AgainstParameter = "against";

    private const int Listed = 8;

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "権限の差分",
        "compare_arrows",
        "2 つのサイトの権限の違いと、承継を切る・変えたときに変わる内容を示す",
        60,
        [new LayerParameter(AgainstParameter, "site", "比べる相手のサイト", Required: false)]);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parameters);
        long? against = null;
        if (parameters.TryGetValue(AgainstParameter, out var text) && text.Length > 0)
        {
            against = long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
                ? id
                : throw new ArgumentException("The parameter against must be a site id.", AgainstParameter);
        }

        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await context.InheritancesAsync(cancellationToken).ConfigureAwait(false);
        var rows = await context.PermissionsAsync(cancellationToken).ConfigureAwait(false);
        var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
        var depts = await context.DeptsAsync(cancellationToken).ConfigureAwait(false);
        var groups = await context.GroupsAsync(cancellationToken).ConfigureAwait(false);
        var members = await context.GroupMembersAsync(cancellationToken).ConfigureAwait(false);
        var lost = GoneSites.LostIds(sites, inheritances).ToList();
        if (against is { } a && sites.All(s => s.SiteId != a))
        {
            lost.Add(a);
        }

        var gone = await GoneSites.LoadAsync(context.Reader, lost, cancellationToken, users).ConfigureAwait(false);
        var readers = against is null ? null : new PermissionDiff.ReaderEvaluation(users, depts, groups, members);
        return Build(sites, InheritImpact.HolderMap(inheritances), rows, new PrincipalNames(depts, groups, users), readers, against, gone);
    }

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyDictionary<long, long> holderOf,
        IReadOnlyList<PermissionRow> rows,
        PrincipalNames names,
        PermissionDiff.ReaderEvaluation? readers,
        long? against,
        GoneSites? gone = null)
    {
        gone ??= GoneSites.None;
        var ctx = new Context(sites, holderOf, rows, names, readers, gone);
        var notes = new List<string>();
        var target = against is { } t ? Target.Resolve(ctx, t, notes) : null;
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var readerCache = new Dictionary<long, ReaderSet>();
        var skipReaders = false;

        if (target is { Comparable: true } && readers is not null)
        {
            var needed = sites.Select(s => ctx.Holder(s.SiteId)).Where(h => h != target.HolderId && ctx.ById.ContainsKey(h)).Distinct().Count() + 1;
            skipReaders = (long)needed * readers.UserCount > InheritImpact.ReaderEvaluationLimit;
            if (skipReaders)
            {
                notes.Add("利用者と承継元の数が多いため、読み取りの可否が変わる利用者は計算していない（承継の操作のプレビューを使う）");
            }
        }

        var comparisons = new Dictionary<long, PermissionComparison>();
        foreach (var site in sites)
        {
            var sections = new List<DetailSection>();
            if (target is { Comparable: true })
            {
                sections.AddRange(CompareSections(ctx, site, target, comparisons, readerCache, skipReaders, nodes));
            }

            var holder = ctx.Holder(site.SiteId);
            if (holder != site.SiteId)
            {
                sections.Add(DisconnectSection(ctx, site, holder));
                var own = ctx.RowsOf(site.SiteId).Count;
                if (target is null && own > 0 && ctx.ById.ContainsKey(holder))
                {
                    nodes[site.SiteId] = new NodeMark { Badge = new BadgeMark($"未使用 {own}", "history_toggle_off") };
                }
            }

            if (sections.Count > 0)
            {
                details[site.SiteId] = sections;
            }
        }

        if (target is null)
        {
            notes.Add("サイトを選ぶと、承継しているサイトの詳細欄に、承継を切ったときに変わる内容を出す。「未使用 N」＝ 承継しているのに、DB にサイト自身の権限の行が残っている（切ると置き換わる）");
        }
        else if (target.Comparable)
        {
            notes.Add($"比較の基準: {ctx.Label(target.Site!.SiteId)}。承継しているサイトは、承継元の行を実効の権限として比べる。「差 N」＝ 基準と違う相手の数");
        }

        notes.AddRange(AccessScope.Unverified.Select(n => "未確認: " + n));
        return new LayerResult(LayerId, nodes, details, [], notes);
    }

    // ---- 2 つのサイトの比較（と、承継元を基準へ変えたときの影響） ----------------------

    private static IEnumerable<DetailSection> CompareSections(
        Context ctx,
        SiteNode site,
        Target target,
        Dictionary<long, PermissionComparison> comparisons,
        Dictionary<long, ReaderSet> readerCache,
        bool skipReaders,
        Dictionary<long, NodeMark> nodes)
    {
        var title = $"「{target.Site!.Title}」との権限の違い";
        if (site.SiteId == target.Site.SiteId)
        {
            nodes[site.SiteId] = new NodeMark { SubLabel = "比較の基準", Corner = new CornerMark("ok", "compare_arrows", "比較の基準のサイト") };
            yield return new DetailSection(title, [new DetailItem("このサイト", "比較の基準のサイト。ほかのサイトを選ぶと、このサイトとの違いを出す", "compare_arrows")]);
            yield break;
        }

        var holder = ctx.Holder(site.SiteId);
        if (!ctx.ById.ContainsKey(holder))
        {
            nodes[site.SiteId] = new NodeMark { SubLabel = "比較できない", Corner = new CornerMark("unknown", "help", $"比較できない。承継元が{ctx.Gone.Short(holder)}") };
            yield return new DetailSection(title, [new DetailItem("比較できない", $"このサイトの承継元が{ctx.Gone.Describe(holder)}ため、実効の権限の行を読めない", ctx.Gone.InTrash(holder) ? "delete" : "search_off")]);
            yield break;
        }

        var items = new List<DetailItem>
        {
            new("このサイトの権限", ctx.Effective(site.SiteId, holder), holder == site.SiteId ? "key" : "link"),
            new("基準のサイトの権限", ctx.Effective(target.Site.SiteId, target.HolderId), target.HolderId == target.Site.SiteId ? "key" : "link"),
        };
        string? note = null;
        if (holder == target.HolderId)
        {
            items.Add(new DetailItem("違い", "なし（同じ承継元の行を使っているため、権限は同じ）", "check_circle"));
            nodes[site.SiteId] = new NodeMark { SubLabel = "基準と同じ権限", Dim = true };
            yield return new DetailSection(title, items);
            yield break;
        }

        if (!comparisons.TryGetValue(holder, out var comparison))
        {
            comparison = PermissionDiff.Compare(ctx.RowsOf(holder), ctx.RowsOf(target.HolderId));
            comparisons[holder] = comparison;
        }

        foreach (var line in PermissionDiff.Lines(comparison, ctx.Names, "このサイト", "基準のサイト"))
        {
            items.Add(new DetailItem(line.Label, line.Value, line.Icon));
        }

        nodes[site.SiteId] = comparison.IsSame
            ? new NodeMark { SubLabel = "基準と同じ権限（行が同じ）", Dim = true }
            : new NodeMark { SubLabel = $"基準との差 {comparison.Differences.Count}", Badge = new BadgeMark($"差 {comparison.Differences.Count}", "difference") };
        if (target.Site.SiteId != target.HolderId)
        {
            note = $"基準のサイトは、ID {target.HolderId} のサイトの権限を承継している。承継元には、独自の権限を持つサイト（ID {target.HolderId}）を指定する。";
        }

        yield return new DetailSection(title, items, note);
        yield return ReattachSection(ctx, site, holder, target, comparison, readerCache, skipReaders);
    }

    private static DetailSection ReattachSection(
        Context ctx,
        SiteNode site,
        long holder,
        Target target,
        PermissionComparison comparison,
        Dictionary<long, ReaderSet> readerCache,
        bool skipReaders)
    {
        var title = $"承継元を「{ctx.Title(target.HolderId)}」に変えたとき（承継の復活・付け替え）";
        var current = holder == site.SiteId ? "このサイト自身（独自の権限）" : ctx.Label(holder);
        var items = new List<DetailItem> { new("承継元", $"{current} → {ctx.Label(target.HolderId)}", "link") };
        if (holder == site.SiteId)
        {
            var own = ctx.RowsOf(site.SiteId).Count;
            items.Add(new DetailItem("このサイト自身の行", $"{own} 件は、使われなくなる（DB には残る。承継元の権限に従う）", "history_toggle_off"));
        }

        var dependents = ctx.ChildrenByHolder.GetValueOrDefault(site.SiteId)?.Count ?? 0;
        if (dependents > 0 && holder == site.SiteId)
        {
            items.Add(new DetailItem("このサイトを承継元にしているサイト", $"{dependents} 件。承継元は変わらず、このサイト自身の行に従い続ける（必要なら、同じ承継元へ付け替える）", "device_hub"));
        }

        if (ctx.Readers is null || skipReaders)
        {
            items.Add(new DetailItem("影響を受ける利用者", "利用者と承継元の数が多いため、計算していない。承継の操作のプレビューを使う", "help"));
            return new DetailSection(title, items);
        }

        var change = ctx.Readers.Change(ReadersOf(ctx, holder, readerCache), ReadersOf(ctx, target.HolderId, readerCache));
        if (change.Lost.Count > 0)
        {
            items.Add(new DetailItem("読み取りができなくなる利用者", PeopleText(change.Lost), "visibility_off"));
        }

        if (change.Gained.Count > 0)
        {
            items.Add(new DetailItem("読み取りができるようになる利用者", PeopleText(change.Gained), "visibility"));
        }

        if (change.Lost.Count == 0 && change.Gained.Count == 0)
        {
            items.Add(new DetailItem("読み取りの可否", comparison.IsSame ? "変わらない（権限の行が同じ）" : "変わらない（有効な利用者について。権限の強さは変わりうる）", "check_circle"));
        }

        if (change.Undecidable > 0)
        {
            items.Add(new DetailItem("判定できない利用者", $"{change.Undecidable.ToString(CultureInfo.InvariantCulture)} 人（相手を解決できない権限の行があり、変化を断定できない）", "help"));
        }

        return new DetailSection(title, items, "利用者のアクセスと同じ規則で、変更の前後を計算した結果（実際に変えるには、承継の操作のプレビューで確かめる）");
    }

    private static ReaderSet ReadersOf(Context ctx, long holder, Dictionary<long, ReaderSet> cache)
    {
        if (!cache.TryGetValue(holder, out var set))
        {
            set = ctx.Readers!.ReadersOf(ctx.RowsOf(holder));
            cache[holder] = set;
        }

        return set;
    }

    private static string PeopleText(IReadOnlyList<UserInfo> users) =>
        $"{users.Count.ToString(CultureInfo.InvariantCulture)} 人（{string.Join("、", users.Take(Listed).Select(u => $"{u.Name}（{u.LoginId}）"))}{(users.Count > Listed ? $" ほか {users.Count - Listed} 人" : string.Empty)}）";

    // ---- 承継を切ったとき ------------------------------------------------------------

    private static DetailSection DisconnectSection(Context ctx, SiteNode site, long holder)
    {
        var items = new List<DetailItem>();
        if (!ctx.ById.TryGetValue(holder, out var holderSite))
        {
            items.Add(new DetailItem("承継元", ctx.Gone.Describe(holder), ctx.Gone.InTrash(holder) ? "delete" : "search_off"));
            items.Add(new DetailItem("切断（複製）", $"承継元が{ctx.Gone.Short(holder)}ため、権限を複製できない。承継の切断の操作は止まる（操作用の利用者だけの権限にする方式は選べる）", "block"));
            return new DetailSection("承継を切ったときに変わる内容", items);
        }

        var holderRows = ctx.RowsOf(holder);
        items.Add(new DetailItem("承継元", ctx.Label(holder), "key", holder));
        items.Add(new DetailItem("読み取りの可否", $"変わらない。承継元の権限の行 {holderRows.Count} 件が、このサイトの独自の権限として複製される", "visibility"));
        items.Add(new DetailItem("以後の承継元の変更", "承継元の権限を変えても、このサイトに反映されなくなる", "content_cut"));

        var siblings = ctx.ChildrenByHolder.GetValueOrDefault(holder)?.Where(c => c.SiteId != site.SiteId).ToList() ?? [];
        if (siblings.Count > 0)
        {
            var descendants = siblings.Count(c => ctx.IsDescendant(c.SiteId, site.SiteId));
            items.Add(new DetailItem(
                "同じ承継元のほかのサイト",
                $"{siblings.Count} 件（うちこのサイトの子孫 {descendants} 件）。切っても承継元は変わらず、引き続き承継元の権限に従う。このサイトの権限は及ばない",
                "device_hub"));
        }

        var own = ctx.RowsOf(site.SiteId);
        if (own.Count > 0)
        {
            var comparison = PermissionDiff.Compare(own, holderRows);
            items.Add(new DetailItem("このサイト自身の使われていない行", $"{own.Count} 件。切ると、承継元の行で置き換わり、消える", "history_toggle_off"));
            foreach (var line in PermissionDiff.Lines(comparison, ctx.Names, "自身の行", "複製される行"))
            {
                items.Add(new DetailItem(line.Label, line.Value, line.Icon));
            }
        }

        var unreadable = PermissionDiff.Compare(holderRows, []).LeftUnreadable;
        if (unreadable > 0)
        {
            items.Add(new DetailItem("複製できない行", $"承継元に、相手を解釈できない権限の行が {unreadable} 件ある。複製すると失われるため、承継の切断の操作は止まる", "block"));
        }

        return new DetailSection(
            $"承継を切ったときに変わる内容（承継元: {holderSite.Title}）",
            items,
            "承継の切断（複製）のプレビューと同じ規則。複製する権限は、承継元の実効の行そのもの");
    }

    // ---- 部品 ---------------------------------------------------------------------

    private sealed class Context
    {
        private readonly ILookup<long, PermissionRow> _rows;
        private readonly Dictionary<long, long> _parentOf;
        private readonly IReadOnlyDictionary<long, long> _holderOf;

        public Context(
            IReadOnlyList<SiteNode> sites,
            IReadOnlyDictionary<long, long> holderOf,
            IReadOnlyList<PermissionRow> rows,
            PrincipalNames names,
            PermissionDiff.ReaderEvaluation? readers,
            GoneSites gone)
        {
            Sites = sites;
            ById = sites.ToDictionary(s => s.SiteId);
            _holderOf = holderOf;
            _rows = rows.ToLookup(r => r.ReferenceId);
            _parentOf = sites.ToDictionary(s => s.SiteId, s => s.ParentId);
            ChildrenByHolder = InheritImpact.ChildrenByHolder(sites, holderOf);
            Names = names;
            Readers = readers;
            Gone = gone;
        }

        public IReadOnlyList<SiteNode> Sites { get; }

        public Dictionary<long, SiteNode> ById { get; }

        public Dictionary<long, List<SiteNode>> ChildrenByHolder { get; }

        public PrincipalNames Names { get; }

        public PermissionDiff.ReaderEvaluation? Readers { get; }

        public GoneSites Gone { get; }

        /// <summary>権限の持ち主（承継元。0 以下・未設定は自分）。</summary>
        public long Holder(long siteId)
        {
            var holder = _holderOf.GetValueOrDefault(siteId, siteId);
            return holder <= 0 ? siteId : holder;
        }

        public List<PermissionRow> RowsOf(long siteId) => [.. _rows[siteId]];

        public string Title(long siteId) => ById.TryGetValue(siteId, out var s) ? s.Title : $"ID {siteId.ToString(CultureInfo.InvariantCulture)}";

        public string Label(long siteId) =>
            ById.TryGetValue(siteId, out var s)
                ? $"{s.Title}（ID {siteId.ToString(CultureInfo.InvariantCulture)}）"
                : Gone.Describe(siteId);

        /// <summary>実効の権限の説明（独自か、承継元の行か）。</summary>
        public string Effective(long siteId, long holder) =>
            holder == siteId
                ? $"独自の権限（行 {RowsOf(siteId).Count} 件）"
                : $"承継元 {Label(holder)}の行（{RowsOf(holder).Count} 件）を実効としている";

        /// <summary>サイト <paramref name="siteId"/> が、サイト <paramref name="ancestorId"/> の子孫か（親をたどる。輪になっていても止まる）。</summary>
        public bool IsDescendant(long siteId, long ancestorId)
        {
            var seen = new HashSet<long>();
            var current = siteId;
            while (_parentOf.TryGetValue(current, out var parent) && seen.Add(current))
            {
                if (parent == ancestorId)
                {
                    return true;
                }

                current = parent;
            }

            return false;
        }
    }

    private sealed record Target(SiteNode? Site, long HolderId, bool Comparable)
    {
        public static Target Resolve(Context ctx, long id, List<string> notes)
        {
            if (!ctx.ById.TryGetValue(id, out var site))
            {
                notes.Add($"比べる相手のサイト（ID {id.ToString(CultureInfo.InvariantCulture)}）は{ctx.Gone.Short(id)}ため、比較できない" + (ctx.Gone.Facts(id) is { } facts ? $"（{facts}）" : string.Empty));
                return new Target(null, id, false);
            }

            var holder = ctx.Holder(id);
            if (!ctx.ById.ContainsKey(holder))
            {
                notes.Add($"比べる相手のサイト {ctx.Label(id)} の承継元（ID {holder.ToString(CultureInfo.InvariantCulture)}）は{ctx.Gone.Short(holder)}ため、実効の権限を読めず、比較できない");
                return new Target(site, holder, false);
            }

            return new Target(site, holder, true);
        }
    }
}
