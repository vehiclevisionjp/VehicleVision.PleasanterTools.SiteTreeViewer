namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>ツリーの 1 サイト（ベース）。レイヤーに依存する値は持たない。</summary>
public sealed record SiteNode(long SiteId, long ParentId, string Title, string ReferenceType);

/// <summary>サイトの承継元。<c>InheritPermission</c> が自分自身の <c>SiteId</c> なら独自の権限。</summary>
public sealed record SiteInheritance(long SiteId, long InheritPermission);

/// <summary>権限の 1 行。組織・グループ・ユーザーのいずれか 1 つ（ユーザー -1 は全ユーザー）。</summary>
public sealed record PermissionRow(long ReferenceId, int DeptId, int GroupId, int UserId, long PermissionType);

public sealed record DeptInfo(int DeptId, string DeptCode, string DeptName, bool Disabled);

public sealed record GroupInfo(int GroupId, string GroupName, bool Disabled);

public sealed record UserInfo(int UserId, string LoginId, string Name, int DeptId, bool Disabled);

/// <summary>管理者の判定に使う、Pleasanter の利用者の 1 行（パスワードやハッシュは読まない）。</summary>
public sealed record UserAdminInfo(int TenantId, int UserId, string LoginId, bool Disabled, bool TenantManager);

public sealed record GroupMember(int GroupId, int DeptId, int UserId);

/// <summary>リンクの取り出しに使う、サイトの設定 JSON（生）。</summary>
public sealed record SiteSettingsRaw(long SiteId, string Title, string ReferenceType, string? SiteSettings);
