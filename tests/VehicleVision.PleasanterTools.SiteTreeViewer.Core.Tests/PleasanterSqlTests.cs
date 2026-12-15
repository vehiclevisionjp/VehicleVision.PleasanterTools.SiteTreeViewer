using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class PleasanterSqlTests
{
    private static PleasanterSql Sql(int? tenant = null, string schema = "Implem.Pleasanter") =>
        new(new PleasanterOptions(DatabaseProvider.PostgreSql, "Host=x", schema, tenant));

    [Fact]
    public void スキーマ名と表名を引用して修飾する()
    {
        Assert.Contains("FROM \"Implem.Pleasanter\".\"Sites\"", Sql().Sites, StringComparison.Ordinal);
        Assert.Contains("FROM \"other\".\"Sites\"", Sql(schema: "other").Sites, StringComparison.Ordinal);
    }

    [Fact]
    public void 発行するSQLは_すべてSELECTだけ()
    {
        var sql = Sql(tenant: 1);
        string[] all = [sql.Sites, sql.Inheritances, sql.SitePermissions, sql.Depts, sql.Groups, sql.Users, sql.GroupMembers, sql.LinkCandidates, sql.DeletedSites];
        Assert.All(all, s =>
        {
            Assert.StartsWith("SELECT ", s, StringComparison.Ordinal);
            foreach (var word in new[] { "INSERT ", "UPDATE ", "DELETE ", "DROP ", "ALTER ", "TRUNCATE ", "CREATE " })
            {
                Assert.DoesNotContain(word, s, StringComparison.OrdinalIgnoreCase);
            }
        });
    }

    [Fact]
    public void サイトの権限は_Sitesに結合して_レコード単位の権限を除く()
    {
        var sql = Sql().SitePermissions;
        Assert.Contains("INNER JOIN \"Implem.Pleasanter\".\"Sites\" s ON s.\"SiteId\" = p.\"ReferenceId\"", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void テナントを指定した時だけ_テナントで絞る()
    {
        Assert.DoesNotContain("TenantId", Sql().Sites, StringComparison.Ordinal);
        Assert.Contains("WHERE \"TenantId\" = 3", Sql(tenant: 3).Sites, StringComparison.Ordinal);
        Assert.Contains("WHERE s.\"TenantId\" = 3", Sql(tenant: 3).SitePermissions, StringComparison.Ordinal);
        Assert.Contains("AND \"TenantId\" = 3", Sql(tenant: 3).LinkCandidates, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    public void PostgreSQL以外は_まだ対応しない旨で断る(DatabaseProvider provider) =>
        Assert.Throws<NotSupportedException>(() => new PleasanterSql(new PleasanterOptions(provider, "x")));
}
