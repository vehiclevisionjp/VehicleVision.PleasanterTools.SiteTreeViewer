using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class StampTests
{
    private static readonly UserInfo[] Users =
    [
        new(1, "admin", "管理者", 0, false),
        new(2, "old", "退職者", 0, true),
    ];

    [Fact]
    public void 利用者は_有効_無効_見つからないに分かれる()
    {
        var map = Users.ToDictionary(u => u.UserId);

        Assert.Equal(StampUserState.Active, StampLayer.Classify(1, map));
        Assert.Equal(StampUserState.Disabled, StampLayer.Classify(2, map));
        Assert.Equal(StampUserState.NotFound, StampLayer.Classify(99, map));
        Assert.Equal(StampUserState.NotFound, StampLayer.Classify(0, map));
    }

    [Fact]
    public void 印は_ツリーのサイトだけに付き_無効と見つからないだけがピルを持つ()
    {
        SiteNode[] sites = [new(1, 0, "a", "Sites"), new(2, 0, "b", "Sites"), new(3, 0, "c", "Sites")];
        var t = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        SiteStamp[] stamps =
        [
            new(1, 1, 1, t, t),
            new(2, 1, 2, t, null),
            new(3, 99, 1, null, t),
            new(50, 99, 99, t, t),
        ];

        var result = StampLayer.Build(sites, stamps, Users);

        Assert.Equal([1L, 2L, 3L], result.Nodes.Keys.Order());
        Assert.Equal("更新: 管理者", result.Nodes[1].SubLabel);
        Assert.Null(result.Nodes[1].Badge);
        Assert.Equal("無効な利用者", result.Nodes[2].Badge!.Label);
        Assert.Equal("利用者が見つからない", result.Nodes[3].Badge!.Label);
        Assert.Contains(result.Notes, n => n.Contains("2 件", StringComparison.Ordinal));
        var items = result.Details[2].Single().Items;
        Assert.Equal("退職者（無効）", items.Single(i => i.Label == "更新者").Value);
        Assert.Equal("2026-01-02 03:04:05", items.Single(i => i.Label == "作成日時").Value);
        Assert.Equal("（なし）", items.Single(i => i.Label == "更新日時").Value);
        Assert.Contains("ID 99（見つからない）", result.Details[3].Single().Items.Single(i => i.Label == "作成者").Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "SELECT \"SiteId\", \"Creator\", \"Updator\", \"CreatedTime\", \"UpdatedTime\" FROM \"a\".\"Sites\" WHERE \"TenantId\" = 3 ORDER BY \"SiteId\"")]
    [InlineData(DatabaseProvider.SqlServer, "SELECT [SiteId], [Creator], [Updator], [CreatedTime], [UpdatedTime] FROM [a].[Sites] WHERE [TenantId] = 3 ORDER BY [SiteId]")]
    [InlineData(DatabaseProvider.MySql, "SELECT `SiteId`, `Creator`, `Updator`, `CreatedTime`, `UpdatedTime` FROM `a`.`Sites` WHERE `TenantId` = 3 ORDER BY `SiteId`")]
    public void 読み取りのSQLは_3方言でSELECTだけ_テナントで絞る(DatabaseProvider provider, string expected)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 3)).SiteStamps;

        Assert.Equal(expected, sql);
        ReadOnlyGuard.EnsureSelectOnly(sql);
    }
}
