using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 利用者のアクセス。利用者を 1 人選び、各サイトを読めるか（チェック）／読めないか（ロック）／判定できないか（？）を右上の丸印で示し、読めないサイトを薄くする。
/// 詳細欄に、実効権限と、その理由（本人・組織・グループ・入れ子・全ユーザー）を出す。
/// </summary>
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
        var gone = await GoneSites.LoadAsync(context.Reader, GoneSites.LostIds(sites, inheritances), cancellationToken, users).ConfigureAwait(false);
        return Build(sites, inheritances, rows, user, evaluator, gone);
    }

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteInheritance> inheritances,
        IReadOnlyList<PermissionRow> rows,
        UserInfo user,
        AccessEvaluator evaluator,
        GoneSites? gone = null)
    {
        gone ??= GoneSites.None;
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
                var reason = gone.InTrash(holder) ? "承継元がゴミ箱にある" : "承継元が見つからない";
                nodes[site.SiteId] = new NodeMark { Corner = new CornerMark("unknown", "help", $"{reason}ため判定できない"), Dim = true };
                details[site.SiteId] = [new DetailSection($"利用者のアクセス（{who}）", [new DetailItem("結果", $"判定できない（{reason}）", "help")])];
                continue;
            }

            if (!resultByHolder.TryGetValue(holder, out var result))
            {
                result = evaluator.Evaluate(rowsByHolder[holder]);
                resultByHolder[holder] = result;
            }

            nodes[site.SiteId] = Mark(result);
            details[site.SiteId] = [Detail(who, result)];
        }

        return new LayerResult(LayerId, nodes, details, [], [.. AccessScope.Unverified.Select(n => "未確認: " + n)]);
    }

    private static NodeMark Mark(AccessResult result)
    {
        if (result.CanRead)
        {
            var via = string.Join("・", result.Reasons
                .Where(r => (r.Bits & PermissionBits.Read) == PermissionBits.Read)
                .Select(r => KindName(r.Kind)).Distinct());
            return new NodeMark { Corner = new CornerMark("ok", "check", "アクセス可"), SubLabel = $"経由: {via}" };
        }

        return result.Undecidable
            ? new NodeMark { Corner = new CornerMark("unknown", "help", "判定できない（相手を解決できない権限の行がある）"), Dim = true }
            : new NodeMark { Corner = new CornerMark("deny", "lock", "アクセス不可"), Dim = true };
    }

    private static DetailSection Detail(string who, AccessResult result)
    {
        var items = new List<DetailItem>();
        if (result.Blocked is not null)
        {
            items.Add(new("結果", $"アクセス不可（{result.Blocked}。ログインできない）", "lock"));
            return new DetailSection($"利用者のアクセス（{who}）", items);
        }

        if (result.CanRead)
        {
            items.Add(new("結果", "アクセス可（読み取りできる）", "check_circle"));
        }
        else if (result.Undecidable)
        {
            items.Add(new("結果", "判定できない（相手を解決できない権限の行がある。下の「未確認」）", "help"));
        }
        else
        {
            items.Add(new("結果", "アクセス不可（読み取りできる行がない）", "lock"));
        }

        items.Add(new("実効権限", PermissionBits.Describe(result.Bits), "key"));
        items.AddRange(result.Reasons.Select(r => new DetailItem($"根拠: {r.Label}", PermissionBits.Describe(r.Bits), r.Icon)));
        items.AddRange(result.Unresolved.Select(u => new DetailItem($"未確認: {u.Label}", PermissionBits.Describe(u.Bits), "help")));
        return new DetailSection($"利用者のアクセス（{who}）", items);
    }

    internal static string KindName(string kind) => kind switch
    {
        "self" => "本人",
        "dept" => "組織",
        "nested" => "入れ子のグループ",
        "all" => "全ユーザー",
        _ => "グループ",
    };
}
