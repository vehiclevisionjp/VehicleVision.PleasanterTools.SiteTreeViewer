using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class SettingsPresenceTests
{
    private const string Full =
        """{"EditorColumnHash":{"General":["A","B"],"Tab1":["C"]},"Tabs":[{"Id":1}],"Sections":[],"GridColumns":["A","B","C"],"FilterColumns":["A"],"TitleColumns":["A"],"Views":[{"Id":1,"Name":"v"},{"Id":2}],"Notifications":[{"Id":1,"Address":"SECRET","Token":"SECRET"},{"Id":2,"Disabled":true}],"Reminders":[{"Id":1,"Disabled":true}],"Processes":[{"Id":1,"Notifications":[{"Id":1}]}],"StatusControls":[{"Id":1}],"Exports":[{"Id":1}]}""";

    [Fact]
    public void 区分ごとの件数と停止中の件数を数え_空の区分は出さない()
    {
        var parsed = SettingsPresenceLayer.Parse(Full);

        Assert.Null(parsed.Error);
        var byKey = parsed.Entries.ToDictionary(e => e.Key);
        Assert.False(byKey.ContainsKey("Sections"));
        Assert.Equal(3, byKey["EditorColumnHash"].Count);
        Assert.Equal(3, byKey["GridColumns"].Count);
        Assert.Equal(2, byKey["Views"].Count);
        Assert.Equal(new SettingEntry("Notifications", 2, 1), byKey["Notifications"]);
        Assert.Equal(new SettingEntry("Reminders", 1, 1), byKey["Reminders"]);
        Assert.Equal(new SettingEntry("Processes", 1, 0), byKey["Processes"]);
        Assert.Equal(11, parsed.Entries.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"Views":null,"Notifications":{},"GridColumns":"a","EditorColumnHash":[1],"Reminders":[1,"a",null]}""")]
    public void 空_null_形の違う設定は_例外にせず_0件にする(string? json)
    {
        var parsed = SettingsPresenceLayer.Parse(json);

        Assert.Null(parsed.Error);
        Assert.Empty(parsed.Entries);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    public void 壊れた設定は_エラーとして返す(string json) => Assert.NotNull(SettingsPresenceLayer.Parse(json).Error);

    [Fact]
    public void 印は_ツリーにあるサイトだけに付き_中身を出さない()
    {
        SiteNode[] sites = [new(1, 0, "a", "Results"), new(2, 0, "b", "Results"), new(3, 0, "c", "Results"), new(4, 0, "d", "Results")];
        SiteSettingsRaw[] candidates =
        [
            new(1, "a", "Results", Full),
            new(2, "b", "Results", """{"Reminders":[{"Id":1,"Disabled":true,"Body":"SECRET"}]}"""),
            new(3, "c", "Results", "{"),
            new(4, "d", "Results", """{"Notifications":[]}"""),
            new(99, "gone", "Results", Full),
        ];

        var result = SettingsPresenceLayer.Build(sites, candidates);

        Assert.Equal([1L, 2L, 3L], result.Nodes.Keys.Order());
        Assert.Equal("設定 11", result.Nodes[1].Badge!.Label);
        Assert.Equal("tune", result.Nodes[1].Badge!.Icon);
        Assert.Equal("設定: エディタ・タブ・一覧・絞り込み ほか 7", result.Nodes[1].SubLabel);
        Assert.Equal("設定: リマインダー", result.Nodes[2].SubLabel);
        Assert.Equal("不明", result.Nodes[3].Badge!.Label);
        var items = result.Details[2].SelectMany(s => s.Items).ToList();
        Assert.Equal("1 件（すべて停止中）", Assert.Single(items).Value);
        Assert.DoesNotContain(result.Details.Values.SelectMany(d => d).SelectMany(s => s.Items), i => (i.Label + i.Value).Contains("SECRET", StringComparison.Ordinal));
        Assert.Contains(result.Notes, n => n.Contains("1 件", StringComparison.Ordinal));
    }

    [Fact]
    public void 見つからない時は_注記を出す()
    {
        var result = SettingsPresenceLayer.Build([new(1, 0, "a", "Sites")], []);

        Assert.Empty(result.Nodes);
        Assert.Contains(result.Notes, n => n.Contains("見つからない", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "\"SiteSettings\" LIKE '%\"Exports\"%') AND \"TenantId\" = 3 ORDER BY \"SiteId\"")]
    [InlineData(DatabaseProvider.SqlServer, "[SiteSettings] LIKE '%\"Exports\"%') AND [TenantId] = 3 ORDER BY [SiteId]")]
    [InlineData(DatabaseProvider.MySql, "`SiteSettings` LIKE '%\"Exports\"%') AND `TenantId` = 3 ORDER BY `SiteId`")]
    public void 候補のSQLは_3方言でSELECTだけ_テナントで絞る(DatabaseProvider provider, string tail)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 3)).SettingsPresenceCandidates;

        Assert.EndsWith(tail, sql, StringComparison.Ordinal);
        ReadOnlyGuard.EnsureSelectOnly(sql);
        Assert.DoesNotContain('{', sql);
    }
}
