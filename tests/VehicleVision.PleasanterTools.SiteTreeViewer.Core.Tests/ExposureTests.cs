using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class ExposureTests
{
    // 1 通常（独自・個別の権限のみ）、2 公開、3 全員に読み取り、4 全員に更新、5 全員に管理（のみ）、6 公開 + 全員に読み取り、
    // 7 全員に更新（独自）、8 7 を承継、9 通常（1 を承継）、10 全員の行だが権限 0、11 フォルダに公開の値、12 承継元がない
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "通常", "Sites"), new(2, 0, "公開", "Results"), new(3, 0, "全員読み取り", "Results"),
        new(4, 0, "全員更新", "Issues"), new(5, 0, "全員管理", "Issues"), new(6, 0, "公開と読み取り", "Wikis"),
        new(7, 0, "更新の元", "Sites"), new(8, 7, "承継", "Results"), new(9, 1, "通常の承継", "Results"),
        new(10, 0, "権限 0", "Results"), new(11, 0, "フォルダ公開", "Sites"), new(12, 0, "孤児", "Results"),
    ];

    private static readonly SiteInheritance[] Inherit =
    [
        new(1, 1), new(2, 2), new(3, 3), new(4, 4), new(5, 5), new(6, 6), new(7, 7), new(8, 7), new(9, 1), new(10, 10), new(11, 11), new(12, 99),
    ];

    private static readonly PermissionRow[] Rows =
    [
        new(1, 0, 0, 2, 255), new(1, 1, 0, 0, 511), // 個別の利用者・組織だけ（全ユーザーなし）
        new(3, 0, 0, -1, 1),
        new(4, 0, 0, -1, 1), new(4, 0, 0, -1, 31),
        new(5, 0, 0, -1, 256),
        new(6, 0, 0, -1, 1),
        new(7, 0, 0, -1, 4),
        new(10, 0, 0, -1, 0),
    ];

    private static readonly SitePublish[] Publish = [new(2, true), new(6, true), new(11, true), new(1, false), new(3, false)];

    private static LayerResult Build() => ExposureLayer.Build(Sites, Inherit, Rows, Publish);

    [Theory]
    [InlineData(0, ExposureLevel.None)]
    [InlineData(1, ExposureLevel.Read)]
    [InlineData(1 | 16 | 32, ExposureLevel.Read)]
    [InlineData(2, ExposureLevel.Write)]
    [InlineData(1 | 4, ExposureLevel.Write)]
    [InlineData(1 | 8, ExposureLevel.Write)]
    [InlineData(64, ExposureLevel.Write)]
    [InlineData(31, ExposureLevel.Write)]
    [InlineData(128, ExposureLevel.Manage)]
    [InlineData(256, ExposureLevel.Manage)]
    [InlineData(511, ExposureLevel.Manage)]
    public void 権限の種別から_強さを分ける(long type, ExposureLevel expected) =>
        Assert.Equal(expected, ExposureLayer.Classify(type));

    [Fact]
    public void 通常のサイトには印を付けない_個別の権限だけ_公開の値が偽_権限0の全員の行も付けない()
    {
        var result = Build();

        Assert.DoesNotContain(1L, result.Nodes.Keys);
        Assert.DoesNotContain(9L, result.Nodes.Keys); // 通常のサイトを承継
        Assert.DoesNotContain(10L, result.Nodes.Keys);
        Assert.DoesNotContain(12L, result.Nodes.Keys);
        Assert.DoesNotContain(1L, result.Details.Keys);
    }

    [Fact]
    public void 公開だけのサイトは_公開の印と読み取りのみの根拠を出す()
    {
        var result = Build();

        Assert.Equal("公開", result.Nodes[2].SubLabel);
        Assert.Equal("warn", result.Nodes[2].Corner!.State);
        Assert.Equal("public", result.Nodes[2].Corner!.Icon);
        var item = Assert.Single(Assert.Single(result.Details[2]).Items);
        Assert.Contains("ログインなし", item.Value);
        Assert.Contains("読み取りのみ", item.Value);
    }

    [Fact]
    public void 全ユーザーへの付与は_権限の強さで印が変わる()
    {
        var result = Build();

        Assert.Equal("全員: 読み取り", result.Nodes[3].SubLabel);
        Assert.Equal(("unknown", "groups"), (result.Nodes[3].Corner!.State, result.Nodes[3].Corner!.Icon));
        Assert.Equal("全員: 更新以上", result.Nodes[4].SubLabel);
        Assert.Equal(("deny", "edit"), (result.Nodes[4].Corner!.State, result.Nodes[4].Corner!.Icon));
        Assert.Equal("全員: 管理", result.Nodes[5].SubLabel);
        Assert.Equal(("deny", "admin_panel_settings"), (result.Nodes[5].Corner!.State, result.Nodes[5].Corner!.Icon));
        // 同じサイトに行が 2 つ: 根拠は 1 行ずつ、強さは合算
        Assert.Equal(2, Assert.Single(result.Details[4]).Items.Count);
    }

    [Fact]
    public void 公開と全員の読み取りがあるサイトは_公開の印を出し_サブ行に両方を書く()
    {
        var result = Build();

        Assert.Equal("公開・全員: 読み取り", result.Nodes[6].SubLabel);
        Assert.Equal("public", result.Nodes[6].Corner!.Icon);
        Assert.Equal(2, Assert.Single(result.Details[6]).Items.Count);
    }

    [Fact]
    public void 承継しているサイトは_承継元の全員の行を根拠にする_公開は承継しない()
    {
        var result = Build();

        Assert.Equal("全員: 更新以上（承継）", result.Nodes[8].SubLabel);
        Assert.Equal("deny", result.Nodes[8].Corner!.State);
        var section = Assert.Single(result.Details[8]);
        Assert.Contains("更新の元", section.Title);
        Assert.Contains("承継元 ID 7 の権限の行", Assert.Single(section.Items).Label);
        // 公開は、そのサイト自身の値だけ（承継元が公開でも、承継しているサイトは公開にならない）
        var inheritPublic = ExposureLayer.Build(Sites, Inherit, Rows, [new(7, true)]);
        Assert.DoesNotContain("公開", inheritPublic.Nodes[8].SubLabel);
    }

    [Fact]
    public void 画面から設定できない種類の公開は_印を付け_注記を添える()
    {
        var result = Build();

        Assert.Equal("公開", result.Nodes[11].SubLabel);
        Assert.NotNull(Assert.Single(result.Details[11]).Note);
        Assert.Null(Assert.Single(result.Details[2]).Note);
    }

    [Fact]
    public void 見つからないときの注記と_公開があるときの契約の注意()
    {
        var none = ExposureLayer.Build(Sites, Inherit, [], []);
        Assert.Empty(none.Nodes);
        Assert.Contains("見つからない", Assert.Single(none.Notes));

        var some = Build();
        Assert.Contains(some.Notes, n => n.Contains("契約"));
    }

    [Fact]
    public async Task 読み取りは_必要な表だけを一度ずつ()
    {
        var reader = new FakeReader();
        var layer = new ExposureLayer();

        var result = await layer.LoadAsync(new LayerContext(reader), new Dictionary<string, string>(), CancellationToken.None);

        Assert.Equal("exposure", result.LayerId);
        Assert.Equal(["inheritances", "permissions", "publish", "sites"], reader.Calls.Order().ToList());
        Assert.DoesNotContain("users", reader.Calls);
    }

    [Fact]
    public void 定義は_既存の_ID_と重ならない()
    {
        var def = new ExposureLayer().Definition;
        Assert.Equal("exposure", def.Id);
        Assert.Empty(def.Parameters);
        Assert.DoesNotContain(def.Id, new[] { "inheritance", "permissions", "access", "inspection" });
    }
}
