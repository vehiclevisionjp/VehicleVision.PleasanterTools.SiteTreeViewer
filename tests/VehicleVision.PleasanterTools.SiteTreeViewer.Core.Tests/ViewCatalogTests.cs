using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Views;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class ViewCatalogTests
{
    [Fact]
    public void 画面に出すビューは_ツリー_点検_ERの順()
    {
        var views = ViewCatalog.All.Where(v => v.Available).OrderBy(v => v.Order).Select(v => v.Id);
        Assert.Equal(["tree", "inspection", "er"], views);
    }

    [Fact]
    public void ビューのIDは重複しない()
    {
        Assert.Equal(ViewCatalog.All.Count, ViewCatalog.All.Select(v => v.Id).Distinct().Count());
    }
}
