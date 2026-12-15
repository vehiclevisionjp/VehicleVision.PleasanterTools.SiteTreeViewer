namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>1 サイトの権限の行に対する、1 人の利用者の実効権限。</summary>
internal sealed record AccessResult(long Bits, IReadOnlyList<(string Reason, long Bits)> Reasons)
{
    public bool CanRead => (Bits & PermissionBits.Read) == PermissionBits.Read;
}

/// <summary>
/// 利用者の実効権限を、Pleasanter の判定（<c>HasPermission.sql</c>・<c>CanReadSites.sql</c>）に倣って求める。
/// 利用者本人・利用者の（無効でない）組織・利用者が属する有効なグループ（直接のユーザー、または利用者の組織）・全ユーザー（-1）の行のビットを OR する。
/// 特権ユーザー（Pleasanter の設定ファイルにあり、DB には無い）は考慮しない。
/// </summary>
internal sealed class AccessEvaluator
{
    private readonly UserInfo _user;
    private readonly Dictionary<int, DeptInfo> _depts;
    private readonly Dictionary<int, GroupInfo> _groups;
    private readonly ILookup<int, GroupMember> _members;

    public AccessEvaluator(
        UserInfo user,
        IEnumerable<DeptInfo> depts,
        IEnumerable<GroupInfo> groups,
        IEnumerable<GroupMember> members)
    {
        _user = user;
        _depts = depts.ToDictionary(d => d.DeptId);
        _groups = groups.ToDictionary(g => g.GroupId);
        _members = members.ToLookup(m => m.GroupId);
    }

    private bool UserDeptActive => _user.DeptId != 0 && _depts.TryGetValue(_user.DeptId, out var d) && !d.Disabled;

    public AccessResult Evaluate(IEnumerable<PermissionRow> rows)
    {
        if (_user.Disabled)
        {
            return new AccessResult(0, [("無効なユーザー", 0)]);
        }

        long bits = 0;
        var reasons = new List<(string, long)>();
        foreach (var row in rows)
        {
            var reason = Match(row);
            if (reason is null)
            {
                continue;
            }

            bits |= row.PermissionType;
            reasons.Add((reason, row.PermissionType));
        }

        return new AccessResult(bits, reasons);
    }

    private string? Match(PermissionRow row)
    {
        if (row.UserId == -1)
        {
            return "全ユーザー";
        }

        if (row.UserId > 0)
        {
            return row.UserId == _user.UserId ? "利用者本人" : null;
        }

        if (row.GroupId > 0)
        {
            return _groups.TryGetValue(row.GroupId, out var group) && !group.Disabled && IsMember(row.GroupId)
                ? $"グループ {group.GroupName}"
                : null;
        }

        return row.DeptId > 0 && row.DeptId == _user.DeptId && UserDeptActive
            ? $"組織 {_depts[row.DeptId].DeptName}"
            : null;
    }

    private bool IsMember(int groupId) =>
        _members[groupId].Any(m =>
            (m.UserId != 0 && m.UserId == _user.UserId)
            || (m.DeptId != 0 && m.DeptId == _user.DeptId && UserDeptActive));
}
