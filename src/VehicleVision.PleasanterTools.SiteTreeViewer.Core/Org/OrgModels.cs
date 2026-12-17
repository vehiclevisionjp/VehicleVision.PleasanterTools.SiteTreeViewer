namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Org;

/// <summary>
/// グループの構成員の行。<paramref name="ChildGroup"/> が <c>true</c> の行は、入れ子の子グループの構成員を、
/// Pleasanter が親グループへ複製したもの（直接の構成員ではない）。<paramref name="Admin"/> はグループの編集権限（サイトの権限ではない）。
/// </summary>
public sealed record GroupMemberRow(int GroupId, int DeptId, int UserId, bool ChildGroup, bool Admin);

/// <summary>組織・グループのツリーの入力。1 テナント分。<c>Users</c> は名前・ログイン ID・所属・無効の別だけ（秘密の列は読まない）。</summary>
public sealed record OrgData(
    IReadOnlyList<DeptInfo> Depts,
    IReadOnlyList<GroupInfo> Groups,
    IReadOnlyList<UserInfo> Users,
    IReadOnlyList<GroupMemberRow> Members,
    IReadOnlyList<GroupChild> GroupChildren,
    IReadOnlyList<PermissionRow> Permissions);

/// <summary>
/// 組織のツリーの 1 段目。<paramref name="Kind"/> は <c>dept</c>・<c>none</c>（所属なし）・<c>missing</c>（所属の組織が見つからない）。
/// <c>none</c>・<c>missing</c> の <paramref name="Name"/> は空（画面で文言にする）。
/// </summary>
public sealed record DeptNode(string Kind, int Id, string Name, string? Code, bool Disabled, int Users, int ActiveUsers);

/// <summary>組織のツリーの 1 段目の一覧。</summary>
public sealed record DeptTree(IReadOnlyList<DeptNode> Nodes, int Depts, int Users, IReadOnlyList<string> Notes);

/// <summary>組織の下の利用者。</summary>
public sealed record OrgUser(int UserId, string Name, string LoginId, bool Disabled);

/// <summary>組織の下の利用者の一覧（<paramref name="Total"/> が上限を超えたときは、先頭だけ）。</summary>
public sealed record DeptUsers(string Kind, int Id, IReadOnlyList<OrgUser> Users, int Total);

/// <summary>グループ 1 つ。<c>DirectUsers</c> は直接の構成員の利用者（重複は 1 人）、<c>NestedUsers</c> は入れ子の子孫を含む（組織は有効な利用者に展開し、重複は 1 人）。
/// <c>CopiesStale</c> は、保存された複製の行（<c>ChildGroup = true</c>）が、入れ子の定義から求めた構成員と食い違うこと。
/// <paramref name="Missing"/> は、入れ子の定義に在るが、グループが見つからない（別のテナントか削除済み）。
/// </summary>
public sealed record GroupNode(
    int GroupId,
    string Name,
    bool Disabled,
    int DirectUsers,
    int DirectDepts,
    int ChildGroups,
    int ParentGroups,
    int NestedCopies,
    int NestedGroups,
    int NestedUsers,
    bool CopiesStale,
    int Admins,
    bool InCycle,
    bool Missing);

/// <summary>グループのツリーの 1 段目の一覧。親のないグループと、循環のためにどこからも辿れないグループ。</summary>
public sealed record GroupTree(IReadOnlyList<GroupNode> Roots, int Groups, IReadOnlyList<string> Notes);

/// <summary>グループの構成員の利用者。<paramref name="Missing"/> は、利用者が見つからない（別のテナントか削除済み）。</summary>
public sealed record GroupUserMember(int UserId, string Name, string LoginId, bool Disabled, string DeptName, bool Admin, bool Missing);

/// <summary>グループの構成員の組織。</summary>
public sealed record GroupDeptMember(int DeptId, string Name, bool Disabled, bool Admin, bool Missing, int Users);

/// <summary>
/// グループを開いたときの中身。<c>Users</c>・<c>Depts</c>・<c>Children</c> は直接の構成員・入れ子の定義（<c>GroupChildren</c>）。
/// <c>CopyUsers</c>・<c>CopyDepts</c> は、Pleasanter が入れ子から複製した行（<c>ChildGroup = true</c>）で、直接の構成員とは分けて示す。
/// </summary>
public sealed record GroupExpansion(
    GroupNode Group,
    IReadOnlyList<GroupUserMember> Users,
    int UsersTotal,
    IReadOnlyList<GroupDeptMember> Depts,
    int DeptsTotal,
    IReadOnlyList<GroupNode> Children,
    int ChildrenTotal,
    IReadOnlyList<GroupUserMember> CopyUsers,
    int CopyUsersTotal,
    IReadOnlyList<GroupDeptMember> CopyDepts,
    int CopyDeptsTotal);

/// <summary>ノードが属するグループ 1 つ（直接の構成員だけ）。</summary>
public sealed record OrgMembership(int GroupId, string Name, bool Disabled, bool Admin);

/// <summary>
/// 詳細欄。<paramref name="Type"/> は <c>dept</c>・<c>none</c>・<c>missing</c>・<c>group</c>・<c>user</c>。
/// <paramref name="PermissionSites"/> は、このノードを指す権限の行があるサイトの数（ゴミ箱のサイトは含めない）。
/// </summary>
public sealed record OrgDetail(
    string Type,
    int Id,
    string Name,
    bool Disabled,
    string? Code,
    string? LoginId,
    string? DeptName,
    int? Users,
    int? ActiveUsers,
    GroupNode? Group,
    IReadOnlyList<string> ParentGroups,
    IReadOnlyList<OrgMembership> Memberships,
    int PermissionSites,
    IReadOnlyList<string> Notes);
