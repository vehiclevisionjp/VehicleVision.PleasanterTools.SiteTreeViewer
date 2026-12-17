using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>3 つの DB の方言ごとに、SQL の文字列を比べる（接続しない純粋な組み立て）。</summary>
public sealed class DialectSqlTests
{
    private static PleasanterSql Sql(DatabaseProvider provider, string schema, int? tenant = null) =>
        new(new PleasanterOptions(provider, "x", schema, tenant));

    [Fact]
    public void ツリーのSQLは_方言ごとの引用とスキーマで組み立つ()
    {
        Assert.Equal(
            "SELECT \"SiteId\", \"ParentId\", \"Title\", \"ReferenceType\" FROM \"" + PleasanterOptions.DefaultSchema + "\".\"Sites\"  ORDER BY \"SiteId\"",
            Sql(DatabaseProvider.PostgreSql, PleasanterOptions.DefaultSchema).Sites);
        Assert.Equal(
            "SELECT [SiteId], [ParentId], [Title], [ReferenceType] FROM [dbo].[Sites]  ORDER BY [SiteId]",
            Sql(DatabaseProvider.SqlServer, "dbo").Sites);
        Assert.Equal(
            "SELECT `SiteId`, `ParentId`, `Title`, `ReferenceType` FROM `pleasanter`.`Sites`  ORDER BY `SiteId`",
            Sql(DatabaseProvider.MySql, "pleasanter").Sites);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "\"a\".\"Sites\" s ON s.\"SiteId\" = p.\"ReferenceId\" WHERE s.\"TenantId\" = 5")]
    [InlineData(DatabaseProvider.SqlServer, "[a].[Sites] s ON s.[SiteId] = p.[ReferenceId] WHERE s.[TenantId] = 5")]
    [InlineData(DatabaseProvider.MySql, "`a`.`Sites` s ON s.`SiteId` = p.`ReferenceId` WHERE s.`TenantId` = 5")]
    public void サイトの権限は_方言ごとの結合とテナント条件(DatabaseProvider provider, string expected) =>
        Assert.Contains(expected, Sql(provider, "a", 5).SitePermissions, StringComparison.Ordinal);

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "WHERE \"SiteId\" = ANY(@ids)")]
    [InlineData(DatabaseProvider.SqlServer, "WHERE [SiteId] IN @ids")]
    [InlineData(DatabaseProvider.MySql, "WHERE `SiteId` IN @ids")]
    public void 削除済みサイトの検索は_PostgreSQLだけANYで_他はIN_の展開(DatabaseProvider provider, string expected)
    {
        var sql = Sql(provider, "a").DeletedSites;
        Assert.EndsWith(expected, sql, StringComparison.Ordinal);
        Assert.Contains("Sites_deleted", sql, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    public void 一覧のSQLは_行の順序を固定する_DBごとの既定の順序に頼らない(DatabaseProvider provider)
    {
        var sql = Sql(provider, "a", 1);
        string[] lists = [sql.Sites, sql.Inheritances, sql.SitePermissions, sql.Depts, sql.Groups, sql.Users, sql.GroupMembers, sql.GroupChildren, sql.Tenants, sql.LinkCandidates];
        Assert.All(lists, s => Assert.Contains(" ORDER BY ", s, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "SELECT \"SiteId\", \"Publish\" FROM \"a\".\"Sites\" WHERE \"TenantId\" = 3 ORDER BY \"SiteId\"")]
    [InlineData(DatabaseProvider.SqlServer, "SELECT [SiteId], [Publish] FROM [a].[Sites] WHERE [TenantId] = 3 ORDER BY [SiteId]")]
    [InlineData(DatabaseProvider.MySql, "SELECT `SiteId`, `Publish` FROM `a`.`Sites` WHERE `TenantId` = 3 ORDER BY `SiteId`")]
    public void 公開の設定は_方言ごとの引用で_SELECTだけ_テナントで絞る(DatabaseProvider provider, string expected)
    {
        var sql = Sql(provider, "a", 3).SitePublish;
        Assert.Equal(expected, sql);
        ReadOnlyGuard.EnsureSelectOnly(sql);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "FROM \"a\".\"Sites\" WHERE \"SiteSettings\" LIKE '%ColumnAccessControls%' AND \"TenantId\" = 3 ORDER BY \"SiteId\"")]
    [InlineData(DatabaseProvider.SqlServer, "FROM [a].[Sites] WHERE [SiteSettings] LIKE '%ColumnAccessControls%' AND [TenantId] = 3 ORDER BY [SiteId]")]
    [InlineData(DatabaseProvider.MySql, "FROM `a`.`Sites` WHERE `SiteSettings` LIKE '%ColumnAccessControls%' AND `TenantId` = 3 ORDER BY `SiteId`")]
    public void 項目の権限の候補は_特殊文字のないLIKEで_SELECTだけ_テナントで絞る(DatabaseProvider provider, string expected)
    {
        var sql = Sql(provider, "a", 3).ColumnAccessCandidates;
        Assert.Contains(expected, sql, StringComparison.Ordinal);
        ReadOnlyGuard.EnsureSelectOnly(sql);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    public void リンクの候補は_LIKEの角括弧を逃がして_3方言で同じ意味にする(DatabaseProvider provider)
    {
        var sql = Sql(provider, "a", 1).LinkCandidates;
        Assert.Contains("LIKE '%![%' ESCAPE '!'", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("'%[[%'", sql, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    public void どの方言でも_全SQLはSELECTだけで_検査を通り_引用の取り残しがない(DatabaseProvider provider)
    {
        var sql = Sql(provider, "a", 1);
        string[] all = [sql.Probe, sql.Sites, sql.Inheritances, sql.SitePermissions, sql.Depts, sql.Groups, sql.Users, sql.GroupMembers, sql.GroupChildren, sql.Tenants, sql.LinkCandidates, sql.DeletedSites];
        Assert.All(all, s =>
        {
            ReadOnlyGuard.EnsureSelectOnly(s);
            Assert.DoesNotContain('{', s);
        });

        // 識別子は、その方言の引用符だけで囲む（PostgreSQL は " ・ SQL Server は [ ] ・ MySQL は `）
        Assert.All(all.Where(s => s != sql.Probe), s =>
        {
            Assert.Contains(provider switch { DatabaseProvider.PostgreSql => "\"", DatabaseProvider.SqlServer => "[", _ => "`" }, s, StringComparison.Ordinal);
            if (provider is not DatabaseProvider.SqlServer)
            {
                Assert.DoesNotContain("[SiteId]", s, StringComparison.Ordinal);
            }
        });
    }

    [Theory]
    [InlineData("SELECT 1", true)]
    [InlineData("select [a] from [b]", true)]
    [InlineData("SELECT [Updated] FROM [Sites_deleted]", true)]
    [InlineData("DELETE FROM [Sites]", false)]
    [InlineData("SELECT 1; DROP TABLE x", false)]
    [InlineData("SELECT * INTO t FROM x", false)]
    [InlineData("UPDATE x SET a = 1", false)]
    [InlineData("EXEC sp_who", false)]
    [InlineData("WITH x AS (SELECT 1) DELETE FROM y", false)]
    public void 読み取り専用の検査は_SELECT以外を断る(string sql, bool allowed)
    {
        if (allowed)
        {
            ReadOnlyGuard.EnsureSelectOnly(sql);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => ReadOnlyGuard.EnsureSelectOnly(sql));
        }
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "SET TRANSACTION READ ONLY")]
    [InlineData(DatabaseProvider.MySql, "START TRANSACTION READ ONLY")]
    [InlineData(DatabaseProvider.SqlServer, null)]
    public void DB側の読み取り専用は_方言ごとで_SQL_Serverには仕組みがない(DatabaseProvider provider, string? expected) =>
        Assert.Equal(expected, ReadOnlyGuard.BeginReadOnly(provider));
}
