using System.Globalization;
using System.Text.Json;
using VehicleVision.PleasanterTools.DotNetClient.Models;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;

/// <summary>
/// 権限の承継の切断と復活（Issue #35）。要求の形:
/// 切断 <c>{"siteId":123,"action":"disconnect","mode":"copy"}</c>（<c>mode</c> は <c>copy</c>＝承継元の実効の権限を、個別の権限として複製する（既定）、
/// <c>operator-only</c>＝操作用の利用者の 1 行（全権限）だけにする）。
/// 復活 <c>{"siteId":123,"action":"reconnect","holderId":45}</c>（<c>holderId</c> は承継元のサイトの絶対 ID。親ではない）。
/// </summary>
/// <remarks>
/// <para>
/// 切断は、<c>InheritPermission</c> を自分の ID にし、<b>同じ <c>updatesite</c> で</b> <c>Permissions</c>（全体）を渡す（実機で、この 1 回の更新が成立することを確認済み。
/// 承継しているサイトへ <c>Permissions</c> だけを渡しても、行は挿入されない）。復活は <c>InheritPermission</c> だけを渡し、<c>Permissions</c> は渡さない
/// （サイト自身の権限の行は、DB に残るが、使われなくなる）。空の <c>Permissions</c> は、決して渡さない。
/// </para>
/// <para>
/// 承継先を変える更新は、変更後の承継先での権限を本体が検査しないため、操作用の利用者が、新しい承継元で管理を持たない変更は、アプリ側で止める（締め出しの防止）。
/// <see cref="WritePlan.RequestJson"/> には、操作の内容に加え、反映後に効く権限の全体を入れ、承継元の権限が変われば、指紋が合わず、実行されない。
/// </para>
/// </remarks>
/// <param name="options">書き込みの設定（操作用の利用者のログイン ID。文脈に無いときの代わり）。</param>
public sealed class InheritPermissionOperation(WriteOptions options) : IWriteOperation
{
    public const string OperationKey = "inherit-permission";

    public const string Disconnect = "disconnect";
    public const string Reconnect = "reconnect";
    public const string ModeCopy = "copy";
    public const string ModeOperatorOnly = "operator-only";

    private const int Listed = 8;
    private const int OperatorBits = 511;

    public string Key => OperationKey;

    public string DisplayName => "権限の承継の切断・復活";

    /// <summary>画面のための、サイトの承継の現状（現在の承継元・承継元に指定できるサイト・同じ承継元を指す子孫・このサイトを承継元にするサイト）。</summary>
    public static async Task<InheritView?> ViewAsync(Data.IPleasanterReader reader, long siteId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var sites = await reader.GetSitesAsync(cancellationToken).ConfigureAwait(false);
        var site = sites.FirstOrDefault(s => s.SiteId == siteId);
        if (site is null)
        {
            return null;
        }

        var inheritances = await reader.GetInheritancesAsync(cancellationToken).ConfigureAwait(false);
        var holderOf = HolderMap(inheritances);
        var holder = holderOf.GetValueOrDefault(siteId, siteId);
        var byId = sites.ToDictionary(s => s.SiteId);
        var candidates = sites
            .Where(s => s.SiteId != siteId && holderOf.GetValueOrDefault(s.SiteId, s.SiteId) == s.SiteId)
            .Select(s => new InheritSite(s.SiteId, s.Title))
            .ToList();
        var sameHolder = Descendants(sites, siteId).Where(id => holderOf.GetValueOrDefault(id, id) == holder && holder != siteId).Select(id => new InheritSite(id, byId[id].Title)).ToList();
        var dependents = InheritImpact.Children(sites, holderOf, siteId).Select(s => new InheritSite(s.SiteId, s.Title)).ToList();
        return new InheritView(
            siteId,
            site.Title,
            holder,
            holder == siteId ? null : byId.GetValueOrDefault(holder)?.Title,
            holder != siteId,
            holder != siteId && !byId.ContainsKey(holder),
            candidates,
            sameHolder,
            dependents);
    }

    public async Task<WritePlan> PlanAsync(WritePlanContext context, JsonElement request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var parsed = ParseRequest(request);
        var reader = context.Reader;
        var sites = await reader.GetSitesAsync(cancellationToken).ConfigureAwait(false);
        var site = sites.FirstOrDefault(s => s.SiteId == parsed.SiteId);
        if (site is null)
        {
            return Blocked(parsed, "対象のサイトが見つからない。削除されたか、このテナントのサイトではない。");
        }

        var inheritances = await reader.GetInheritancesAsync(cancellationToken).ConfigureAwait(false);
        var holderOf = HolderMap(inheritances);
        var byId = sites.ToDictionary(s => s.SiteId);
        var currentHolder = holderOf.GetValueOrDefault(site.SiteId, site.SiteId);
        var depts = await reader.GetDeptsAsync(cancellationToken).ConfigureAwait(false);
        var groups = await reader.GetGroupsAsync(cancellationToken).ConfigureAwait(false);
        var users = await reader.GetUsersAsync(cancellationToken).ConfigureAwait(false);
        var members = await reader.GetGroupMembersAsync(cancellationToken).ConfigureAwait(false);
        var allRows = await reader.GetSitePermissionsAsync(cancellationToken).ConfigureAwait(false);
        var loginId = string.IsNullOrWhiteSpace(context.OperatorLoginId) ? options.OperatorLoginId : context.OperatorLoginId;
        var operatorAccess = OperatorAccess.Find(loginId, users, depts, groups, members);
        var names = new PrincipalNames(depts, groups, users);
        var environment = new Environment(site, sites, byId, holderOf, currentHolder, allRows, depts, groups, users, members, operatorAccess, names);

        var notices = new List<string>();
        if (string.IsNullOrWhiteSpace(loginId))
        {
            notices.Add("操作用の利用者が設定されていない（ログインした本人の権限で書き込む）ため、操作する利用者が権限を失う場合の検査はできない。自分が管理を持たない承継元へ変えないよう注意すること。");
        }
        else if (operatorAccess is null)
        {
            notices.Add("操作用の利用者が、このテナントに見つからないため、その利用者が権限を失う場合の検査はできない。");
        }

        return parsed.Action == Disconnect
            ? PlanDisconnect(parsed, environment, notices)
            : PlanReconnect(parsed, environment, notices);
    }

    public async Task<WriteResult> ExecuteAsync(WriteExecuteContext context, WritePlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(plan);
        using var document = JsonDocument.Parse(plan.RequestJson);
        var root = document.RootElement;
        var siteId = root.GetProperty("siteId").GetInt64();
        var action = root.GetProperty("action").GetString();
        SiteApiModel patch;
        if (action == Disconnect)
        {
            var permissions = root.GetProperty("permissions").EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();
            var grants = permissions.Select(PermissionGrant.FromWire).ToList();

            // 空の配列は、200 で全権限を消す。管理側の行が無い置き換えは、500 で拒否される。決して渡さない（計画で止まっているはずだが、二重に守る）
            if (grants.Count == 0 || grants.Any(g => g is null) || !grants.Any(g => (g!.Bits & (SitePermissionPlanner.ManageSite | SitePermissionPlanner.ManagePermission)) == (SitePermissionPlanner.ManageSite | SitePermissionPlanner.ManagePermission)))
            {
                return new WriteResult(WriteFailure.InvalidRequest, null, "複製する権限の一覧が空、または不正なため、実行しなかった。");
            }

            // 切断は、1 回の更新で、InheritPermission（自分）と Permissions（全体）の両方を渡す
            patch = new SiteApiModel { InheritPermission = siteId, Permissions = permissions };
        }
        else if (action == Reconnect)
        {
            var holderId = root.GetProperty("holderId").GetInt64();
            if (holderId <= 0 || holderId == siteId)
            {
                return new WriteResult(WriteFailure.InvalidRequest, null, "承継元のサイトが不正なため、実行しなかった。");
            }

            // 復活は、InheritPermission だけを渡す（Permissions は渡さない）
            patch = new SiteApiModel { InheritPermission = holderId };
        }
        else
        {
            return new WriteResult(WriteFailure.InvalidRequest, null, "操作の種類が不正なため、実行しなかった。");
        }

        var result = await context.Client.UpdateSiteAsync(context.Credential, siteId, patch, cancellationToken).ConfigureAwait(false);
        if (result.Failure == WriteFailure.Rejected && WriteMessages.IsNoneMessage(result.ServerMessage))
        {
            return result with { Message = "Pleasanter が承継の変更を拒否した（原因の説明は返されなかった）。操作用の利用者の権限、または複製する権限の管理側の行を確認すること。" };
        }

        if (result.Failure == WriteFailure.Forbidden)
        {
            return result with { Message = "Pleasanter の権限が足りないため、拒否された。承継を変えるには、操作する利用者に、このサイトの「サイトの管理」と「権限の管理」の両方が要る。" };
        }

        return result;
    }

    // ---- 切断 -----------------------------------------------------------

    private static WritePlan PlanDisconnect(ParsedRequest request, Environment env, List<string> notices)
    {
        var site = env.Site;
        var blockers = new List<string>();
        if (env.CurrentHolder == site.SiteId)
        {
            return Blocked(request, "このサイトは、すでに独自の権限を持っている（承継していない）。切断するものがない。", site.Title);
        }

        var holderExists = env.ById.ContainsKey(env.CurrentHolder);
        var holderRows = env.RowsOf(env.CurrentHolder);
        var holderGrants = SitePermissionPlanner.FromRows(holderRows, out var unreadable);
        IReadOnlyList<PermissionGrant> after;
        if (request.Mode == ModeOperatorOnly)
        {
            if (env.OperatorAccess is null)
            {
                blockers.Add("操作用の利用者を特定できないため、「操作用の利用者だけにする」は選べない。承継元の権限を複製すること。");
                after = [];
            }
            else
            {
                after = [new PermissionGrant(new PermissionPrincipal(PermissionPrincipalKind.User, env.OperatorAccess.User.UserId), OperatorBits)];
                notices.Add($"権限の行は、操作用の利用者（{env.OperatorAccess.User.LoginId}）の 1 行（全権限）だけになる。ほかの利用者・グループ・組織は、権限の行を持たなくなる。あとから、権限の編集で追加すること。");
            }
        }
        else
        {
            if (!holderExists)
            {
                blockers.Add($"承継元（ID {env.CurrentHolder}）のサイトが見つからないため、権限を複製できない。");
            }

            if (unreadable > 0)
            {
                blockers.Add($"承継元に、相手を解釈できない権限の行が {unreadable} 件ある。複製すると失われるため、実行できない。");
            }

            after = holderGrants;
        }

        blockers.AddRange(SitePermissionPlanner.Validate(holderGrants, after, env.OperatorAccess));

        var holderLabel = env.Label(env.CurrentHolder);
        var changes = new List<WriteChange>
        {
            new(site.Title, site.SiteId, "承継元", holderLabel, "このサイト自身（独自の権限）"),
        };
        changes.AddRange(after.Select(g => new WriteChange(site.Title, site.SiteId, FieldOf(env.Names, g), null, Bits(g.Bits))));

        notices.Add($"切断すると、承継元（{holderLabel}）の権限の変更は、このサイトに反映されなくなる。");
        var own = env.RowsOf(site.SiteId);
        if (own.Count > 0)
        {
            notices.Add($"このサイト自身に、使われていない権限の行が {own.Count} 件残っている。切断と同時に、上の権限へ置き換えられ、これらの行は消える。");
            if (request.Mode == ModeCopy)
            {
                notices.AddRange(DiffNotices(env, own, SitePermissionPlanner.ToRows(site.SiteId, after), "使われていない自身の行", "複製される行"));
            }
        }

        var sameHolder = Descendants(env.Sites, site.SiteId).Where(id => env.HolderOf.GetValueOrDefault(id, id) == env.CurrentHolder).Select(id => env.ById[id].Title).ToList();
        if (sameHolder.Count > 0)
        {
            notices.Add($"このサイトの子孫のうち、同じ承継元を指すサイトが {sameHolder.Count} 件ある（{Sample(sameHolder)}）。切断しても、これらの承継元は変わらず、引き続き{holderLabel}の権限に従う。このサイトの権限は、これらには及ばない。");
        }

        var others = env.Sites.Count(s => s.SiteId != site.SiteId && s.SiteId != env.CurrentHolder && env.HolderOf.GetValueOrDefault(s.SiteId, s.SiteId) == env.CurrentHolder) - sameHolder.Count;
        if (others > 0)
        {
            notices.Add($"同じ承継元を指す、子孫以外のサイトが {others} 件ある。これらは変わらない。");
        }

        notices.AddRange(ReadNotices(env, SitePermissionPlanner.ToRows(site.SiteId, holderGrants), SitePermissionPlanner.ToRows(site.SiteId, after), request.Mode == ModeCopy));

        var requestJson = JsonSerializer.Serialize(new
        {
            siteId = site.SiteId,
            action = Disconnect,
            mode = request.Mode,
            holderId = env.CurrentHolder,
            permissions = after.Select(g => g.ToWire()).ToList(),
        });
        var summary = request.Mode == ModeOperatorOnly
            ? $"サイト「{site.Title}」の権限の承継を切断する（権限は、操作用の利用者だけ）"
            : $"サイト「{site.Title}」の権限の承継を切断する（承継元の権限を複製）";
        return new WritePlan(OperationKey, summary, [site.SiteId], changes, notices, blockers, requestJson);
    }

    // ---- 復活 -----------------------------------------------------------

    private static WritePlan PlanReconnect(ParsedRequest request, Environment env, List<string> notices)
    {
        var site = env.Site;
        var holderId = request.HolderId;
        var blockers = new List<string>();
        if (holderId == site.SiteId)
        {
            return Blocked(request, "自分自身は、承継元に指定できない（自分を指すのは、独自の権限である）。", site.Title);
        }

        if (!env.ById.TryGetValue(holderId, out var holder))
        {
            return Blocked(request, $"承継元のサイト（ID {holderId}）が見つからない。削除されたか、このテナントのサイトではない。", site.Title);
        }

        if (holderId == env.CurrentHolder)
        {
            return Blocked(request, "すでに、そのサイトを承継元にしている（変更がない）。", site.Title);
        }

        var holderOfTarget = env.HolderOf.GetValueOrDefault(holderId, holderId);
        if (holderOfTarget != holderId)
        {
            blockers.Add($"サイト「{holder.Title}」は、ID {holderOfTarget} のサイトの権限を承継していて、自身の権限としては使われていない。承継元には、独自の権限を持つサイトを指定すること（承継は連鎖しない）。");
        }

        var targetGrants = SitePermissionPlanner.FromRows(env.RowsOf(holderId), out var unreadable);
        if (unreadable > 0)
        {
            notices.Add($"承継元の権限に、相手を解釈できない行が {unreadable} 件ある。これらの行の相手の利用者の読み取りの可否は、判定できない場合がある。");
        }

        var currentGrants = SitePermissionPlanner.FromRows(env.RowsOf(env.CurrentHolder), out _);
        if (targetGrants.Count == 0)
        {
            blockers.Add($"承継元（サイト「{holder.Title}」）に権限の行が 1 つも無い。復活すると、だれもこのサイトにアクセスできなくなるため、実行できない。");
        }
        else
        {
            if (!targetGrants.Any(g => (g.Bits & (SitePermissionPlanner.ManageSite | SitePermissionPlanner.ManagePermission)) == (SitePermissionPlanner.ManageSite | SitePermissionPlanner.ManagePermission)))
            {
                notices.Add("承継元に、サイト管理と権限管理の両方を持つ行が無い。復活すると、このサイトの権限は、アプリからも Pleasanter の画面からも、編集できなくなる場合がある。");
            }

            if (env.OperatorAccess is not null)
            {
                var needed = SitePermissionPlanner.ManageSite | SitePermissionPlanner.ManagePermission;
                var bits = env.OperatorAccess.BitsOf(targetGrants);
                var lost = SitePermissionPlanner.Validate(currentGrants, targetGrants, env.OperatorAccess).Where(b => b.Contains("操作用の利用者", StringComparison.Ordinal)).ToList();
                if (lost.Count > 0)
                {
                    blockers.AddRange(lost);
                }
                else if ((bits & needed) != needed)
                {
                    blockers.Add($"操作用の利用者（{env.OperatorAccess.User.LoginId}）が、承継先（サイト「{holder.Title}」）で、サイト管理と権限管理の両方を持たない。承継を変えると、以後この操作を自分では戻せなくなる（Pleasanter は、変更後の承継先での権限を検査しないため、アプリ側で止める）。");
                }
            }
        }

        var currentLabel = env.CurrentHolder == site.SiteId ? "このサイト自身（独自の権限）" : env.Label(env.CurrentHolder);
        var holderLabel = env.Label(holderId);
        var changes = new List<WriteChange> { new(site.Title, site.SiteId, "承継元", currentLabel, holderLabel) };
        if (env.CurrentHolder == site.SiteId)
        {
            notices.Add("復活すると、このサイト自身の権限の行は、使われなくなる（DB には残る。承継元の権限に従う）。あとで切断すると、新たに権限を指定することになる。");
        }
        else
        {
            notices.Add($"承継元を、{env.Label(env.CurrentHolder)} から {holderLabel} へ変える。このサイト自身の権限の行は、使われない（DB には残る）。");
        }

        var dependents = InheritImpact.Children(env.Sites, env.HolderOf, site.SiteId).Select(s => s.Title).ToList();
        if (dependents.Count > 0)
        {
            notices.Add($"このサイトを承継元にしているサイトが {dependents.Count} 件ある（{Sample(dependents)}）。これらの承継元は変わらず、引き続き、このサイト自身の権限の行に従う（復活すると、その行は、このサイトでは使われず、アプリからも編集できなくなる）。必要なら、これらも、同じ承継元へ付け替えること。");
        }

        var sameHolder = Descendants(env.Sites, site.SiteId).Where(id => env.HolderOf.GetValueOrDefault(id, id) == env.CurrentHolder && env.CurrentHolder != site.SiteId).Select(id => env.ById[id].Title).ToList();
        if (sameHolder.Count > 0)
        {
            notices.Add($"このサイトの子孫のうち、同じ承継元（{env.Label(env.CurrentHolder)}）を指すサイトが {sameHolder.Count} 件ある。これらの承継元は変わらない。");
        }

        notices.AddRange(DiffNotices(env, SitePermissionPlanner.ToRows(site.SiteId, currentGrants), SitePermissionPlanner.ToRows(site.SiteId, targetGrants), "現在の実効の権限", "新しい承継元の権限"));
        notices.AddRange(ReadNotices(env, SitePermissionPlanner.ToRows(site.SiteId, currentGrants), SitePermissionPlanner.ToRows(site.SiteId, targetGrants), false));

        var requestJson = JsonSerializer.Serialize(new
        {
            siteId = site.SiteId,
            action = Reconnect,
            holderId,
            currentHolderId = env.CurrentHolder,
            holderPermissions = targetGrants.Select(g => g.ToWire()).ToList(),
        });
        var summary = $"サイト「{site.Title}」の権限を、サイト「{holder.Title}」の承継に戻す（承継元を復活する）";
        return new WritePlan(OperationKey, summary, [site.SiteId], changes, notices, blockers, requestJson);
    }

    // ---- 部品 -----------------------------------------------------------

    private static Dictionary<long, long> HolderMap(IReadOnlyList<SiteInheritance> inheritances)
    {
        var map = new Dictionary<long, long>();
        foreach (var i in inheritances)
        {
            map[i.SiteId] = i.InheritPermission;
        }

        return map;
    }

    /// <summary>親子（<c>ParentId</c>）をたどった子孫（自分を含まない）。輪になっていても、止まる。</summary>
    internal static List<long> Descendants(IReadOnlyList<SiteNode> sites, long siteId)
    {
        var children = sites.ToLookup(s => s.ParentId, s => s.SiteId);
        var result = new List<long>();
        var seen = new HashSet<long> { siteId };
        var queue = new Queue<long>([siteId]);
        while (queue.Count > 0)
        {
            foreach (var child in children[queue.Dequeue()].Order())
            {
                if (seen.Add(child))
                {
                    result.Add(child);
                    queue.Enqueue(child);
                }
            }
        }

        return result;
    }

    private static string FieldOf(PrincipalNames names, PermissionGrant grant)
    {
        var d = names.Describe(SitePermissionPlanner.ToRow(0, grant));
        return $"複製される権限 {d.Kind}: {d.Name}";
    }

    private static string Bits(long bits) => $"{PermissionBits.Describe(bits)} [{bits.ToString(CultureInfo.InvariantCulture)}]";

    private static string Sample(List<string> items) =>
        string.Join("、", items.Take(Listed)) + (items.Count > Listed ? $" ほか {items.Count - Listed} 件" : string.Empty);

    /// <summary>権限の行の違い（相手ごと）。レイヤー「権限の差分」と同じ計算（<see cref="PermissionDiff"/>）。</summary>
    private static IEnumerable<string> DiffNotices(Environment env, IReadOnlyList<PermissionRow> left, IReadOnlyList<PermissionRow> right, string leftName, string rightName)
    {
        var comparison = PermissionDiff.Compare(left, right);
        var lines = PermissionDiff.Lines(comparison, env.Names, leftName, rightName);
        foreach (var line in lines.Take(Listed + 1))
        {
            yield return line.Label == "違い" ? $"{leftName}と{rightName}の違い: {line.Value}" : $"　{line.Label}: {line.Value}";
        }

        if (lines.Count > Listed + 1)
        {
            yield return $"違いの行は、ほか {lines.Count - Listed - 1} 件ある。";
        }
    }

    /// <summary>
    /// 影響を受ける利用者の読み取りの可否の変化（変更前後を、利用者のアクセスの規則で計算する）。決められない利用者は、断定しない。
    /// </summary>
    private static IEnumerable<string> ReadNotices(Environment env, IReadOnlyList<PermissionRow> before, IReadOnlyList<PermissionRow> after, bool expectUnchanged)
    {
        var change = PermissionDiff.ReaderChanges(before, after, env.Users, env.Depts, env.Groups, env.Members);
        var lost = change.Lost.Select(u => $"{u.Name}（{u.LoginId}）").ToList();
        var gained = change.Gained.Select(u => $"{u.Name}（{u.LoginId}）").ToList();
        var undecidable = change.Undecidable;

        if (lost.Count > 0)
        {
            yield return $"読み取りができなくなる利用者: {lost.Count} 人（{Sample(lost).Replace("件", "人", StringComparison.Ordinal)}）";
        }

        if (gained.Count > 0)
        {
            yield return $"読み取りができるようになる利用者: {gained.Count} 人（{Sample(gained).Replace("件", "人", StringComparison.Ordinal)}）";
        }

        if (lost.Count == 0 && gained.Count == 0)
        {
            yield return expectUnchanged
                ? "権限を複製するため、有効な利用者の、このサイトの読み取りの可否は変わらない。"
                : "有効な利用者の、このサイトの読み取りの可否は変わらない。";
        }

        if (undecidable > 0)
        {
            yield return $"相手を解決できない権限の行があり、{undecidable} 人の読み取りの可否は、変化を判定できない。";
        }
    }

    private static WritePlan Blocked(ParsedRequest request, string reason, string? title = null)
    {
        var what = request.Action == Disconnect ? "権限の承継を切断する" : "権限の承継を復活する";
        return new WritePlan(
            OperationKey,
            title is null ? $"サイトの{what}" : $"サイト「{title}」の{what}",
            [request.SiteId],
            [],
            [],
            [reason],
            JsonSerializer.Serialize(new { siteId = request.SiteId, action = request.Action, mode = request.Mode, holderId = request.HolderId }));
    }

    private static ParsedRequest ParseRequest(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("siteId", out var siteProperty) || siteProperty.ValueKind != JsonValueKind.Number || !siteProperty.TryGetInt64(out var siteId) || siteId <= 0)
        {
            throw new ArgumentException("サイト ID が指定されていない、または不正である。");
        }

        var action = request.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        if (action is not (Disconnect or Reconnect))
        {
            throw new ArgumentException("操作の種類（action）は、disconnect（切断）か reconnect（復活）で指定する。");
        }

        if (action == Disconnect)
        {
            var mode = request.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : ModeCopy;
            return mode is ModeCopy or ModeOperatorOnly
                ? new ParsedRequest(siteId, Disconnect, mode, 0)
                : throw new ArgumentException("複製の方式（mode）は、copy（承継元の権限を複製）か operator-only（操作用の利用者だけ）で指定する。");
        }

        return request.TryGetProperty("holderId", out var h) && h.ValueKind == JsonValueKind.Number && h.TryGetInt64(out var holderId) && holderId > 0
            ? new ParsedRequest(siteId, Reconnect, null, holderId)
            : throw new ArgumentException("承継元のサイト ID（holderId）が指定されていない、または不正である。");
    }

    private sealed record ParsedRequest(long SiteId, string Action, string? Mode, long HolderId);

    private sealed record Environment(
        SiteNode Site,
        IReadOnlyList<SiteNode> Sites,
        Dictionary<long, SiteNode> ById,
        Dictionary<long, long> HolderOf,
        long CurrentHolder,
        IReadOnlyList<PermissionRow> AllRows,
        IReadOnlyList<DeptInfo> Depts,
        IReadOnlyList<GroupInfo> Groups,
        IReadOnlyList<UserInfo> Users,
        IReadOnlyList<GroupMember> Members,
        OperatorAccess? OperatorAccess,
        PrincipalNames Names)
    {
        public List<PermissionRow> RowsOf(long siteId) => [.. AllRows.Where(r => r.ReferenceId == siteId)];

        public string Label(long siteId) =>
            ById.TryGetValue(siteId, out var s) ? $"{s.Title}（ID {siteId.ToString(CultureInfo.InvariantCulture)}）" : $"見つからないサイト（ID {siteId.ToString(CultureInfo.InvariantCulture)}）";
    }
}

/// <summary>画面のための、サイトの承継の現状。</summary>
/// <param name="SiteId">対象のサイト。</param>
/// <param name="Title">対象のサイトの名前。</param>
/// <param name="HolderId">現在の承継元（自分なら独自の権限）。</param>
/// <param name="HolderTitle">承継元の名前（承継していない、または見つからなければ <c>null</c>）。</param>
/// <param name="Inherits">承継しているか。</param>
/// <param name="HolderMissing">承継元が見つからないか。</param>
/// <param name="Candidates">承継元に指定できるサイト（独自の権限を持つサイト）。</param>
/// <param name="SameHolderDescendants">子孫のうち、同じ承継元を指すサイト。</param>
/// <param name="Dependents">このサイトを承継元にしているサイト。</param>
public sealed record InheritView(
    long SiteId,
    string Title,
    long HolderId,
    string? HolderTitle,
    bool Inherits,
    bool HolderMissing,
    IReadOnlyList<InheritSite> Candidates,
    IReadOnlyList<InheritSite> SameHolderDescendants,
    IReadOnlyList<InheritSite> Dependents);

/// <summary>サイトの ID と名前。</summary>
public sealed record InheritSite(long Id, string Title);
