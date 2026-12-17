using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class ScriptTests
{
    private const string Active =
        """{"Scripts":[{"Id":1,"Title":"表示","All":true,"Body":"alert(1)"},{"Id":2,"Title":"止","New":true,"Disabled":true,"Body":"x"},{"Id":3,"Title":"空","All":true,"Body":""},{"Id":4,"Title":"場所なし","Body":"y"}],"ServerScripts":[{"Id":1,"Name":"n","BeforeCreate":true,"Body":"z"},{"Id":2,"Title":"共有","Shared":true,"Body":"s"},{"Id":3,"Title":"契機なし","Body":"t"}]}""";

    [Fact]
    public void 状態は_停止_本文なし_場所なしを区別し_本文を持たない()
    {
        var parsed = ScriptLayer.Parse(Active);

        Assert.Null(parsed.Error);
        Assert.Equal(
            [ScriptState.Active, ScriptState.Disabled, ScriptState.EmptyBody, ScriptState.NoTrigger],
            parsed.Scripts.Select(s => s.State));
        Assert.Equal(["すべての画面"], parsed.Scripts[0].Targets);
        Assert.Equal([ScriptState.Active, ScriptState.Active, ScriptState.NoTrigger], parsed.ServerScripts.Select(s => s.State));
        Assert.Equal("n", parsed.ServerScripts[0].Title);
        Assert.Equal(["BeforeCreate"], parsed.ServerScripts[0].Targets);
        Assert.True(parsed.ServerScripts[1].Shared);
        Assert.Null(typeof(ScriptEntry).GetProperty("Body"));
    }

    [Fact]
    public void サイト全体の停止は_すべてを停止中にする()
    {
        var parsed = ScriptLayer.Parse("""{"ScriptsAllDisabled":true,"Scripts":[{"Id":1,"All":true,"Body":"a"}],"ServerScripts":[{"Id":1,"BeforeCreate":true,"Body":"a"}]}""");

        Assert.Equal(ScriptState.AllDisabled, Assert.Single(parsed.Scripts).State);
        Assert.Equal(ScriptState.Active, Assert.Single(parsed.ServerScripts).State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"Scripts":null,"ServerScripts":{}}""")]
    [InlineData("""{"Scripts":[1,"a",null]}""")]
    public void 空_null_形の違う設定は_例外にせず_0件にする(string? json)
    {
        var parsed = ScriptLayer.Parse(json);

        Assert.Null(parsed.Error);
        Assert.Empty(parsed.Scripts);
        Assert.Empty(parsed.ServerScripts);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    public void 壊れた設定は_エラーとして返す(string json) => Assert.NotNull(ScriptLayer.Parse(json).Error);

    [Fact]
    public void 印は_ツリーにあるサイトだけに付き_件数と本文のない詳細を返す()
    {
        SiteNode[] sites = [new(1, 0, "a", "Results"), new(2, 0, "b", "Results"), new(3, 0, "c", "Results"), new(4, 0, "d", "Results")];
        SiteSettingsRaw[] candidates =
        [
            new(1, "a", "Results", Active),
            new(2, "b", "Results", """{"Scripts":[{"Id":1,"Disabled":true,"All":true,"Body":"SECRET"}]}"""),
            new(3, "c", "Results", "{"),
            new(99, "gone", "Results", Active),
        ];

        var result = ScriptLayer.Build(sites, candidates);

        Assert.Equal([1L, 2L, 3L], result.Nodes.Keys.Order());
        Assert.Equal("スクリプト 1・サーバー 2（停止 4）", result.Nodes[1].SubLabel);
        Assert.Equal("有効 3", result.Nodes[1].Badge!.Label);
        Assert.Equal("code", result.Nodes[1].Badge!.Icon);
        Assert.Equal("スクリプト停止", result.Nodes[2].SubLabel);
        Assert.Equal("停止中", result.Nodes[2].Badge!.Label);
        Assert.Equal("code_off", result.Nodes[2].Badge!.Icon);
        Assert.Equal("不明", result.Nodes[3].Badge!.Label);
        Assert.DoesNotContain(result.Details[1].SelectMany(s => s.Items), i => (i.Label + i.Value).Contains("alert", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Details[2].SelectMany(s => s.Items), i => (i.Label + i.Value).Contains("SECRET", StringComparison.Ordinal));
        Assert.Contains(result.Notes, n => n.Contains("1 件", StringComparison.Ordinal));
    }

    [Fact]
    public void 見つからない時は_注記を出す()
    {
        var result = ScriptLayer.Build([new(1, 0, "a", "Sites")], []);

        Assert.Empty(result.Nodes);
        Assert.Contains(result.Notes, n => n.Contains("見つからない", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "\"SiteSettings\" LIKE '%\"Scripts\"%' OR \"SiteSettings\" LIKE '%\"ServerScripts\"%') AND \"TenantId\" = 3 ORDER BY \"SiteId\"")]
    [InlineData(DatabaseProvider.SqlServer, "[SiteSettings] LIKE '%\"Scripts\"%' OR [SiteSettings] LIKE '%\"ServerScripts\"%') AND [TenantId] = 3 ORDER BY [SiteId]")]
    [InlineData(DatabaseProvider.MySql, "`SiteSettings` LIKE '%\"Scripts\"%' OR `SiteSettings` LIKE '%\"ServerScripts\"%') AND `TenantId` = 3 ORDER BY `SiteId`")]
    public void 候補のSQLは_3方言でSELECTだけ_テナントで絞る(DatabaseProvider provider, string tail)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 3)).ScriptCandidates;

        Assert.EndsWith(tail, sql, StringComparison.Ordinal);
        ReadOnlyGuard.EnsureSelectOnly(sql);
        Assert.DoesNotContain('{', sql);
    }
}
