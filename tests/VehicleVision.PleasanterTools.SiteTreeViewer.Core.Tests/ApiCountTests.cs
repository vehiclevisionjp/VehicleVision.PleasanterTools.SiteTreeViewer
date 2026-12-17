using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class ApiCountTests
{
    [Fact]
    public void 数が1以上でツリーにあるサイトだけに印を付ける()
    {
        var sites = new List<SiteNode> { new(1, 0, "a", "Sites"), new(2, 1, "b", "Sites"), new(3, 1, "c", "Sites") };
        var counts = new List<SiteApiCount>
        {
            new(1, 12, new DateTime(2026, 12, 17)),
            new(2, 0, new DateTime(2026, 12, 17)),
            new(99, 5, new DateTime(2026, 12, 17)),
        };

        var result = ApiCountLayer.Build(sites, counts);

        var mark = Assert.Single(result.Nodes);
        Assert.Equal(1, mark.Key);
        Assert.Equal("API 12", mark.Value.Badge!.Label);
        Assert.Equal("API 12（2026-12-17）", mark.Value.SubLabel);
        Assert.Contains(result.Details[1][0].Items, i => i.Label == "集計日" && i.Value == "2026-12-17");
    }

    [Fact]
    public void 既定の日付と空の日付は不明にする()
    {
        Assert.Null(ApiCountLayer.DateText(null));
        Assert.Null(ApiCountLayer.DateText(new DateTime(1900, 1, 1)));
        var result = ApiCountLayer.Build([new(1, 0, "a", "Sites")], [new(1, 3, null)]);
        Assert.Equal("API 3", result.Nodes[1].SubLabel);
    }

    [Fact]
    public void 印がないときは注記を出す()
    {
        var result = ApiCountLayer.Build([new(1, 0, "a", "Sites")], []);

        Assert.Empty(result.Nodes);
        Assert.Contains(result.Notes, n => n.Contains("見つからない"));
    }
}
