using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>レコード単位の権限の有無（Issue #52）。定義は _documents/レコード単位の権限.md。</summary>
public sealed class RecordPermissionTests
{
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "ルート", "Sites"),
        new(2, 1, "課題", "Issues"),
        new(3, 1, "結果", "Results"),
        new(4, 1, "印なし", "Results"),
    ];

    private static PleasanterSql Sql(DatabaseProvider provider, int? tenant = null) =>
        new(new PleasanterOptions(provider, "x", "a", tenant));

    [Fact]
    public void 権限の行を持つレコードがあるサイトにだけ_件数の印を付ける()
    {
        var result = RecordPermissionLayer.Build(Sites, [new(2, 3, 5, 0)], []);

        var mark = Assert.Single(result.Nodes);
        Assert.Equal(2, mark.Key);
        Assert.Equal("3 件", mark.Value.Badge!.Label);
        Assert.Contains("3 件", mark.Value.SubLabel, StringComparison.Ordinal);
        var item = Assert.Single(Assert.Single(result.Details[2]).Items);
        Assert.Contains("5 行", item.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void 全ユーザー宛ての行は_詳細に別に出す()
    {
        var result = RecordPermissionLayer.Build(Sites, [new(3, 1, 2, 1)], []);

        Assert.Contains(Assert.Single(result.Details[3]).Items, i => i.Label == "全ユーザーへの付与");
    }

    [Fact]
    public void ゴミ箱のレコードにだけ残る権限は_ゴミ箱の印にし_生きた分があれば詳細に併記する()
    {
        var trashOnly = RecordPermissionLayer.Build(Sites, [], [new(2, 1, 1, 0)]);
        Assert.Equal("ゴミ箱 1", trashOnly.Nodes[2].Badge!.Label);

        var both = RecordPermissionLayer.Build(Sites, [new(3, 2, 2, 0)], [new(3, 1, 1, 0)]);
        Assert.Equal("2 件", both.Nodes[3].Badge!.Label);
        Assert.Equal(2, Assert.Single(both.Details[3]).Items.Count);
    }

    [Fact]
    public void ツリーに無いサイトと_行の無い集計は_無視し_何も無ければ注記を出す()
    {
        var result = RecordPermissionLayer.Build(Sites, [new(99, 1, 1, 0), new(2, 0, 0, 0)], [new(98, 1, 1, 0)]);

        Assert.Empty(result.Nodes);
        Assert.Contains("見つかりません", Assert.Single(result.Notes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "\"a\".\"Items\" i ON i.\"ReferenceId\" = p.\"ReferenceId\" AND i.\"ReferenceType\" <> 'Sites'")]
    [InlineData(DatabaseProvider.SqlServer, "[a].[Items] i ON i.[ReferenceId] = p.[ReferenceId] AND i.[ReferenceType] <> 'Sites'")]
    [InlineData(DatabaseProvider.MySql, "`a`.`Items` i ON i.`ReferenceId` = p.`ReferenceId` AND i.`ReferenceType` <> 'Sites'")]
    public void 集計のSQLは_Itemsのレコードだけを結合し_SELECTだけ_テナントはSitesで絞る(DatabaseProvider provider, string join)
    {
        var sql = Sql(provider, 4);
        foreach (var text in new[] { sql.RecordPermissionSummaries, sql.TrashedRecordPermissionSummaries })
        {
            ReadOnlyGuard.EnsureSelectOnly(text);
            Assert.Contains(" GROUP BY ", text, StringComparison.Ordinal);
            Assert.Contains(" ORDER BY ", text, StringComparison.Ordinal);
            Assert.Contains("TenantId", text, StringComparison.Ordinal);
        }

        Assert.Contains(join, sql.RecordPermissionSummaries, StringComparison.Ordinal);
        Assert.Contains("Items_deleted", sql.TrashedRecordPermissionSummaries, StringComparison.Ordinal);
        Assert.DoesNotContain("Items_deleted", sql.RecordPermissionSummaries, StringComparison.Ordinal);
        Assert.DoesNotContain("TenantId", Sql(provider).RecordPermissionSummaries, StringComparison.Ordinal);
    }
}
