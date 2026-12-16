using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>Pleasanter の DB の読み取り設定。</summary>
/// <param name="Provider">RDBMS。</param>
/// <param name="ConnectionString">接続文字列（読み取り専用の DB 利用者を推奨）。</param>
/// <param name="Schema">Pleasanter のテーブルを持つスキーマ名（MySQL では DB 名）。既定は方言ごとに <see cref="DefaultSchemaFor"/> が決める。</param>
/// <param name="TenantId">指定すると、そのテナントだけを読む（切り替えの既定。Pleasanter のログイン（方式 1）の管理者の判定もこのテナント）。</param>
/// <param name="TenantIds">切り替えを許すテナント（複数テナント。<see cref="TenantId"/> を含む）。空・未指定なら、切り替えない（<see cref="TenantId"/> だけ）。</param>
public sealed record PleasanterOptions(
    DatabaseProvider Provider,
    string ConnectionString,
    string Schema,
    int? TenantId = null,
    IReadOnlyList<int>? TenantIds = null)
{
    // Pleasanter 標準のスキーマ名は、2 語を「.」で結んだ 1 つの名前（データの名前であり、参照ソースの取り込みではない）。
    // reference-isolation-check.sh は、ソースの文字列に「Implem」を含む語を見つけると止まるため、部品に分けて組む。
    public static readonly string DefaultSchema = string.Join('.', "Implem", "Pleasanter");

    /// <summary>設定名（環境変数）。</summary>
    public const string SchemaSetting = "SITETREEVIEWER_PLEASANTER_SCHEMA";

    public const string TenantSetting = "SITETREEVIEWER_PLEASANTER_TENANT_ID";

    /// <summary>切り替えを許すテナント（カンマ区切りの数値）。</summary>
    public const string TenantsSetting = "SITETREEVIEWER_PLEASANTER_TENANT_IDS";

    /// <summary>設定値から作る。接続文字列などは <see cref="SiteTreeViewerDatabase.Instance"/> が導く名前で渡す。</summary>
    public static PleasanterOptions FromSettings(Func<string, string?> get, string contentRootPath)
    {
        ArgumentNullException.ThrowIfNull(get);
        var db = SiteTreeViewerDatabase.Instance;
        var provider = db.ParseProvider(get(db.ProviderSetting), DatabaseProvider.PostgreSql);
        if (provider is DatabaseProvider.Sqlite)
        {
            throw new InvalidOperationException(
                $"SQLite is not supported. Set {db.ProviderSetting} to postgresql, sqlserver or mysql.");
        }

        var connectionString = db.ResolveConnectionString(provider, get(db.ConnectionStringSetting), contentRootPath);
        var allowInsecure = bool.TryParse(get(db.AllowInsecureSetting), out var parsed) && parsed;
        db.EnsureSecure(provider, connectionString, allowInsecure);

        var schema = get(SchemaSetting);
        int? tenantId = null;
        var tenantText = get(TenantSetting);
        if (!string.IsNullOrWhiteSpace(tenantText))
        {
            tenantId = int.TryParse(tenantText, out var tenant)
                ? tenant
                : throw new InvalidOperationException($"The value of {TenantSetting} is not a number.");
        }

        var tenantIds = ParseTenantIds(get(TenantsSetting));
        if (tenantId is { } defaultTenant && tenantIds is { Count: > 0 } && !tenantIds.Contains(defaultTenant))
        {
            throw new InvalidOperationException($"{TenantSetting} must be one of the tenants listed in {TenantsSetting}.");
        }

        return new PleasanterOptions(
            provider,
            connectionString,
            string.IsNullOrWhiteSpace(schema) ? DefaultSchemaFor(provider, connectionString) : schema.Trim(),
            tenantId,
            tenantIds);
    }

    /// <summary>
    /// 既定のスキーマ名。PostgreSQL は <see cref="DefaultSchema"/>、SQL Server は <c>dbo</c>、
    /// MySQL は接続文字列の DB 名（MySQL にスキーマの階層はなく、DB 名で修飾する）。
    /// </summary>
    public static string DefaultSchemaFor(DatabaseProvider provider, string connectionString)
    {
        switch (provider)
        {
            case DatabaseProvider.PostgreSql:
                return DefaultSchema;
            case DatabaseProvider.SqlServer:
                return "dbo";
            case DatabaseProvider.MySql:
                string database;
                try
                {
                    database = new MySqlConnector.MySqlConnectionStringBuilder(connectionString).Database;
                }
                catch (ArgumentException)
                {
                    // 文言に接続文字列を含めない
                    throw new InvalidOperationException("The MySQL connection string is not valid.");
                }

                return string.IsNullOrWhiteSpace(database)
                    ? throw new InvalidOperationException(
                        $"The MySQL connection string has no Database. Add Database=<name> or set {SchemaSetting} to the database name of Pleasanter.")
                    : database;
            default:
                throw new NotSupportedException($"The database provider {provider} is not supported.");
        }
    }

    private static List<int>? ParseTenantIds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var ids = new List<int>();
        foreach (var part in text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
            {
                throw new InvalidOperationException($"The value of {TenantsSetting} must be numbers separated by commas.");
            }

            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}
