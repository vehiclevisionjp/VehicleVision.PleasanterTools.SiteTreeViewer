using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Access;

/// <summary>逆引きの入力。1 テナント分の、サイト・権限・利用者・組織・グループ。<paramref name="Gone"/> は、承継元が見つからないサイトの、ゴミ箱にあるかの区別（省略すると、すべて「見つからない」）。</summary>
public sealed record AccessData(
    IReadOnlyList<SiteNode> Sites,
    IReadOnlyList<SiteInheritance> Inheritances,
    IReadOnlyList<PermissionRow> Permissions,
    IReadOnlyList<DeptInfo> Depts,
    IReadOnlyList<GroupInfo> Groups,
    IReadOnlyList<UserInfo> Users,
    IReadOnlyList<GroupMember> Members,
    IReadOnlyList<GroupChild> GroupChildren,
    GoneSites? Gone = null);

/// <summary>逆引きの対象。<paramref name="Type"/> は <c>user</c>・<c>dept</c>・<c>group</c>、<paramref name="Status"/> は <c>active</c>・<c>disabled</c>。</summary>
public sealed record ReverseTarget(string Type, int Id, string Name, string Status, string? LoginId);

/// <summary>アクセスできる理由 1 つ。<paramref name="Kind"/> は <c>self</c>・<c>dept</c>・<c>group</c>・<c>nested</c>・<c>all</c>。</summary>
public sealed record ReverseReason(string Kind, string Icon, string Label, long Bits, IReadOnlyList<string> Permissions);

/// <summary>アクセスできる（または判定できない）サイト 1 つ。<paramref name="State"/> は <c>ok</c>・<c>unknown</c>。</summary>
public sealed record ReverseSite(
    long SiteId,
    string Title,
    string Path,
    string ReferenceType,
    string State,
    long Bits,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<ReverseReason> Reasons,
    IReadOnlyList<string> Unresolved);

/// <summary>逆引きの結果。<paramref name="Total"/> はテナントのサイト数。</summary>
public sealed record ReverseResult(
    ReverseTarget Target,
    int Total,
    IReadOnlyList<ReverseSite> Sites,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Unverified);
