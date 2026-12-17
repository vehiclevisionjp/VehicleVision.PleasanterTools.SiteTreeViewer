using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// Pleasanter のテーブルを読む SQL。方言差（スキーマ修飾・引用・値の列・LIKE の逃がし）は、ここだけに閉じ込める。
/// PostgreSQL・SQL Server・MySQL に対応する。<b>SELECT しか書かない。</b>
/// テンプレートの識別子は <c>[名前]</c> と書き、<see cref="SqlDialect.Format"/> で方言の引用符へ変換する。
/// </summary>
internal sealed partial class PleasanterSql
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
        if (_provider is DatabaseProvider.Sqlite)
        {
            throw new NotSupportedException("SQLite is not supported. Use PostgreSQL, SQL Server or MySQL.");
        }
    }

    /// <summary>接続の確認用。3 方言で同じ。</summary>
    public string Probe => "SELECT 1";

    public string Sites => Select(
        "SELECT [SiteId], [ParentId], [Title], [ReferenceType] FROM {Sites} {tenant} ORDER BY [SiteId]",
        tenant: true);

    public string Inheritances => Select(
        "SELECT [SiteId], [InheritPermission] FROM {Sites} {tenant} ORDER BY [SiteId]",
        tenant: true);

    /// <summary><c>Permissions.ReferenceId</c> はサイトとレコードで共有するため、<c>Sites</c> に結合してサイトの権限だけにする。</summary>
    public string SitePermissions => Select(
        "SELECT p.[ReferenceId], p.[DeptId], p.[GroupId], p.[UserId], p.[PermissionType] "
        + "FROM {Permissions} p INNER JOIN {Sites} s ON s.[SiteId] = p.[ReferenceId] {tenantS} ORDER BY p.[ReferenceId], p.[DeptId], p.[GroupId], p.[UserId], p.[PermissionType]",
        tenant: false,
        tenantAlias: "s");

    /// <summary>公開の設定。真偽値のリテラルは方言で違う（boolean・bit・tinyint）ので、条件にせず、全行を読んで C# で絞る。</summary>
    public string SitePublish => Select(
        "SELECT [SiteId], [Publish] FROM {Sites} {tenant} ORDER BY [SiteId]",
        tenant: true);

    /// <summary>サイトの作成者・更新者と日時（列の型は 3 方言とも、整数と日時）。</summary>
    public string SiteStamps => Select(
        "SELECT [SiteId], [Creator], [Updator], [CreatedTime], [UpdatedTime] FROM {Sites} {tenant} ORDER BY [SiteId]",
        tenant: true);

    public string Depts => Select(
        "SELECT [DeptId], [DeptCode], [DeptName], [Disabled] FROM {Depts} {tenant} ORDER BY [DeptId]",
        tenant: true);

    public string Groups => Select(
        "SELECT [GroupId], [GroupName], [Disabled] FROM {Groups} {tenant} ORDER BY [GroupId]",
        tenant: true);

    public string Users => Select(
        "SELECT [UserId], [LoginId], [Name], [DeptId], [Disabled] FROM {Users} {tenant} ORDER BY [UserId]",
        tenant: true);

    /// <summary>利用者の使用状況（Issue #94）。読む列を明示する。<b>秘密の列（Password・ApiKey・SecretKey・SecondaryAuthenticationCode など）は読まない</b>。</summary>
    public string UserUsages => Select(
        "SELECT [UserId], [LoginId], [Name], [DeptId], [Disabled], [Lockout], [LockoutCounter], [NumberOfDenial], "
        + "[LastLoginTime], [NumberOfLogins], [PasswordExpirationTime], [EnableSecondaryAuthentication] FROM {Users} {tenant} ORDER BY [UserId]",
        tenant: true);

    /// <summary>
    /// <b>読み取り専用の原則の唯一の例外</b>（Issue #33）。操作用の利用者 1 人の <c>Users.ApiKey</c> だけを引く。
    /// 列は <c>ApiKey</c> のみ、行は <c>LoginId</c>（と設定したテナント）で 1 行に絞る。この形以外は <see cref="ReadOnlyGuard"/> が拒否する。
    /// </summary>
    public string OperatorApiKey => Select(
        "SELECT [ApiKey] FROM {Users} WHERE [LoginId] = @loginId {tenantAnd}",
        tenant: false);

    /// <summary><c>ChildGroup</c> は、入れ子の展開で作られた行か。<c>Admin</c>（グループの編集権限）は、サイトの権限に効かないので読まない。</summary>
    public string GroupMembers =>
        Select("SELECT [GroupId], [DeptId], [UserId], [ChildGroup] FROM {GroupMembers} ORDER BY [GroupId], [DeptId], [UserId], [ChildGroup]", tenant: false);

    /// <summary>入れ子の定義。テナントの列が無いので、<c>Groups</c> に結合して絞る（親のグループのテナント）。</summary>
    public string GroupChildren => Select(
        "SELECT c.[GroupId], c.[ChildId] FROM {GroupChildren} c INNER JOIN {Groups} g ON g.[GroupId] = c.[GroupId] {tenantS} ORDER BY c.[GroupId], c.[ChildId]",
        tenant: false,
        tenantAlias: "g");

    /// <summary>組織・グループのツリー用。構成員の行（<c>Admin</c> と <c>ChildGroup</c> を含む）。テナントの列が無いので、<c>Groups</c> に結合して絞る。</summary>
    public string GroupMemberRows => Select(
        "SELECT m.[GroupId], m.[DeptId], m.[UserId], m.[ChildGroup], m.[Admin] FROM {GroupMembers} m INNER JOIN {Groups} g ON g.[GroupId] = m.[GroupId] {tenantS} "
        + "ORDER BY m.[GroupId], m.[DeptId], m.[UserId], m.[ChildGroup]",
        tenant: false,
        tenantAlias: "g");

    /// <summary>テナントの一覧。<b>名前だけ</b>を選ぶ（契約・設定の列は読まない）。テナントでは絞らない（切り替えの許可は、呼び出し側が決める）。</summary>
    public string Tenants =>
        Select("SELECT [TenantId], [TenantName] FROM {Tenants} ORDER BY [TenantId]", tenant: false);

    public string LinkCandidates => Select(
        "SELECT [SiteId], [Title], [ReferenceType], [SiteSettings] FROM {Sites} "
        + "WHERE [ReferenceType] IN ('Issues', 'Results') "
        + "AND ([SiteSettings] LIKE '%\"Links\"%' OR [SiteSettings] LIKE '%![%' ESCAPE '!') {tenantAnd} ORDER BY [SiteId]",
        tenant: false);

    /// <summary>API 呼び出し数。<c>ApiCount</c> が 0 のサイトは読まない（整数の比較は 3 方言で同じ）。</summary>
    public string SiteApiCounts => Select(
        "SELECT [SiteId], [ApiCount], [ApiCountDate] FROM {Sites} WHERE [ApiCount] > 0 {tenantAnd} ORDER BY [SiteId]",
        tenant: false);

    /// <summary>スクリプト・サーバースクリプトの候補。<c>"Scripts"</c>・<c>"ServerScripts"</c> のキーを含む設定だけを読む（<c>LIKE</c> は 3 方言で同じ意味）。</summary>
    public string ScriptCandidates => Select(
        "SELECT [SiteId], [Title], [ReferenceType], [SiteSettings] FROM {Sites} "
        + "WHERE ([SiteSettings] LIKE '%\"Scripts\"%' OR [SiteSettings] LIKE '%\"ServerScripts\"%') {tenantAnd} ORDER BY [SiteId]",
        tenant: false);

    /// <summary>集計・コピーの候補。<c>"Summaries"</c>・<c>"Lookups"</c> のキーを含む設定だけを読む（方言差のない <c>LIKE</c>）。</summary>
    public string AggregateCandidates => Select(
        "SELECT [SiteId], [Title], [ReferenceType], [SiteSettings] FROM {Sites} "
        + "WHERE ([SiteSettings] LIKE '%\"Summaries\"%' OR [SiteSettings] LIKE '%\"Lookups\"%') {tenantAnd} ORDER BY [SiteId]",
        tenant: false);

    /// <summary>項目（列）の権限の設定（<c>Create・Read・UpdateColumnAccessControls</c>）の名前を含むサイトの設定だけを読む。方言差のない <c>LIKE</c>（特殊文字なし）。</summary>
    public string ColumnAccessCandidates => Select(
        "SELECT [SiteId], [Title], [ReferenceType], [SiteSettings] FROM {Sites} "
        + "WHERE [SiteSettings] LIKE '%ColumnAccessControls%' {tenantAnd} ORDER BY [SiteId]",
        tenant: false);

    /// <summary>サイトの状態の列。設定の JSON は読まない（真偽値のリテラルを条件にしないので、3 方言で同じ）。</summary>
    public string SiteStates => Select(
        "SELECT [SiteId], [Ver], [LockedTime], [LockedUser], [EnableSsCache] FROM {Sites} {tenant} ORDER BY [SiteId]",
        tenant: true);

    /// <summary>状態に関わる設定（<c>AllowLockTable</c>・<c>HistoryOnGrid</c>）の名前を含むサイトの設定だけを読む。</summary>
    public string SiteStateSettingsCandidates => Select(
        "SELECT [SiteId], [Title], [ReferenceType], [SiteSettings] FROM {Sites} "
        + "WHERE ([SiteSettings] LIKE '%\"AllowLockTable\"%' OR [SiteSettings] LIKE '%\"HistoryOnGrid\"%') {tenantAnd} ORDER BY [SiteId]",
        tenant: false);

    /// <summary>設定の有無（エディタ・一覧・ビュー・通知・リマインダー・プロセス・ステータスコントロール・エクスポート）のキーを含む設定だけを読む。方言差のない <c>LIKE</c>（特殊文字なし）。</summary>
    public string SettingsPresenceCandidates => Select(
        "SELECT [SiteId], [Title], [ReferenceType], [SiteSettings] FROM {Sites} WHERE ("
        + "[SiteSettings] LIKE '%\"EditorColumnHash\"%' OR [SiteSettings] LIKE '%\"Tabs\"%' OR [SiteSettings] LIKE '%\"Sections\"%' "
        + "OR [SiteSettings] LIKE '%\"GridColumns\"%' OR [SiteSettings] LIKE '%\"FilterColumns\"%' OR [SiteSettings] LIKE '%\"TitleColumns\"%' "
        + "OR [SiteSettings] LIKE '%\"Views\"%' OR [SiteSettings] LIKE '%\"Notifications\"%' OR [SiteSettings] LIKE '%\"Reminders\"%' "
        + "OR [SiteSettings] LIKE '%\"Processes\"%' OR [SiteSettings] LIKE '%\"StatusControls\"%' OR [SiteSettings] LIKE '%\"Exports\"%'"
        + ") {tenantAnd} ORDER BY [SiteId]",
        tenant: false);

    /// <summary>
    /// ゴミ箱（<c>Sites_deleted</c>）にあるサイトの検索。指した ID だけを引き、列は判別と表示に要るものに限る
    /// （<c>Updator</c> = 削除した利用者、<c>UpdatedTime</c> = 削除した時刻。本文・設定の JSON は読まない）。テナントで絞る。
    /// 値の列の書き方は方言で違う。PostgreSQL は配列を <c>ANY</c> へ渡し、SQL Server・MySQL は Dapper が <c>IN (@ids1, @ids2, ...)</c> に展開する。
    /// </summary>
    public string DeletedSites => Select(
        "SELECT [SiteId], [ParentId], [Title], [ReferenceType], [Updator] AS [DeletedBy], [UpdatedTime] AS [DeletedTime] FROM {Sites_deleted} WHERE "
        + (_provider is DatabaseProvider.PostgreSql
            ? "[SiteId] = ANY(@ids)" // Npgsql は配列をそのまま渡す（IN の展開は効かない）
            : "[SiteId] IN @ids")
        + " {tenantAnd}",
        tenant: false).TrimEnd();

    /// <summary>
    /// レコード単位の権限。<c>Permissions.ReferenceId</c> を <c>Items</c>（<c>ReferenceType</c> が <c>Sites</c> 以外 = レコード）に結合し、
    /// サイトごとに集計する（<c>Items</c> にテナントの列は無いので、<c>Sites</c> で絞る）。
    /// </summary>
    public string RecordPermissionSummaries => RecordSummary("Items");

    /// <summary>ゴミ箱のレコードの権限（<c>Items_deleted</c>）。</summary>
    public string TrashedRecordPermissionSummaries => RecordSummary("Items_deleted");

    private string RecordSummary(string itemsTable) => Select(
        "SELECT i.[SiteId], COUNT(DISTINCT p.[ReferenceId]) AS [RecordCount], COUNT(1) AS [PermissionCount], "
        + "COUNT(CASE WHEN p.[UserId] = -1 THEN 1 END) AS [AllUsersCount] "
        + "FROM {Permissions} p INNER JOIN {" + itemsTable + "} i ON i.[ReferenceId] = p.[ReferenceId] AND i.[ReferenceType] <> 'Sites' "
        + "INNER JOIN {Sites} s ON s.[SiteId] = i.[SiteId] {tenantS} GROUP BY i.[SiteId] ORDER BY i.[SiteId]",
        tenant: false,
        tenantAlias: "s");

    private string Table(string name) =>
        SqlDialect.Quote(_provider, _schema) + "." + SqlDialect.Quote(_provider, name);

    private string Select(string template, bool tenant, string? tenantAlias = null)
    {
        var column = tenantAlias is null
            ? SqlDialect.Quote(_provider, "TenantId")
            : tenantAlias + "." + SqlDialect.Quote(_provider, "TenantId");
        var condition = _tenantId is { } id ? $"{column} = {id}" : null;
        // 識別子の変換を先に行い、その後で表名・条件を差し込む（表名・条件は変換済み）
        var sql = SqlDialect.Format(_provider, template);
        foreach (var name in TableNames)
        {
            sql = sql.Replace("{" + name + "}", Table(name), StringComparison.Ordinal);
        }

        return sql
            .Replace("{tenant}", tenant && condition is not null ? "WHERE " + condition : string.Empty, StringComparison.Ordinal)
            .Replace("{tenantS}", condition is not null ? "WHERE " + condition : string.Empty, StringComparison.Ordinal)
            .Replace("{tenantAnd}", condition is not null ? "AND " + condition : string.Empty, StringComparison.Ordinal);
    }

    private static readonly string[] TableNames =
        ["Sites", "Sites_deleted", "Items", "Items_deleted", "Permissions", "Depts", "Groups", "GroupMembers", "GroupChildren", "Users", "Tenants"];
}
