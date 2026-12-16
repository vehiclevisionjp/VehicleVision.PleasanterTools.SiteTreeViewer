using System.Reflection;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>
/// 読み取り専用の原則の唯一の例外（Issue #33）。<c>Users.ApiKey</c> を読めるのは、「その 1 列を、ログイン ID で 1 行に絞る」形の 1 種類だけであることを固定する。
/// </summary>
public sealed class OperatorApiKeyGuardTests
{
    private static PleasanterSql Sql(DatabaseProvider provider, int? tenant = null) =>
        new(new PleasanterOptions(provider, "x", provider == DatabaseProvider.SqlServer ? "dbo" : "Implem.Pleasanter", tenant));

    public static TheoryData<DatabaseProvider> Providers => new() { DatabaseProvider.PostgreSql, DatabaseProvider.SqlServer, DatabaseProvider.MySql };

    [Theory]
    [MemberData(nameof(Providers))]
    public void キーの読み取りは_3方言でガードを通り_その1列だけを_ログインIDで絞る(DatabaseProvider provider)
    {
        var sql = Sql(provider).OperatorApiKey;
        ReadOnlyGuard.EnsureSelectOnly(sql);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(sql, "ApiKey"));
        Assert.Contains("@loginId", sql, StringComparison.Ordinal);
        Assert.Contains("Users", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("JOIN", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public void テナントを指定すると_テナントの条件が足され_ガードを通る(DatabaseProvider provider)
    {
        var sql = Sql(provider, 7).OperatorApiKey;
        ReadOnlyGuard.EnsureSelectOnly(sql);
        Assert.EndsWith("= 7", sql.TrimEnd(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public void キーの読み取り以外のSQLは_ApiKeyという語を含まない(DatabaseProvider provider)
    {
        var sql = Sql(provider, 1);
        var others = typeof(PleasanterSql)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string) && p.Name != nameof(PleasanterSql.OperatorApiKey))
            .Select(p => (string)p.GetValue(sql)!)
            .ToList();
        Assert.NotEmpty(others);
        Assert.All(others, s => Assert.DoesNotContain("ApiKey", s, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    // ほかの列を足す・全列・結合・別の条件・別の表・複数の文は、ApiKey を含む限り通さない
    [InlineData("SELECT \"ApiKey\", \"LoginId\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId")]
    [InlineData("SELECT \"LoginId\", \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId")]
    [InlineData("SELECT * FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId")]
    [InlineData("SELECT u.* FROM \"Implem.Pleasanter\".\"Users\" u WHERE u.\"LoginId\" = @loginId")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\"")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"UserId\" = @userId")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId OR 1 = 1")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId OR \"LoginId\" LIKE '%'")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" <> @loginId")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" u INNER JOIN \"Implem.Pleasanter\".\"Sites\" s ON 1 = 1 WHERE \"LoginId\" = @loginId")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Sessions\" WHERE \"LoginId\" = @loginId")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId; SELECT 1")]
    [InlineData("SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId AND \"TenantId\" = 1 OR 1 = 1")]
    [InlineData("SELECT \"apikey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId OR 1 = 1")]
    [InlineData("SELECT (SELECT \"ApiKey\" FROM \"Implem.Pleasanter\".\"Users\" WHERE \"LoginId\" = @loginId)")]
    [InlineData("SELECT [ApiKey] FROM [dbo].[Users] WHERE [LoginId] = @loginId UNION SELECT [ApiKey] FROM [dbo].[Users]")]
    public void キーの読み取りの形から外れたSQLは_拒否する(string sql) =>
        Assert.Throws<InvalidOperationException>(() => ReadOnlyGuard.EnsureSelectOnly(sql));

    [Fact]
    public void 例外は_ApiKey以外の列の選択を広げない_既存の読み取りは変わらず通る()
    {
        var sql = Sql(DatabaseProvider.PostgreSql, 1);
        foreach (var text in new[] { sql.Sites, sql.Users, sql.UserAdmin, sql.SitePermissions, sql.Tenants, sql.Probe })
        {
            ReadOnlyGuard.EnsureSelectOnly(text);
        }

        Assert.Throws<InvalidOperationException>(() => ReadOnlyGuard.EnsureSelectOnly("SELECT \"Password\" FROM \"Implem.Pleasanter\".\"Users\" WHERE 1 = 1 AND ApiKey = 'x'"));
    }

    [Fact]
    public void 書き込みの語は_キーの読み取りの形でも通さない()
    {
        Assert.Throws<InvalidOperationException>(() =>
            ReadOnlyGuard.EnsureSelectOnly("SELECT \"ApiKey\" FROM \"x\".\"Users\" WHERE \"LoginId\" = @loginId; UPDATE \"x\".\"Users\" SET \"ApiKey\" = ''"));
    }

    [Fact]
    public void キーの値は_文字列化しても出ない()
    {
        const string Secret = "SECRET-KEY-VALUE-123";
        var key = new OperatorApiKey(Secret);
        Assert.DoesNotContain(Secret, key.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, $"{key}", StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, WriteCredential.ForOperator(key, "op").ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, WriteCredential.ForCookie(".AspNetCore.Cookies=" + Secret).ToString(), StringComparison.Ordinal);
        Assert.Equal(Secret, key.Reveal());
    }
}
