namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 無効な権限の対象。権限の行が、存在しない・無効な組織・グループ・利用者を指しているサイトに、印と一覧を重ねる。
/// 検出は <see cref="InvalidPrincipalDetector"/>（定義は <c>_documents/無効な権限の対象.md</c>）。
/// 権限の持ち主のサイトに、行の件数を出す。承継しているサイトには、承継元の行を見て、同じ件数を出す。
/// </summary>
public sealed class InvalidPrincipalLayer : ILayer
{
    public const string LayerId = "invalidprincipal";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "無効な権限の対象",
        "person_off",
        "権限が、存在しない・無効な組織・グループ・利用者を指しているサイトに印を付ける（権限の整理の漏れの点検）",
        40,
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
        var depts = await context.DeptsAsync(cancellationToken).ConfigureAwait(false);
        var groups = await context.GroupsAsync(cancellationToken).ConfigureAwait(false);
        var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, inheritances, InvalidPrincipalDetector.Detect(rows, depts, groups, users));
    }

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteInheritance> inheritances,
        IReadOnlyList<InvalidPermission> invalid)
    {
        var byId = sites.ToDictionary(s => s.SiteId);
        var holderOf = inheritances.ToDictionary(i => i.SiteId, i => i.InheritPermission);
        var byHolder = invalid
            .Where(i => byId.ContainsKey(i.SiteId))
            .GroupBy(i => i.SiteId)
            .ToDictionary(g => g.Key, g => g.OrderBy(i => i.State).ThenBy(i => i.Kind).ThenBy(i => i.PrincipalId).ToList());

        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        foreach (var site in sites)
        {
            var holder = holderOf.GetValueOrDefault(site.SiteId, site.SiteId);
            if (!byHolder.TryGetValue(holder, out var list))
            {
                continue;
            }

            var own = holder == site.SiteId;
            var summary = Summary(list);
            // サブ行は短く（カードに収まる長さ）。内訳は、右上の印のツールチップと、詳細欄に出す
            var label = own ? $"無効な権限 {list.Count} 件" : $"承継元に無効な権限 {list.Count} 件";
            nodes[site.SiteId] = new NodeMark
            {
                SubLabel = label,
                Badge = new BadgeMark($"無効 {list.Count}", "person_off"),
                Corner = new CornerMark("warn", "person_off", $"{label}（{summary}）"),
            };

            var holderTitle = byId[holder].Title;
            var title = own ? $"無効な権限の対象（{list.Count} 件）" : $"無効な権限の対象（承継元「{holderTitle}」の {list.Count} 件）";
            var items = list
                .Select(i => new DetailItem(
                    $"{KindLabel(i.Kind)}: {Display(i)}",
                    $"{StateLabel(i.State)}（権限: {PermissionBits.Describe(i.PermissionType)}）",
                    KindIcon(i.Kind),
                    own ? null : holder))
                .ToList();
            var note = own
                ? "相手が存在しない・無効な行です。権限の編集で、行を削除するか、有効な相手へ置き換えます。"
                : "このサイトは権限を承継しています。行は承継元にあり、承継元で編集します。";
            if (list.Any(i => i.State == InvalidState.NoTarget))
            {
                note += "「相手の指定なし」の行は、このアプリの権限の編集では扱えません（相手を解釈できないため）。";
            }

            details[site.SiteId] = [new DetailSection(title, items, note)];
        }

        var notes = byHolder.Count == 0 ? new[] { "存在しない・無効な対象を指す権限の行はありません" } : [];
        return new LayerResult(LayerId, nodes, details, [], notes);
    }

    internal static string KindLabel(PrincipalKind kind) => kind switch
    {
        PrincipalKind.User => "利用者",
        PrincipalKind.Group => "グループ",
        PrincipalKind.Dept => "組織",
        _ => "対象なし",
    };

    internal static string KindIcon(PrincipalKind kind) => kind switch
    {
        PrincipalKind.User => "person",
        PrincipalKind.Group => "group",
        PrincipalKind.Dept => "apartment",
        _ => "block",
    };

    internal static string StateLabel(InvalidState state) => state switch
    {
        InvalidState.Missing => "存在しない",
        InvalidState.Disabled => "無効",
        _ => "相手の指定なし",
    };

    private static string Display(InvalidPermission i) => i.Kind switch
    {
        PrincipalKind.None => "組織・グループ・利用者の指定がない行",
        _ => i.Name is null ? $"ID {i.PrincipalId}（名前を取得できません）" : $"{i.Name}（ID {i.PrincipalId}）",
    };

    /// <summary>「存在しない: 利用者 1・組織 1／無効: グループ 2」の形。</summary>
    internal static string Summary(IEnumerable<InvalidPermission> list) =>
        string.Join(
            "／",
            list.GroupBy(i => i.State).OrderBy(g => g.Key).Select(g =>
                g.Key == InvalidState.NoTarget
                    ? $"{StateLabel(g.Key)} {g.Count()}"
                    : $"{StateLabel(g.Key)}: " + string.Join("・", g.GroupBy(i => i.Kind).OrderBy(k => k.Key).Select(k => $"{KindLabel(k.Key)} {k.Count()}"))));
}
