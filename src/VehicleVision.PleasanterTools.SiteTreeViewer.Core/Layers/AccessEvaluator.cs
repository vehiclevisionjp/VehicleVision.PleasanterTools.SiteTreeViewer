namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>権限が効く理由の種類。画面の絞り込み・アイコンに使う。</summary>
internal enum AccessSource
{
    /// <summary>利用者本人の行。</summary>
    Self,

    /// <summary>利用者の所属組織の行。</summary>
    Dept,

    /// <summary>グループの行（構成員として）。</summary>
    Group,

    /// <summary>全ユーザー（<c>UserId = -1</c>）の行。</summary>
    AllUsers,
}

/// <summary>グループの構成員としての入り方。</summary>
internal enum GroupVia
{
    /// <summary>利用者が、構成員として直接入っている。</summary>
    Direct,

    /// <summary>利用者の所属組織が、構成員になっている。</summary>
    Dept,

    /// <summary>入れ子（子グループの構成員が、親へ展開された行）で入っている。</summary>
    Nested,

    /// <summary>入れ子で、構成員が所属組織。</summary>
    NestedDept,
}

/// <summary>権限の 1 行が効いた理由。</summary>
internal sealed record AccessReason(AccessSource Source, string Label, long Bits, GroupVia? Via = null)
{
    public string Icon => Source switch
    {
        AccessSource.Self => "person",
        AccessSource.Dept => "apartment",
        AccessSource.AllUsers => "public",
        _ => Via is GroupVia.Nested or GroupVia.NestedDept ? "account_tree" : "group",
    };

    /// <summary>画面・JSON に出す種類の名前（<c>self</c>・<c>dept</c>・<c>group</c>・<c>nested</c>・<c>all</c>）。</summary>
    public string Kind => Source switch
    {
        AccessSource.Self => "self",
        AccessSource.Dept => "dept",
        AccessSource.AllUsers => "all",
        _ => Via is GroupVia.Nested or GroupVia.NestedDept ? "nested" : "group",
    };
}

/// <summary>相手を解決できない権限の行（別テナント・削除済みのグループなど）。利用者が、その構成員なら、可否を決められない。</summary>
internal sealed record UnresolvedRow(string Label, long Bits);

/// <summary>1 サイトの権限の行に対する、1 人の利用者の実効権限。</summary>
internal sealed record AccessResult(
    long Bits,
    IReadOnlyList<AccessReason> Reasons,
    IReadOnlyList<UnresolvedRow> Unresolved,
    string? Blocked = null)
{
    public bool CanRead => (Bits & PermissionBits.Read) == PermissionBits.Read;

    /// <summary>読めない（または不明）が、相手を解決できない行に読み取りがあり、決められない。<b>「可」にはしない。</b></summary>
    public bool Undecidable => !CanRead && Unresolved.Any(u => (u.Bits & PermissionBits.Read) == PermissionBits.Read);
}

/// <summary>
/// 利用者の実効権限を、Pleasanter の判定（<c>GetPermissions</c>・<c>CanReadSites.sql</c>・<c>HasPermission.sql</c>）に倣って求める。
/// 利用者本人・利用者の（無効でない）組織・利用者が属する有効なグループ（直接の利用者、または利用者の組織）・全ユーザー（-1）の行のビットを OR する。
/// <b>入れ子のグループは、ここで再帰しない</b>: Pleasanter は、書き込みの時に子グループの構成員を親の <c>GroupMembers</c>（<c>ChildGroup = true</c>）へ展開し、評価はその行を読む。ここも同じ。
/// 特権ユーザー（Pleasanter の設定ファイルにあり、DB には無い）・テナント管理者（サイトの読み取りには効かない）は考慮しない。
/// </summary>
internal sealed class AccessEvaluator
{
    private readonly UserInfo _user;
    private readonly bool _includeAllUsers;
    private readonly Dictionary<int, DeptInfo> _depts;
    private readonly Dictionary<int, GroupInfo> _groups;
    private readonly ILookup<int, GroupMember> _members;

    public AccessEvaluator(
        UserInfo user,
        IEnumerable<DeptInfo> depts,
        IEnumerable<GroupInfo> groups,
        IEnumerable<GroupMember> members,
        bool includeAllUsers = true)
    {
        _user = user;
        _includeAllUsers = includeAllUsers;
        _depts = depts.ToDictionary(d => d.DeptId);
        _groups = groups.ToDictionary(g => g.GroupId);
        _members = members.ToLookup(m => m.GroupId);
    }

    private bool UserDeptActive => _user.DeptId != 0 && _depts.TryGetValue(_user.DeptId, out var d) && !d.Disabled;

    public AccessResult Evaluate(IEnumerable<PermissionRow> rows)
    {
        if (_user.Disabled)
        {
            // 無効な利用者はログインできない。本体の SQL は、組織・本人の行では無効を見ないが、安全側に、何も読めないとする
            return new AccessResult(0, [], [], "無効なユーザー");
        }

        long bits = 0;
        var reasons = new List<AccessReason>();
        var unresolved = new List<UnresolvedRow>();
        foreach (var row in rows)
        {
            var reason = Match(row);
            if (reason is not null)
            {
                bits |= row.PermissionType;
                reasons.Add(reason);
                continue;
            }

            // 相手のグループが、このテナントに無い（別テナント・削除済み）が、利用者はその構成員 → 本体の 2 つの判定（ページとサイトの一覧）が食い違う場合がある
            if (row.UserId == 0 && row.GroupId > 0 && !_groups.ContainsKey(row.GroupId) && MemberVia(row.GroupId) is not null)
            {
                unresolved.Add(new UnresolvedRow($"不明なグループ（ID {row.GroupId}。別のテナントか削除済み）", row.PermissionType));
            }
        }

        return new AccessResult(bits, reasons, unresolved);
    }

    private AccessReason? Match(PermissionRow row)
    {
        if (row.UserId == -1)
        {
            return _includeAllUsers ? new AccessReason(AccessSource.AllUsers, "全ユーザー", row.PermissionType) : null;
        }

        if (row.UserId > 0)
        {
            return _user.UserId != 0 && row.UserId == _user.UserId
                ? new AccessReason(AccessSource.Self, "利用者本人", row.PermissionType)
                : null;
        }

        if (row.GroupId > 0)
        {
            if (!_groups.TryGetValue(row.GroupId, out var group) || group.Disabled)
            {
                return null;
            }

            return MemberVia(row.GroupId) is { } via
                ? new AccessReason(AccessSource.Group, $"グループ {group.GroupName}{ViaText(via)}", row.PermissionType, via)
                : null;
        }

        return row.DeptId > 0 && row.DeptId == _user.DeptId && UserDeptActive
            ? new AccessReason(AccessSource.Dept, $"組織 {_depts[row.DeptId].DeptName}", row.PermissionType)
            : null;
    }

    private static string ViaText(GroupVia via) => via switch
    {
        GroupVia.Direct => "（構成員）",
        GroupVia.Dept => "（所属組織が構成員）",
        GroupVia.Nested => "（入れ子: 子グループの構成員）",
        _ => "（入れ子: 子グループの構成員の組織）",
    };

    /// <summary>利用者が、そのグループの構成員か。直接 → 組織 → 入れ子の順に、最初に見つかった入り方を返す。</summary>
    private GroupVia? MemberVia(int groupId)
    {
        GroupVia? found = null;
        foreach (var m in _members[groupId])
        {
            GroupVia? via = null;
            if (m.UserId != 0 && _user.UserId != 0 && m.UserId == _user.UserId)
            {
                via = m.ChildGroup ? GroupVia.Nested : GroupVia.Direct;
            }
            else if (m.DeptId != 0 && m.DeptId == _user.DeptId && UserDeptActive)
            {
                via = m.ChildGroup ? GroupVia.NestedDept : GroupVia.Dept;
            }

            if (via is GroupVia.Direct)
            {
                return via;
            }

            if (via is not null && (found is null || Rank(via.Value) < Rank(found.Value)))
            {
                found = via;
            }
        }

        return found;
    }

    private static int Rank(GroupVia via) => via switch
    {
        GroupVia.Direct => 0,
        GroupVia.Dept => 1,
        GroupVia.Nested => 2,
        _ => 3,
    };
}
