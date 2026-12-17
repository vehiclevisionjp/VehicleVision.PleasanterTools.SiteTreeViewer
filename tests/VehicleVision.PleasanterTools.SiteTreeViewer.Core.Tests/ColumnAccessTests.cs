using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class ColumnAccessTests
{
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "設定あり", "Results"), new(2, 0, "設定なし", "Results"), new(3, 0, "壊れた設定", "Results"), new(4, 1, "承継だけ", "Results"),
    ];

    private static PrincipalNames Names() =>
        new([new DeptInfo(5, "D", "営業部", false)], [new GroupInfo(7, "管理者", true)], [new UserInfo(9, "taro", "太郎", 5, false)]);

    private const string Settings =
        """
        {"Columns":[{"ColumnName":"ClassA","LabelText":"部門"}],
         "ReadColumnAccessControls":[{"ColumnName":"ClassA","Depts":[5],"Groups":[7],"Users":[9,-1],"Type":5}],
         "CreateColumnAccessControls":[{"ColumnName":"ClassB","RecordUsers":["Manager"]}],
         "UpdateColumnAccessControls":[{"ColumnName":"DescriptionA"},{"Depts":[1]},{"ColumnName":"NumA","Type":"Read, Update"}]}
        """;

    [Fact]
    public void 設定のJSONから_種類ごとの項目の権限を取り出す_名前が無い行は読み飛ばす()
    {
        var result = ColumnAccessExtractor.Extract(Settings);

        Assert.Null(result.Error);
        Assert.Equal(4, result.Rules.Count);
        var read = result.Rules.Single(r => r.Kind == "Read");
        Assert.Equal("部門", read.Label);
        Assert.Equal([5], read.Depts);
        Assert.Equal([9, -1], read.Users);
        Assert.Equal(5, read.Type);
        Assert.Equal(["Manager"], result.Rules.Single(r => r.Kind == "Create").RecordUsers);
        Assert.True(result.Rules.Single(r => r.ColumnName == "DescriptionA").IsOpen);
        Assert.Equal(5, result.Rules.Single(r => r.ColumnName == "NumA").Type);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"ReadColumnAccessControls":null}""")]
    [InlineData("""{"ReadColumnAccessControls":"x"}""")]
    public void 設定が無い_配列でない場合は_空で返す(string? json) =>
        Assert.Empty(ColumnAccessExtractor.Extract(json).Rules);

    [Theory]
    [InlineData("{broken")]
    [InlineData("[1]")]
    public void 壊れた設定は_例外にせず_エラーで返す(string json) =>
        Assert.NotNull(ColumnAccessExtractor.Extract(json).Error);

    [Fact]
    public void 設定があるサイトだけに印を付ける_承継しているだけのサイト_ツリーに無いサイトは付けない()
    {
        var candidates = new SiteSettingsRaw[]
        {
            new(1, "設定あり", "Results", Settings),
            new(3, "壊れた設定", "Results", "{broken"),
            new(99, "ゴミ箱", "Results", Settings),
        };

        var result = ColumnAccessLayer.Build(Sites, candidates, Names());

        Assert.Equal([1L], result.Nodes.Keys.ToArray());
        var mark = result.Nodes[1];
        Assert.Equal("4", mark.Badge!.Label);
        Assert.Equal("項目の権限: 読み取り 1・作成 1・更新 2", mark.SubLabel);
        Assert.Contains(result.Notes, n => n.Contains("1 件", StringComparison.Ordinal));
        Assert.DoesNotContain(2, result.Nodes.Keys.Select(k => (int)k));
    }

    [Fact]
    public void 詳細欄に_相手の名前と_全ユーザーの注意と_制限なしの形を出す()
    {
        var result = ColumnAccessLayer.Build(Sites, [new(1, "設定あり", "Results", Settings)], Names());

        var items = result.Details[1].Single().Items;
        var read = items.Single(i => i.Label.StartsWith("読み取り", StringComparison.Ordinal));
        Assert.Equal("読み取り: ClassA（部門）", read.Label);
        Assert.Contains("組織: 営業部", read.Value, StringComparison.Ordinal);
        Assert.Contains("グループ: 管理者 [無効]", read.Value, StringComparison.Ordinal);
        Assert.Contains("ユーザー: 太郎（taro）", read.Value, StringComparison.Ordinal);
        Assert.Contains("全ユーザー（ログイン済みの全員", read.Value, StringComparison.Ordinal);
        Assert.Contains("読み取り・更新", read.Value, StringComparison.Ordinal);
        Assert.Contains("レコードの Manager", items.Single(i => i.Label.StartsWith("作成", StringComparison.Ordinal)).Value, StringComparison.Ordinal);
        Assert.Contains("制限なし", items.Single(i => i.Label.EndsWith("DescriptionA", StringComparison.Ordinal)).Value, StringComparison.Ordinal);
    }

    [Fact]
    public void 設定のあるサイトが無ければ_注記を出す()
    {
        var result = ColumnAccessLayer.Build(Sites, [], Names());

        Assert.Empty(result.Nodes);
        Assert.Single(result.Notes);
    }

    [Fact]
    public void 定義は_ID_アイコン_並び順を持つ()
    {
        var def = new ColumnAccessLayer().Definition;
        Assert.Equal("columnaccess", def.Id);
        Assert.Equal("view_column", def.Icon);
        Assert.Empty(def.Parameters);
    }
}
