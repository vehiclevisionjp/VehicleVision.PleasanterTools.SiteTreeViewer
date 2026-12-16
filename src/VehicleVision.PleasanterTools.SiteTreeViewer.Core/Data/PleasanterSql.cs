using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// Pleasanter のテーブルを読む SQL。方言差（スキーマ修飾・引用）は、ここだけに閉じ込める。
/// PostgreSQL だけ実装（SQL Server・MySQL は別 Issue）。<b>SELECT しか書かない。</b>
/// </summary>
internal sealed class PleasanterSql
{
    private readonly DatabaseProvider _provider;
    private readonly string _schema;
    private readonly int? _tenantId;

    public PleasanterSql(PleasanterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _provider = options.Provider;
        _schema = options.Schema;
        _tenantId = options.TenantId;
        if (_provider is not DatabaseProvider.PostgreSql)
        {
            throw new NotSupportedException($"The database provider {_provider} is not supported yet. Use PostgreSQL.");
        }
    }

    public string Sites => Select(
        "SELECT \"SiteId\", \"ParentId\", \"Title\", \"ReferenceType\" FROM {Sites} {tenant} ORDER BY \"SiteId\"",
        tenant: true);

    public string Inheritances => Select(
        "SELECT \"SiteId\", \"InheritPermission\" FROM {Sites} {tenant}",
        tenant: true);

    /// <summary><c>Permissions.ReferenceId</c> はサイトとレコードで共有するため、<c>Sites</c> に結合してサイトの権限だけにする。</summary>
    public string SitePermissions => Select(
        "SELECT p.\"ReferenceId\", p.\"DeptId\", p.\"GroupId\", p.\"UserId\", p.\"PermissionType\" "
        + "FROM {Permissions} p INNER JOIN {Sites} s ON s.\"SiteId\" = p.\"ReferenceId\" {tenantS}",
        tenant: false,
        tenantAlias: "s");

    public string Depts => Select(
        "SELECT \"DeptId\", \"DeptCode\", \"DeptName\", \"Disabled\" FROM {Depts} {tenant}",
        tenant: true);

    public string Groups => Select(
        "SELECT \"GroupId\", \"GroupName\", \"Disabled\" FROM {Groups} {tenant}",
        tenant: true);

    public string Users => Select(
        "SELECT \"UserId\", \"LoginId\", \"Name\", \"DeptId\", \"Disabled\" FROM {Users} {tenant} ORDER BY \"UserId\"",
        tenant: true);

    /// <summary>管理者の判定用。1 人分だけを引く。<b>パスワードやそのハッシュの列は選ばない。</b></summary>
    public string UserAdmin => Select(
        "SELECT \"TenantId\", \"UserId\", \"LoginId\", \"Disabled\", \"TenantManager\" FROM {Users} WHERE \"UserId\" = @userId {tenantAnd}",
        tenant: false);

    /// <summary><c>ChildGroup</c> は、入れ子の展開で作られた行か。<c>Admin</c>（グループの編集権限）は、サイトの権限に効かないので読まない。</summary>
    public string GroupMembers =>
        "SELECT \"GroupId\", \"DeptId\", \"UserId\", \"ChildGroup\" FROM " + Table("GroupMembers");

    /// <summary>入れ子の定義。テナントの列が無いので、<c>Groups</c> に結合して絞る（親のグループのテナント）。</summary>
    public string GroupChildren => Select(
        "SELECT c.\"GroupId\", c.\"ChildId\" FROM {GroupChildren} c INNER JOIN {Groups} g ON g.\"GroupId\" = c.\"GroupId\" {tenantS}",
        tenant: false,
        tenantAlias: "g");

    /// <summary>テナントの一覧。<b>名前だけ</b>を選ぶ（契約・設定の列は読まない）。テナントでは絞らない（切り替えの許可は、呼び出し側が決める）。</summary>
    public string Tenants =>
        "SELECT \"TenantId\", \"TenantName\" FROM " + Table("Tenants") + " ORDER BY \"TenantId\"";

    public string LinkCandidates => Select(
        "SELECT \"SiteId\", \"Title\", \"ReferenceType\", \"SiteSettings\" FROM {Sites} "
        + "WHERE \"ReferenceType\" IN ('Issues', 'Results') "
        + "AND (\"SiteSettings\" LIKE '%\"Links\"%' OR \"SiteSettings\" LIKE '%[[%') {tenantAnd}",
        tenant: false);

    public string DeletedSites => "SELECT \"SiteId\" FROM " + Table("Sites_deleted") + " WHERE \"SiteId\" = ANY(@ids)";

    private string Table(string name) =>
        SqlDialect.Quote(_provider, _schema) + "." + SqlDialect.Quote(_provider, name);

    private string Select(string template, bool tenant, string? tenantAlias = null)
    {
        var column = tenantAlias is null
            ? SqlDialect.Quote(_provider, "TenantId")
            : tenantAlias + "." + SqlDialect.Quote(_provider, "TenantId");
        var condition = _tenantId is { } id ? $"{column} = {id}" : null;
        return template
            .Replace("{Sites}", Table("Sites"), StringComparison.Ordinal)
            .Replace("{Permissions}", Table("Permissions"), StringComparison.Ordinal)
            .Replace("{Depts}", Table("Depts"), StringComparison.Ordinal)
            .Replace("{Groups}", Table("Groups"), StringComparison.Ordinal)
            .Replace("{GroupChildren}", Table("GroupChildren"), StringComparison.Ordinal)
            .Replace("{Users}", Table("Users"), StringComparison.Ordinal)
            .Replace("{tenant}", tenant && condition is not null ? "WHERE " + condition : string.Empty, StringComparison.Ordinal)
            .Replace("{tenantS}", condition is not null ? "WHERE " + condition : string.Empty, StringComparison.Ordinal)
            .Replace("{tenantAnd}", condition is not null ? "AND " + condition : string.Empty, StringComparison.Ordinal);
    }
}
