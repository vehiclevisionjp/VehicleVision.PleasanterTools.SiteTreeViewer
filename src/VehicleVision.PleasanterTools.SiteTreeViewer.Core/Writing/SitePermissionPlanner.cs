using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>権限の行の相手の種類。Pleasanter の <c>Permissions</c> の文字列の先頭（<c>User</c>・<c>Group</c>・<c>Dept</c>）に対応する。</summary>
public enum PermissionPrincipalKind
{
    /// <summary>利用者（ID が -1 なら全ユーザー）。</summary>
    User,

    /// <summary>グループ。</summary>
    Group,

    /// <summary>組織（部署）。</summary>
    Dept,
}

/// <summary>権限の行の相手（種類と ID）。同じ相手の行は、1 サイトに 1 つだけ。</summary>
public readonly record struct PermissionPrincipal(PermissionPrincipalKind Kind, int Id)
{
    /// <summary>Pleasanter の <c>Permissions</c> の先頭の語（<c>User</c>・<c>Group</c>・<c>Dept</c>）。</summary>
    public string WireName => Kind switch
    {
        PermissionPrincipalKind.User => "User",
        PermissionPrincipalKind.Group => "Group",
        _ => "Dept",
    };

    /// <summary>
    /// 権限の行（DB）から相手を求める。利用者（0 でない。-1 は全ユーザー）→ グループ → 組織の順。どれも無ければ <c>null</c>（解釈できない行）。
    /// </summary>
    public static PermissionPrincipal? Of(PermissionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.UserId != 0)
        {
            return row.UserId >= -1 ? new PermissionPrincipal(PermissionPrincipalKind.User, row.UserId) : null;
        }

        if (row.GroupId > 0)
        {
            return new PermissionPrincipal(PermissionPrincipalKind.Group, row.GroupId);
        }

        return row.DeptId > 0 ? new PermissionPrincipal(PermissionPrincipalKind.Dept, row.DeptId) : null;
    }

    /// <summary>種類の名前から作る（<c>user</c>・<c>group</c>・<c>dept</c>。大文字小文字は問わない）。不正なら <c>null</c>。</summary>
    public static PermissionPrincipal? Parse(string? type, int id)
    {
        PermissionPrincipalKind? kind = type?.ToLowerInvariant() switch
        {
            "user" => PermissionPrincipalKind.User,
            "group" => PermissionPrincipalKind.Group,
            "dept" => PermissionPrincipalKind.Dept,
            _ => null,
        };
        if (kind is null)
        {
            return null;
        }

        var valid = kind == PermissionPrincipalKind.User ? id == -1 || id > 0 : id > 0;
        return valid ? new PermissionPrincipal(kind.Value, id) : null;
    }
}

/// <summary>権限の 1 行（相手と、権限の種類のビットの和）。</summary>
public sealed record PermissionGrant(PermissionPrincipal Principal, long Bits)
{
    /// <summary>Pleasanter の API（<c>SiteApiModel.Permissions</c>）へ渡す 1 行（<c>User,5,511</c>・<c>Group,3,1</c>・<c>Dept,2,31</c>）。</summary>
    public string ToWire() => $"{Principal.WireName},{Principal.Id},{Bits}";

    /// <summary>
    /// <see cref="ToWire"/> の逆。3 つの要素でない・種類が違う・ID または数値が読めない・ビットが 1〜511 の外、のいずれかなら <c>null</c>
    /// （Pleasanter は、3 つの要素でない行を、黙って捨てるため、ここで厳しく見る）。
    /// </summary>
    public static PermissionGrant? FromWire(string? line)
    {
        var parts = line?.Split(',');
        if (parts is not { Length: 3 }
            || !int.TryParse(parts[1], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var id)
            || !long.TryParse(parts[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var bits))
        {
            return null;
        }

        var principal = parts[0] switch
        {
            "User" => PermissionPrincipal.Parse("user", id),
            "Group" => PermissionPrincipal.Parse("group", id),
            "Dept" => PermissionPrincipal.Parse("dept", id),
            _ => null,
        };
        return principal is { } p && SitePermissionPlanner.IsValidBits(bits) ? new PermissionGrant(p, bits) : null;
    }
}

/// <summary>権限の差分の要求。追加・削除・変更のどれも、相手は 1 度しか現れない（現れれば <see cref="ArgumentException"/>）。</summary>
/// <param name="Add">追加する行（まだ無い相手）。</param>
/// <param name="Remove">削除する相手（今ある相手）。</param>
/// <param name="Change">権限の種類を変える行（今ある相手。新しいビット）。</param>
public sealed record PermissionEdit(
    IReadOnlyList<PermissionGrant> Add,
    IReadOnlyList<PermissionPrincipal> Remove,
    IReadOnlyList<PermissionGrant> Change);

/// <summary>変更される 1 行（変更前後）。</summary>
public sealed record PermissionChange(PermissionGrant Before, PermissionGrant After);

/// <summary>
/// 差分を反映した結果。<see cref="After"/> が、<b>Pleasanter へ渡す全体</b>（<c>Permissions</c> は完全置き換えのため）。
/// <see cref="Blockers"/> が 1 つでもあれば、渡してはならない。
/// </summary>
/// <param name="Before">反映前の全体（並びはそのまま）。</param>
/// <param name="After">反映後の全体（元の行の並びを保ち、追加は末尾。決定的）。</param>
/// <param name="Added">追加される行。</param>
/// <param name="Removed">削除される行（削除前の値）。</param>
/// <param name="Changed">変更される行。</param>
/// <param name="Blockers">実行を止める理由（利用者向け。書き言葉）。</param>
public sealed record PermissionPlanResult(
    IReadOnlyList<PermissionGrant> Before,
    IReadOnlyList<PermissionGrant> After,
    IReadOnlyList<PermissionGrant> Added,
    IReadOnlyList<PermissionGrant> Removed,
    IReadOnlyList<PermissionChange> Changed,
    IReadOnlyList<string> Blockers)
{
    /// <summary>変更が 1 つも無いか。</summary>
    public bool IsEmpty => Added.Count == 0 && Removed.Count == 0 && Changed.Count == 0;
}

/// <summary>
/// 操作する利用者が、権限の行の集まりから受ける実効の権限（本人・所属組織・所属グループ・全ユーザーの行の和）。
/// 利用者のアクセスの仕組み（<see cref="AccessEvaluator"/>）と同じ規則で求める。特権ユーザー（Pleasanter の設定ファイルにあり、DB には無い）は、行に依らないため扱えない。
/// </summary>
public sealed class OperatorAccess
{
    private readonly AccessEvaluator _evaluator;

    private OperatorAccess(UserInfo user, AccessEvaluator evaluator)
    {
        User = user;
        _evaluator = evaluator;
    }

    /// <summary>操作する利用者。</summary>
    public UserInfo User { get; }

    /// <summary>
    /// ログイン ID（大文字小文字を問わない）で利用者を探して作る。見つからなければ <c>null</c>。
    /// </summary>
    public static OperatorAccess? Find(
        string? loginId,
        IEnumerable<UserInfo> users,
        IEnumerable<DeptInfo> depts,
        IEnumerable<GroupInfo> groups,
        IEnumerable<GroupMember> members)
    {
        ArgumentNullException.ThrowIfNull(users);
        if (string.IsNullOrWhiteSpace(loginId))
        {
            return null;
        }

        var user = users.FirstOrDefault(u => string.Equals(u.LoginId, loginId, StringComparison.OrdinalIgnoreCase));
        return user is null ? null : new OperatorAccess(user, new AccessEvaluator(user, depts, groups, members));
    }

    /// <summary>行の集まりから、この利用者が受ける権限のビット。</summary>
    public long BitsOf(IEnumerable<PermissionGrant> grants)
    {
        ArgumentNullException.ThrowIfNull(grants);
        return _evaluator.Evaluate(grants.Select(g => SitePermissionPlanner.ToRow(0, g))).Bits;
    }
}

/// <summary>
/// サイトの権限の差分を作り、検証する部品（操作の外に出してある。<b>承継の切断・復活（#35）が、複製した権限の検証に使う</b>）。
/// 純粋な関数だけで、DB・Pleasanter には触れない。Pleasanter の <c>Permissions</c> は<b>完全置き換え</b>のため、結果は常に全体で返す。
/// </summary>
/// <remarks>
/// 検証（<see cref="Validate"/>）の規則は、実機で確かめた Pleasanter の挙動に基づく。
/// <list type="bullet">
/// <item>結果が空 → 200 で全権限が消え、誰もアクセスできなくなる。<b>空の配列は、決して渡さない</b>。</item>
/// <item>サイト管理（128）と権限管理（256）の<b>両方</b>を持つ行が 1 つも無い → 500（<c>Message</c> が <c>None</c>）で拒否される（実機で、128 だけ・256 だけ・別々の行に分けた場合も拒否、384 以上の 1 行なら成功。本体の <c>CheckManagePermission</c> が、1 行に 2 つのフラグを要求する）。</item>
/// <item>操作する利用者が、サイト管理・権限管理を失う → 以降、自分では戻せない（締め出し）。</item>
/// </list>
/// </remarks>
public static class SitePermissionPlanner
{
    /// <summary>利用者の入力で使える権限のビットの範囲（Read=1 〜 ManagePermission=256 の組み合わせ）。</summary>
    public const long AllowedBitsMask = 511;

    /// <summary>サイト管理（128）。</summary>
    public const long ManageSite = 128;

    /// <summary>権限管理（256）。</summary>
    public const long ManagePermission = 256;

    /// <summary>入力されたビットが、1〜511 の範囲か（0・負・範囲外のビットは、不正）。</summary>
    public static bool IsValidBits(long bits) => bits is > 0 and <= AllowedBitsMask;

    /// <summary>DB の権限の行から、全体を作る。解釈できない行（相手が決まらない）は <paramref name="unreadable"/> へ数える。</summary>
    public static IReadOnlyList<PermissionGrant> FromRows(IEnumerable<PermissionRow> rows, out int unreadable)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var result = new List<PermissionGrant>();
        var seen = new HashSet<PermissionPrincipal>();
        unreadable = 0;
        foreach (var row in rows)
        {
            if (PermissionPrincipal.Of(row) is not { } principal)
            {
                unreadable++;
                continue;
            }

            if (seen.Add(principal))
            {
                result.Add(new PermissionGrant(principal, row.PermissionType));
            }
            else
            {
                // 同じ相手の行が 2 つ在る（通常は無い）。実効は OR なので、1 行にまとめる
                var index = result.FindIndex(g => g.Principal == principal);
                result[index] = result[index] with { Bits = result[index].Bits | row.PermissionType };
            }
        }

        return result;
    }

    /// <summary>全体を、<see cref="PermissionRow"/>（利用者のアクセスの評価に渡す形）へ。</summary>
    internal static PermissionRow ToRow(long referenceId, PermissionGrant grant) => grant.Principal.Kind switch
    {
        PermissionPrincipalKind.User => new PermissionRow(referenceId, 0, 0, grant.Principal.Id, grant.Bits),
        PermissionPrincipalKind.Group => new PermissionRow(referenceId, 0, grant.Principal.Id, 0, grant.Bits),
        _ => new PermissionRow(referenceId, grant.Principal.Id, 0, 0, grant.Bits),
    };

    /// <summary>全体を、利用者のアクセスの評価に渡す形の行へ（<paramref name="referenceId"/> はサイト ID）。</summary>
    public static IReadOnlyList<PermissionRow> ToRows(long referenceId, IEnumerable<PermissionGrant> grants)
    {
        ArgumentNullException.ThrowIfNull(grants);
        return [.. grants.Select(g => ToRow(referenceId, g))];
    }

    /// <summary>全体を、Pleasanter の API へ渡す文字列の配列にする。<b>空なら例外</b>（空の置き換えは、全権限の削除になる）。</summary>
    public static IReadOnlyList<string> ToWire(IReadOnlyList<PermissionGrant> grants)
    {
        ArgumentNullException.ThrowIfNull(grants);
        if (grants.Count == 0)
        {
            throw new InvalidOperationException("An empty permission list must never be sent (it removes every permission).");
        }

        return [.. grants.Select(g => g.ToWire())];
    }

    /// <summary>
    /// 現在の全体に、差分を反映する。形式・重複・存在（追加が既に在る、削除・変更が無い）の検査を行い、<see cref="Validate"/> の結果も合わせる。
    /// 差分の要素が、1 つの相手に複数回現れる、または追加と削除と変更が重なる場合は、<see cref="ArgumentException"/>。
    /// </summary>
    /// <param name="current">現在の全体（DB から読んだもの）。</param>
    /// <param name="edit">差分。</param>
    /// <param name="operatorAccess">操作する利用者（締め出しの検査。<c>null</c> なら、この検査は行わない）。</param>
    public static PermissionPlanResult Apply(IReadOnlyList<PermissionGrant> current, PermissionEdit edit, OperatorAccess? operatorAccess = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(edit);
        var blockers = new List<string>();
        var touched = new HashSet<PermissionPrincipal>();
        foreach (var principal in edit.Add.Select(g => g.Principal).Concat(edit.Remove).Concat(edit.Change.Select(g => g.Principal)))
        {
            if (!touched.Add(principal))
            {
                throw new ArgumentException($"The principal {principal.WireName},{principal.Id} appears more than once in the change request.");
            }
        }

        foreach (var grant in edit.Add.Concat(edit.Change))
        {
            if (!IsValidBits(grant.Bits))
            {
                blockers.Add($"権限の種類が不正である（{grant.Principal.WireName},{grant.Principal.Id}）。1 以上 511 以下の和で指定する。");
            }
        }

        var existing = current.ToDictionary(g => g.Principal);
        foreach (var dup in edit.Add.Where(g => existing.ContainsKey(g.Principal)))
        {
            blockers.Add($"すでに権限の行がある相手は追加できない（{dup.Principal.WireName},{dup.Principal.Id}）。変更として指定すること。");
        }

        foreach (var principal in edit.Remove.Where(p => !existing.ContainsKey(p)))
        {
            blockers.Add($"削除する権限の行がない（{principal.WireName},{principal.Id}）。ほかの操作で、すでに変更された可能性がある。");
        }

        foreach (var changed in edit.Change.Where(g => !existing.ContainsKey(g.Principal)))
        {
            blockers.Add($"変更する権限の行がない（{changed.Principal.WireName},{changed.Principal.Id}）。ほかの操作で、すでに変更された可能性がある。");
        }

        var removeSet = edit.Remove.ToHashSet();
        var changeMap = edit.Change.ToDictionary(g => g.Principal, g => g.Bits);
        var after = new List<PermissionGrant>();
        var removed = new List<PermissionGrant>();
        var changes = new List<PermissionChange>();
        foreach (var grant in current)
        {
            if (removeSet.Contains(grant.Principal))
            {
                removed.Add(grant);
            }
            else if (changeMap.TryGetValue(grant.Principal, out var bits))
            {
                var next = grant with { Bits = bits };
                if (next.Bits != grant.Bits)
                {
                    changes.Add(new PermissionChange(grant, next));
                }

                after.Add(next);
            }
            else
            {
                after.Add(grant);
            }
        }

        var added = edit.Add.Where(g => !existing.ContainsKey(g.Principal)).ToList();
        after.AddRange(added);

        blockers.AddRange(Validate(current, after, operatorAccess));
        return new PermissionPlanResult(current, after, added, removed, changes, blockers);
    }

    /// <summary>
    /// 反映後の全体を検証する（空・管理側の権限が残らない・操作する利用者の締め出し）。理由の一覧（空なら、渡してよい）。
    /// 承継の切断（承継元の行を複製して、独自の権限にする）の検証にも使う（<paramref name="before"/> は、切断前に実効だった行）。
    /// </summary>
    /// <param name="before">反映前に、操作する利用者へ効いていた行（締め出しの比較に使う）。</param>
    /// <param name="after">反映後の全体。</param>
    /// <param name="operatorAccess">操作する利用者。<c>null</c> なら、締め出しの検査は行わない。</param>
    public static IReadOnlyList<string> Validate(IReadOnlyList<PermissionGrant> before, IReadOnlyList<PermissionGrant> after, OperatorAccess? operatorAccess = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var blockers = new List<string>();
        if (after.Count == 0)
        {
            blockers.Add("権限の行が 1 つも残らない。権限をすべて消すと、だれもこのサイトにアクセスできなくなり、アプリからは戻せないため、実行できない。");
            return blockers;
        }

        if (!after.Any(g => (g.Bits & (ManageSite | ManagePermission)) == (ManageSite | ManagePermission)))
        {
            blockers.Add("サイト管理と権限管理の両方を持つ行が 1 つも残らない。Pleasanter が拒否するため、実行できない。");
        }

        if (operatorAccess is not null)
        {
            var was = operatorAccess.BitsOf(before);
            var will = operatorAccess.BitsOf(after);
            var lost = new List<string>();
            if ((was & ManageSite) != 0 && (will & ManageSite) == 0)
            {
                lost.Add("サイト管理");
            }

            if ((was & ManagePermission) != 0 && (will & ManagePermission) == 0)
            {
                lost.Add("権限管理");
            }

            if (lost.Count > 0)
            {
                blockers.Add($"操作用の利用者（{operatorAccess.User.LoginId}）が{string.Join("と", lost)}の権限を失い、以後この操作を自分では戻せなくなるため、実行できない。");
            }
        }

        return blockers;
    }
}
