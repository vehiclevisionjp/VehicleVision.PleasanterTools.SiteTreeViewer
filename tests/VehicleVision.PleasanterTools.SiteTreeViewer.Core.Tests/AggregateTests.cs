using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class AggregateTests
{
    private const string Source =
        """{"Links":[{"ColumnName":"ClassA","SiteId":2,"Lookups":[{"From":"Title","To":"ClassB","Type":"Value","Overwrite":false}]},{"ColumnName":"ClassC","SiteId":9},{"ColumnName":"ClassD","SiteId":8}],"Summaries":[{"Id":1,"SiteId":2,"DestinationColumn":"NumA","LinkColumn":"ClassA","Type":"Total","SourceColumn":"NumB"},{"Id":2,"SiteId":2,"DestinationColumn":"NumC","LinkColumn":"ClassX","Type":"Count"},{"Id":3,"SiteId":9,"DestinationColumn":"NumA","LinkColumn":"ClassC","Type":"Count"},{"Id":4,"SiteId":8,"DestinationColumn":"NumA","LinkColumn":"ClassD","Type":"Count"}]}""";

    private static readonly SiteNode[] Sites = [new(1, 0, "元", "Results"), new(2, 0, "先", "Results"), new(3, 0, "無関係", "Results"), new(4, 0, "壊れ", "Results")];

    [Fact]
    public void 集計は_リンクの組が無ければ働かない()
    {
        var parsed = AggregateLayer.Parse(Source);

        Assert.Null(parsed.Error);
        Assert.Equal(
            [AggregateState.Active, AggregateState.NoLink, AggregateState.Active, AggregateState.Active],
            parsed.Summaries.Select(s => s.State));
        Assert.Equal(2, parsed.Summaries[0].DestinationSiteId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("""{"Summaries":null}""")]
    [InlineData("""{"Summaries":[1,{"SiteId":"x"},{"SiteId":0}]}""")]
    public void 空_null_形の違う設定は_例外にせず_0件にする(string? json) => Assert.Empty(AggregateLayer.Parse(json).Summaries);

    [Fact]
    public void 壊れた設定は_エラーとして返す() => Assert.NotNull(AggregateLayer.Parse("{").Error);

    [Fact]
    public void 印は_集計先_集計元_コピーの向きで付き_ゴミ箱と見つからない相手は警告になる()
    {
        SiteSettingsRaw[] candidates =
        [
            new(1, "元", "Results", Source),
            new(4, "壊れ", "Results", "{"),
            new(99, "ツリー外", "Results", Source),
        ];

        var result = AggregateLayer.Build(Sites, candidates, GoneSites.FromIds([9]));

        Assert.Equal([1L, 2L, 4L], result.Nodes.Keys.Order());
        Assert.Equal("集計先 4・コピー元 1", result.Nodes[1].SubLabel);
        Assert.Equal("関係 5", result.Nodes[1].Badge!.Label);
        Assert.Equal("warn", result.Nodes[1].Corner!.State);
        Assert.Equal("集計元 2・コピー先 1", result.Nodes[2].SubLabel);
        Assert.Null(result.Nodes[2].Corner);
        Assert.Equal("不明", result.Nodes[4].Badge!.Label);
        var items = result.Details[1].SelectMany(s => s.Items).Select(i => i.Value).ToList();
        Assert.Contains(items, v => v.Contains("集計先がゴミ箱にある", StringComparison.Ordinal));
        Assert.Contains(items, v => v.Contains("集計先が見つからない", StringComparison.Ordinal));
        Assert.Contains(items, v => v.Contains("入力済みは上書きしない", StringComparison.Ordinal));
        Assert.Contains(result.Notes, n => n.Contains("1 件", StringComparison.Ordinal));
    }

    [Fact]
    public void 見つからない時は_注記を出す()
    {
        var result = AggregateLayer.Build(Sites, [], GoneSites.None);

        Assert.Empty(result.Nodes);
        Assert.Contains(result.Notes, n => n.Contains("見つからない", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "\"SiteSettings\" LIKE '%\"Summaries\"%' OR \"SiteSettings\" LIKE '%\"Lookups\"%') AND \"TenantId\" = 3 ORDER BY \"SiteId\"")]
    [InlineData(DatabaseProvider.SqlServer, "[SiteSettings] LIKE '%\"Summaries\"%' OR [SiteSettings] LIKE '%\"Lookups\"%') AND [TenantId] = 3 ORDER BY [SiteId]")]
    [InlineData(DatabaseProvider.MySql, "`SiteSettings` LIKE '%\"Summaries\"%' OR `SiteSettings` LIKE '%\"Lookups\"%') AND `TenantId` = 3 ORDER BY `SiteId`")]
    public void 候補のSQLは_3方言でSELECTだけ_テナントで絞る(DatabaseProvider provider, string tail)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 3)).AggregateCandidates;

        Assert.EndsWith(tail, sql, StringComparison.Ordinal);
        ReadOnlyGuard.EnsureSelectOnly(sql);
        Assert.DoesNotContain('{', sql);
    }
}
