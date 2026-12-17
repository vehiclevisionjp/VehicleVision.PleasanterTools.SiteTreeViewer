using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Views;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class ViewCatalogTests
{
    [Fact]
    public void 画面に出すビューは_ツリー_ER_アクセス_点検_スナップショット_利用者の順()
    {
        var views = ViewCatalog.All.Where(v => v.Available).OrderBy(v => v.Order).Select(v => v.Id);
        Assert.Equal(["tree", "er", "access", "inspection", "snapshot", "usage"], views);
    }

    [Fact]
    public void 利用者のビューだけが_認証を要する()
    {
        Assert.Equal(["usage"], ViewCatalog.All.Where(v => v.RequiresAuth).Select(v => v.Id));
    public void 画面に出すビューは_ツリー_ER_アクセス_組織_点検_スナップショットの順()
    {
        var views = ViewCatalog.All.Where(v => v.Available).OrderBy(v => v.Order).Select(v => v.Id);
        Assert.Equal(["tree", "er", "access", "org", "inspection", "snapshot"], views);
    }

    [Fact]
    public void ビューのIDは重複しない()
    {
        Assert.Equal(ViewCatalog.All.Count, ViewCatalog.All.Select(v => v.Id).Distinct().Count());
    }
}
