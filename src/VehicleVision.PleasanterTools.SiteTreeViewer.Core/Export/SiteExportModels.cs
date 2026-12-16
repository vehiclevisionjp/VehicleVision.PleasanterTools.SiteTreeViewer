namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Export;

/// <summary>
/// 書き出す権限の 1 行。相手は組織・グループ・ユーザー・全ユーザーのどれか 1 つ。
/// <paramref name="PrincipalType"/> は <c>all</c> / <c>dept</c> / <c>group</c> / <c>user</c>、
/// <paramref name="Status"/> は <c>active</c> / <c>disabled</c> / <c>unknown</c>（相手が見つからない）。
/// </summary>
public sealed record ExportPermission(
    string PrincipalType,
    int PrincipalId,
    string PrincipalName,
    string? LoginId,
    string Status,
    long PermissionType,
    IReadOnlyList<string> Permissions,
    string? Pattern);

/// <summary>
/// 書き出す 1 サイト。<paramref name="InheritanceState"/> は <c>own</c>（独自設定）/ <c>inherited</c>（承継）/
/// <c>trash</c>（承継元がゴミ箱にある）/ <c>missing</c>（承継元が見つからない。物理的に削除済み、または存在しない）、
/// <paramref name="ParentRelation"/> は <c>top</c>（最上位）/ <c>parentTrash</c>（親がゴミ箱にある）/ <c>parentMissing</c>（親が見つからない）/
/// <c>cut</c>（親の承継を切っている）/ <c>kept</c>（親の承継を続けている）/ <c>elsewhere</c>（親とは別のサイトから承継）/
/// <c>holderTrash</c>（承継元がゴミ箱にある）/ <c>unknown</c>（承継元が見つからない）。
/// ゴミ箱にある親・承継元は、<paramref name="ParentTitle"/>・<paramref name="InheritFromTitle"/> に、削除前のタイトルを入れる。
/// <paramref name="Permissions"/> は実効の権限の行（承継するサイトは承継元の行）。
/// </summary>
public sealed record ExportSite(
    long SiteId,
    long ParentSiteId,
    string? ParentTitle,
    string Title,
    string SiteType,
    IReadOnlyList<string> Path,
    int Depth,
    string InheritanceState,
    long InheritFromSiteId,
    string? InheritFromTitle,
    string ParentRelation,
    IReadOnlyList<ExportPermission> Permissions);

/// <summary>書き出しの一覧（<c>GET /api/export/sites</c> の本文）。</summary>
public sealed record SiteExport(IReadOnlyList<ExportSite> Sites);
