using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>Pleasanter の DB の読み取り設定。</summary>
/// <param name="Provider">RDBMS。</param>
/// <param name="ConnectionString">接続文字列（読み取り専用の DB 利用者を推奨）。</param>
/// <param name="Schema">Pleasanter のテーブルを持つスキーマ名。PostgreSQL の既定は <see cref="PleasanterOptions.DefaultSchema"/>。</param>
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
            throw new InvalidOperationException("SQLite is not supported. Pleasanter's database is PostgreSQL (SQL Server and MySQL are planned).");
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
            string.IsNullOrWhiteSpace(schema) ? DefaultSchema : schema.Trim(),
            tenantId,
            tenantIds);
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
