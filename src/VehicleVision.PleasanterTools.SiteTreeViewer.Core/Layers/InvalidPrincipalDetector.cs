namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>権限の行が指す相手の種類。</summary>
public enum PrincipalKind
{
    User,
    Group,
    Dept,

    /// <summary>組織・グループ・利用者のいずれも指定されていない行。</summary>
    None,
}

/// <summary>権限の行が指す相手の状態（問題のあるものだけ）。</summary>
public enum InvalidState
{
    /// <summary>相手が、このテナントに存在しない（削除済み・別のテナントを含む）。</summary>
    Missing,

    /// <summary>相手は存在するが、無効（<c>Disabled</c>）になっている。</summary>
    Disabled,

    /// <summary>相手が、どれも指定されていない（<c>DeptId</c>・<c>GroupId</c>・<c>UserId</c> がすべて 0 など）。</summary>
    NoTarget,
}

/// <summary>問題のある権限の 1 行。<paramref name="Name"/> は、相手が存在するとき（無効のとき）だけ取れる。</summary>
public sealed record InvalidPermission(
    long SiteId,
    PrincipalKind Kind,
    int PrincipalId,
    InvalidState State,
    string? Name,
    long PermissionType);

/// <summary>
/// 権限が指す、無効・存在しない組織・グループ・利用者の検出（純粋な関数。DB にも画面にも依存しない）。
/// 定義は <c>_documents/無効な権限の対象.md</c>。
/// </summary>
/// <remarks>
/// 見る行は、サイトの権限の行（<c>Permissions.ReferenceId</c> がサイトのもの。レコード単位は呼び出し側で除かれている）。
/// 行の <c>DeptId</c>・<c>GroupId</c>・<c>UserId</c> は、0 より大きいものを、それぞれ独立に確かめる
/// （Pleasanter は、列ごとに独立に照合する。通常の行は 1 つだけが入る）。
/// <c>UserId = -1</c>（全ユーザー）は、特別値であって、問題としない。
/// </remarks>
public static class InvalidPrincipalDetector
{
    public static IReadOnlyList<InvalidPermission> Detect(
        IEnumerable<PermissionRow> rows,
        IEnumerable<DeptInfo> depts,
        IEnumerable<GroupInfo> groups,
        IEnumerable<UserInfo> users)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var deptById = depts.GroupBy(d => d.DeptId).ToDictionary(g => g.Key, g => g.First());
        var groupById = groups.GroupBy(g => g.GroupId).ToDictionary(g => g.Key, g => g.First());
        var userById = users.GroupBy(u => u.UserId).ToDictionary(g => g.Key, g => g.First());
        var found = new List<InvalidPermission>();
        foreach (var row in rows)
        {
            var checkedAny = row.UserId == -1;
            if (row.UserId > 0)
            {
                checkedAny = true;
                if (!userById.TryGetValue(row.UserId, out var user))
                {
                    found.Add(new InvalidPermission(row.ReferenceId, PrincipalKind.User, row.UserId, InvalidState.Missing, null, row.PermissionType));
                }
                else if (user.Disabled)
                {
                    found.Add(new InvalidPermission(row.ReferenceId, PrincipalKind.User, row.UserId, InvalidState.Disabled, $"{user.Name}（{user.LoginId}）", row.PermissionType));
                }
            }

            if (row.GroupId > 0)
            {
                checkedAny = true;
                if (!groupById.TryGetValue(row.GroupId, out var group))
                {
                    found.Add(new InvalidPermission(row.ReferenceId, PrincipalKind.Group, row.GroupId, InvalidState.Missing, null, row.PermissionType));
                }
                else if (group.Disabled)
                {
                    found.Add(new InvalidPermission(row.ReferenceId, PrincipalKind.Group, row.GroupId, InvalidState.Disabled, group.GroupName, row.PermissionType));
                }
            }

            if (row.DeptId > 0)
            {
                checkedAny = true;
                if (!deptById.TryGetValue(row.DeptId, out var dept))
                {
                    found.Add(new InvalidPermission(row.ReferenceId, PrincipalKind.Dept, row.DeptId, InvalidState.Missing, null, row.PermissionType));
                }
                else if (dept.Disabled)
                {
                    found.Add(new InvalidPermission(row.ReferenceId, PrincipalKind.Dept, row.DeptId, InvalidState.Disabled, dept.DeptName, row.PermissionType));
                }
            }

            if (!checkedAny)
            {
                // 3 つとも指定がない（UserId が 0 または -1 未満で、グループ・組織もない）行
                found.Add(new InvalidPermission(row.ReferenceId, PrincipalKind.None, 0, InvalidState.NoTarget, null, row.PermissionType));
            }
        }

        return found;
    }
}
