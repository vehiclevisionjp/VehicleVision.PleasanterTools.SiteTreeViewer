using System.Text.Json;
using VehicleVision.PleasanterTools.DotNetClient.Models;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;

/// <summary>
/// サイトの権限の追加・削除・変更（Issue #36）。Pleasanter の <c>Permissions</c> は完全置き換えのため、
/// 現在の一覧を DB から読み、差分を反映した<b>全体</b>を作って渡す。要求の形:
/// <c>{"siteId":123,"add":[{"type":"user","id":5,"bits":1}],"remove":[{"type":"group","id":3}],"change":[{"type":"dept","id":2,"bits":31}]}</c>
/// （<c>type</c> は <c>user</c>・<c>group</c>・<c>dept</c>。<c>user</c> の ID が -1 は全ユーザー。<c>bits</c> は 1〜511 の和）。
/// </summary>
/// <remarks>
/// <see cref="WritePlan.RequestJson"/> には、差分でなく<b>反映後の全体</b>（<c>{"siteId":..,"permissions":["User,5,1",..]}</c>）を入れる。
/// 実行の直前の再計算で、現在の一覧が変わっていれば、指紋が合わず、実行されない（同時の変更の検出）。
/// </remarks>
/// <param name="options">書き込みの設定（操作用の利用者のログイン ID。締め出しの検査に使う）。</param>
public sealed class SitePermissionsOperation(WriteOptions options) : IWriteOperation
{
    public const string OperationKey = "site-permissions";

    private const int MaxItems = 500;
    private const int ListedUsers = 8;

    public string Key => OperationKey;

    public string DisplayName => "サイトの権限の変更";

    public async Task<WritePlan> PlanAsync(WritePlanContext context, JsonElement request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (siteId, edit) = ParseRequest(request);
        var reader = context.Reader;
        var sites = await reader.GetSitesAsync(cancellationToken).ConfigureAwait(false);
        var site = sites.FirstOrDefault(s => s.SiteId == siteId);
        if (site is null)
        {
            return Blocked(siteId, "対象のサイトが見つからない。削除されたか、このテナントのサイトではない。");
        }

        var inheritances = await reader.GetInheritancesAsync(cancellationToken).ConfigureAwait(false);
        var holder = inheritances.FirstOrDefault(i => i.SiteId == siteId)?.InheritPermission ?? siteId;
        if (holder != siteId)
        {
            return Blocked(siteId, $"このサイトは、ID {holder} のサイトの権限を承継している。承継しているサイトの権限は、ここでは変更できない。承継元で変更するか、承継を切断すること。", site.Title);
        }

        var depts = await reader.GetDeptsAsync(cancellationToken).ConfigureAwait(false);
        var groups = await reader.GetGroupsAsync(cancellationToken).ConfigureAwait(false);
        var users = await reader.GetUsersAsync(cancellationToken).ConfigureAwait(false);
        var members = await reader.GetGroupMembersAsync(cancellationToken).ConfigureAwait(false);
        var allRows = await reader.GetSitePermissionsAsync(cancellationToken).ConfigureAwait(false);
        var currentRows = allRows.Where(r => r.ReferenceId == siteId).ToList();
        var current = SitePermissionPlanner.FromRows(currentRows, out var unreadable);
        var names = new PrincipalNames(depts, groups, users);

        var blockers = new List<string>();
        var notices = new List<string>();
        if (unreadable > 0)
        {
            blockers.Add($"相手を解釈できない権限の行が {unreadable} 件ある。置き換えると失われるため、実行できない。");
        }

        // 追加・変更の相手が、このテナントに在るか（-1 は全ユーザー）
        foreach (var grant in edit.Add.Concat(edit.Change))
        {
            var p = grant.Principal;
            var exists = p.Kind switch
            {
                PermissionPrincipalKind.User => p.Id == -1 || users.Any(u => u.UserId == p.Id),
                PermissionPrincipalKind.Group => groups.Any(g => g.GroupId == p.Id),
                _ => depts.Any(d => d.DeptId == p.Id),
            };
            if (!exists)
            {
                blockers.Add($"{Label(p)} が見つからない（ID {p.Id}）。削除されたか、このテナントのものではない。");
            }
        }

        var operatorAccess = OperatorAccess.Find(options.OperatorLoginId, users, depts, groups, members);
        if (string.IsNullOrWhiteSpace(options.OperatorLoginId))
        {
            notices.Add("操作用の利用者が設定されていない（ログインした本人の権限で書き込む）ため、操作する利用者が権限を失う場合の検査はできない。自分の行を変えないよう注意すること。");
        }
        else if (operatorAccess is null)
        {
            notices.Add("設定された操作用の利用者が、このテナントに見つからないため、その利用者が権限を失う場合の検査はできない。");
        }

        PermissionPlanResult result;
        try
        {
            result = SitePermissionPlanner.Apply(current, edit, operatorAccess);
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException("同じ相手が、追加・削除・変更に重複して指定されている。", ex);
        }

        blockers.AddRange(result.Blockers);
        var changes = BuildChanges(site, names, result);
        var afterRows = SitePermissionPlanner.ToRows(siteId, result.After);
        notices.AddRange(ReadNotices(users, depts, groups, members, currentRows, afterRows, inheritances, siteId));
        if (result.Removed.Count > 0)
        {
            notices.Add($"置き換えにより、{result.Removed.Count} 件の権限の行が消える。");
        }

        var afterWire = result.After.Select(g => g.ToWire()).ToList();
        var requestJson = JsonSerializer.Serialize(new { siteId, permissions = afterWire });
        var summary = $"サイト「{site.Title}」の権限を変更する（追加 {result.Added.Count}・削除 {result.Removed.Count}・変更 {result.Changed.Count}）";
        return new WritePlan(Key, summary, [siteId], changes, notices, blockers, requestJson);
    }

    public async Task<WriteResult> ExecuteAsync(WriteExecuteContext context, WritePlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(plan);
        using var document = JsonDocument.Parse(plan.RequestJson);
        var siteId = document.RootElement.GetProperty("siteId").GetInt64();
        var permissions = document.RootElement.GetProperty("permissions").EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();

        // 空の配列は、200 で全権限を消す。決して渡さない（計画の段階で止まっているはずだが、二重に守る）
        if (permissions.Count == 0 || permissions.Any(p => PermissionGrant.FromWire(p) is null))
        {
            return new WriteResult(WriteFailure.InvalidRequest, null, "権限の一覧が空、または不正なため、実行しなかった。");
        }

        var patch = new SiteApiModel { Permissions = permissions };
        var result = await context.Client.UpdateSiteAsync(context.Credential, siteId, patch, cancellationToken).ConfigureAwait(false);
        if (result.Failure == WriteFailure.Rejected && WriteMessages.IsNoneMessage(result.ServerMessage))
        {
            return result with { Message = "Pleasanter が権限の置き換えを拒否した（原因の説明は返されなかった）。サイト管理と権限管理の両方を持つ行が無い、などが考えられる。" };
        }

        return result;
    }

    private static WritePlan Blocked(long siteId, string reason, string? title = null) =>
        new(OperationKey, title is null ? "サイトの権限を変更する" : $"サイト「{title}」の権限を変更する", [siteId], [], [], [reason], JsonSerializer.Serialize(new { siteId, permissions = Array.Empty<string>() }));

    private static List<WriteChange> BuildChanges(SiteNode site, PrincipalNames names, PermissionPlanResult result)
    {
        string Name(PermissionPrincipal p) => names.Describe(ToRow(p)).Name;
        string Kind(PermissionPrincipal p) => names.Describe(ToRow(p)).Kind;
        string Field(PermissionPrincipal p) => $"権限 {Kind(p)}: {Name(p)}";
        static string Bits(long bits) => $"{PermissionBits.Describe(bits)} [{bits}]";

        var changes = new List<WriteChange>();
        changes.AddRange(result.Added.Select(g => new WriteChange(site.Title, site.SiteId, Field(g.Principal), null, Bits(g.Bits))));
        changes.AddRange(result.Removed.Select(g => new WriteChange(site.Title, site.SiteId, Field(g.Principal), Bits(g.Bits), null)));
        changes.AddRange(result.Changed.Select(c => new WriteChange(site.Title, site.SiteId, Field(c.After.Principal), Bits(c.Before.Bits), Bits(c.After.Bits))));
        return changes;
    }

    private static PermissionRow ToRow(PermissionPrincipal p) => p.Kind switch
    {
        PermissionPrincipalKind.User => new PermissionRow(0, 0, 0, p.Id, 0),
        PermissionPrincipalKind.Group => new PermissionRow(0, 0, p.Id, 0, 0),
        _ => new PermissionRow(0, p.Id, 0, 0, 0),
    };

    private static string Label(PermissionPrincipal p) => p.Kind switch
    {
        PermissionPrincipalKind.User => "利用者",
        PermissionPrincipalKind.Group => "グループ",
        _ => "組織",
    };

    /// <summary>
    /// 影響を受ける利用者の読み取りの可否の変化（変更前後を、利用者のアクセスの規則で計算する）。
    /// 計算できない（相手を解決できない行がある）利用者は、変化を断定せず、その旨を書く。
    /// </summary>
    private static IEnumerable<string> ReadNotices(
        IReadOnlyList<UserInfo> users,
        IReadOnlyList<DeptInfo> depts,
        IReadOnlyList<GroupInfo> groups,
        IReadOnlyList<GroupMember> members,
        IReadOnlyList<PermissionRow> beforeRows,
        IReadOnlyList<PermissionRow> afterRows,
        IReadOnlyList<SiteInheritance> inheritances,
        long siteId)
    {
        var lost = new List<string>();
        var gained = new List<string>();
        var undecidable = 0;
        foreach (var user in users.Where(u => !u.Disabled))
        {
            var evaluator = new AccessEvaluator(user, depts, groups, members);
            var before = evaluator.Evaluate(beforeRows);
            var after = evaluator.Evaluate(afterRows);
            if (before.Undecidable || after.Undecidable)
            {
                undecidable++;
                continue;
            }

            var label = $"{user.Name}（{user.LoginId}）";
            if (before.CanRead && !after.CanRead)
            {
                lost.Add(label);
            }
            else if (!before.CanRead && after.CanRead)
            {
                gained.Add(label);
            }
        }

        if (lost.Count > 0)
        {
            yield return $"読み取りができなくなる利用者: {lost.Count} 人（{Sample(lost)}）";
        }

        if (gained.Count > 0)
        {
            yield return $"読み取りができるようになる利用者: {gained.Count} 人（{Sample(gained)}）";
        }

        if (lost.Count == 0 && gained.Count == 0)
        {
            yield return "有効な利用者の、このサイトの読み取りの可否は変わらない。";
        }

        if (undecidable > 0)
        {
            yield return $"相手を解決できない権限の行があり、{undecidable} 人の読み取りの可否は、変化を判定できない。";
        }

        var inheriting = inheritances.Count(i => i.InheritPermission == siteId && i.SiteId != siteId);
        if (inheriting > 0)
        {
            yield return $"このサイトの権限を承継している {inheriting} 件のサイトにも、同じ変更が及ぶ。";
        }
    }

    private static string Sample(List<string> items) =>
        string.Join("、", items.Take(ListedUsers)) + (items.Count > ListedUsers ? $" ほか {items.Count - ListedUsers} 人" : string.Empty);

    private static (long SiteId, PermissionEdit Edit) ParseRequest(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("siteId", out var siteProperty) || siteProperty.ValueKind != JsonValueKind.Number || !siteProperty.TryGetInt64(out var siteId) || siteId <= 0)
        {
            throw new ArgumentException("サイト ID が指定されていない、または不正である。");
        }

        var add = ReadGrants(request, "add");
        var change = ReadGrants(request, "change");
        var remove = new List<PermissionPrincipal>();
        foreach (var element in Items(request, "remove"))
        {
            remove.Add(ReadPrincipal(element));
        }

        if (add.Count + change.Count + remove.Count > MaxItems)
        {
            throw new ArgumentException($"一度に変更できるのは {MaxItems} 件までである。");
        }

        return (siteId, new PermissionEdit(add, remove, change));
    }

    private static IEnumerable<JsonElement> Items(JsonElement request, string name)
    {
        if (!request.TryGetProperty(name, out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        return array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray()
            : throw new ArgumentException($"「{name}」は配列で指定する。");
    }

    private static List<PermissionGrant> ReadGrants(JsonElement request, string name)
    {
        var list = new List<PermissionGrant>();
        foreach (var element in Items(request, name))
        {
            var principal = ReadPrincipal(element);
            if (!element.TryGetProperty("bits", out var bits) || bits.ValueKind != JsonValueKind.Number || !bits.TryGetInt64(out var value) || !SitePermissionPlanner.IsValidBits(value))
            {
                throw new ArgumentException("権限の種類（bits）が不正である。1 以上 511 以下の整数の和で指定する。");
            }

            list.Add(new PermissionGrant(principal, value));
        }

        return list;
    }

    private static PermissionPrincipal ReadPrincipal(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String
            || !element.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var idValue))
        {
            throw new ArgumentException("権限の相手の指定が不正である（type と id が要る）。");
        }

        return PermissionPrincipal.Parse(type.GetString(), idValue)
            ?? throw new ArgumentException("権限の相手の種類（user・group・dept）または ID が不正である。");
    }
}
