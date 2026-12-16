namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>権限の行の相手（組織・グループ・ユーザー・全ユーザー）の名前と印。</summary>
internal sealed class PrincipalNames
{
    private readonly Dictionary<int, DeptInfo> _depts;
    private readonly Dictionary<int, GroupInfo> _groups;
    private readonly Dictionary<int, UserInfo> _users;

    public PrincipalNames(IEnumerable<DeptInfo> depts, IEnumerable<GroupInfo> groups, IEnumerable<UserInfo> users)
    {
        _depts = depts.ToDictionary(d => d.DeptId);
        _groups = groups.ToDictionary(g => g.GroupId);
        _users = users.ToDictionary(u => u.UserId);
    }

    /// <summary>種類の文言・アイコン・名前を返す。</summary>
    public (string Kind, string Icon, string Name) Describe(PermissionRow row)
    {
        if (row.UserId == -1)
        {
            return ("全ユーザー", "public", "すべてのユーザー");
        }

        if (row.UserId > 0)
        {
            return ("ユーザー", "person", _users.TryGetValue(row.UserId, out var user)
                ? $"{user.Name}（{user.LoginId}）{(user.Disabled ? " [無効]" : string.Empty)}"
                : $"不明なユーザー（ID {row.UserId}）");
        }

        if (row.GroupId > 0)
        {
            return ("グループ", "group", _groups.TryGetValue(row.GroupId, out var group)
                ? $"{group.GroupName}{(group.Disabled ? " [無効]" : string.Empty)}"
                : $"不明なグループ（ID {row.GroupId}）");
        }

        return ("組織", "apartment", _depts.TryGetValue(row.DeptId, out var dept)
            ? $"{dept.DeptName}{(dept.Disabled ? " [無効]" : string.Empty)}"
            : $"不明な組織（ID {row.DeptId}）");
    }

    /// <summary>書き出し用に、相手の種類・ID・名前・ログイン ID・状態を分けて返す（<see cref="Describe"/> は 1 つの文言にまとめる）。</summary>
    public (string Type, int Id, string Name, string? LoginId, string Status) Resolve(PermissionRow row)
    {
        if (row.UserId == -1)
        {
            return ("all", -1, "すべてのユーザー", null, "active");
        }

        if (row.UserId > 0)
        {
            return _users.TryGetValue(row.UserId, out var user)
                ? ("user", row.UserId, user.Name, user.LoginId, user.Disabled ? "disabled" : "active")
                : ("user", row.UserId, $"不明なユーザー（ID {row.UserId}）", null, "unknown");
        }

        if (row.GroupId > 0)
        {
            return _groups.TryGetValue(row.GroupId, out var group)
                ? ("group", row.GroupId, group.GroupName, null, group.Disabled ? "disabled" : "active")
                : ("group", row.GroupId, $"不明なグループ（ID {row.GroupId}）", null, "unknown");
        }

        return _depts.TryGetValue(row.DeptId, out var dept)
            ? ("dept", row.DeptId, dept.DeptName, null, dept.Disabled ? "disabled" : "active")
            : ("dept", row.DeptId, $"不明な組織（ID {row.DeptId}）", null, "unknown");
    }

    /// <summary>並び順（全ユーザー・組織・グループ・ユーザーの順）。</summary>
    public static int Order(PermissionRow row) =>
        row.UserId == -1 ? 0 : row.UserId > 0 ? 3 : row.GroupId > 0 ? 2 : 1;
}
