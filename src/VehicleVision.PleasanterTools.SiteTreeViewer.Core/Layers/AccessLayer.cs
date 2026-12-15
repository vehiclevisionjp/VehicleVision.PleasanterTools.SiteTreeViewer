using System.Globalization;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>利用者のアクセス。利用者を 1 人選び、各サイトを読めるか（チェック）／読めないか（ロック）を右上の丸印で示し、読めないサイトを薄くする。</summary>
public sealed class AccessLayer : ILayer
{
    public const string LayerId = "access";
    public const string UserParameter = "userId";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "利用者のアクセス",
        "how_to_reg",
        "利用者を 1 人選び、各サイトを読めるか・読めないかを重ねる",
        30,
        [new LayerParameter(UserParameter, "user", "利用者")]);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parameters);
        if (!parameters.TryGetValue(UserParameter, out var text)
            || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            throw new ArgumentException("The parameter userId is required.");
        }

        var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
        var user = users.FirstOrDefault(u => u.UserId == userId)
            ?? throw new ArgumentException("The user was not found.");
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await context.InheritancesAsync(cancellationToken).ConfigureAwait(false);
        var rows = await context.PermissionsAsync(cancellationToken).ConfigureAwait(false);
        var evaluator = new AccessEvaluator(
            user,
            await context.DeptsAsync(cancellationToken).ConfigureAwait(false),
            await context.GroupsAsync(cancellationToken).ConfigureAwait(false),
            await context.GroupMembersAsync(cancellationToken).ConfigureAwait(false));
        return Build(sites, inheritances, rows, user, evaluator);
    }

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteInheritance> inheritances,
        IReadOnlyList<PermissionRow> rows,
        UserInfo user,
        AccessEvaluator evaluator)
    {
        var holderOf = inheritances.ToDictionary(i => i.SiteId, i => i.InheritPermission);
        var rowsByHolder = rows.ToLookup(r => r.ReferenceId);
        var siteIds = sites.Select(s => s.SiteId).ToHashSet();
        var resultByHolder = new Dictionary<long, AccessResult>();
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var who = $"{user.Name}（{user.LoginId}）";

        foreach (var site in sites)
        {
            var holder = holderOf.GetValueOrDefault(site.SiteId, site.SiteId);
            if (!siteIds.Contains(holder))
            {
                nodes[site.SiteId] = new NodeMark { Corner = new CornerMark("unknown", "help", "承継元が見つからないため判定できない"), Dim = true };
                details[site.SiteId] = [new DetailSection($"利用者のアクセス（{who}）", [new DetailItem("結果", "判定できない（承継元が見つからない）", "help")])];
                continue;
            }

            if (!resultByHolder.TryGetValue(holder, out var result))
            {
                result = evaluator.Evaluate(rowsByHolder[holder]);
                resultByHolder[holder] = result;
            }

            nodes[site.SiteId] = result.CanRead
                ? new NodeMark { Corner = new CornerMark("ok", "check", "アクセス可") }
                : new NodeMark { Corner = new CornerMark("deny", "lock", "アクセス不可"), Dim = true };

            var items = new List<DetailItem>
            {
                new("結果", result.CanRead ? "アクセス可（読み取りできる）" : "アクセス不可（読み取りできない）", result.CanRead ? "check_circle" : "lock"),
                new("実効権限", PermissionBits.Describe(result.Bits), "key"),
            };
            items.AddRange(result.Reasons.Select(r => new DetailItem($"根拠: {r.Reason}", PermissionBits.Describe(r.Bits), "rule")));
            details[site.SiteId] = [new DetailSection($"利用者のアクセス（{who}）", items)];
        }

        IReadOnlyList<string> notes =
        [
            "特権ユーザー（Pleasanter の設定ファイルの PrivilegedUsers）は、ここに出る可否にかかわらず全サイトを読める。ここでは考慮していない",
            "無効な組織・グループ・利用者は、権限に含めない",
        ];
        return new LayerResult(LayerId, nodes, details, [], notes);
    }
}
