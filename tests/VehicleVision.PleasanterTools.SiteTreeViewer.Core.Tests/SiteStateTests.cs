using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class SiteStateTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 9, 30, 0);

    [Theory]
    [InlineData(true, 5, true)]
    [InlineData(true, 0, false)]
    [InlineData(true, null, false)]
    [InlineData(false, 5, false)]
    public void ロック中は_利用者が実在し_時刻が範囲にある時だけ(bool hasTime, int? user, bool expected) =>
        Assert.Equal(expected, SiteStateLayer.IsLocked(hasTime ? Now : null, user));

    [Fact]
    public void 範囲外の時刻は_ロック中にしない()
    {
        Assert.False(SiteStateLayer.IsLocked(new DateTime(1899, 12, 31), 5));
        Assert.False(SiteStateLayer.IsLocked(new DateTime(2100, 1, 2), 5));
    }

    [Theory]
    [InlineData("""{"AllowLockTable":true,"HistoryOnGrid":true}""", true, true)]
    [InlineData("""{"AllowLockTable":false}""", false, false)]
    [InlineData("""{"AllowLockTable":"true"}""", false, false)]
    [InlineData("", false, false)]
    public void 設定の真偽だけを読む(string json, bool allow, bool history)
    {
        var parsed = SiteStateLayer.Parse(json);

        Assert.Equal((allow, history), (parsed.AllowLockTable, parsed.HistoryOnGrid));
        Assert.Null(parsed.Error);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    public void 壊れた設定は_エラーとして返す(string json) => Assert.NotNull(SiteStateLayer.Parse(json).Error);

    [Fact]
    public void 印は_ツリーにあるサイトの状態だけに付く()
    {
        SiteNode[] sites = [new(1, 0, "a", "Results"), new(2, 0, "b", "Results"), new(3, 0, "c", "Results"), new(4, 0, "d", "Results")];
        SiteStateRow[] states =
        [
            new(1, 3, Now, 5, true),
            new(2, 1, Now, null, false),
            new(3, 2, null, null, false),
            new(4, 1, Now, 99, false),
            new(50, 1, Now, 5, true),
        ];
        SiteSettingsRaw[] candidates =
        [
            new(2, "b", "Results", """{"AllowLockTable":true}"""),
            new(3, "c", "Results", """{"HistoryOnGrid":true}"""),
            new(4, "d", "Results", "{"),
        ];
        UserInfo[] users = [new(5, "tanaka", "田中", 1, false)];

        var result = SiteStateLayer.Build(sites, states, candidates, users);

        Assert.Equal([1L, 2L, 3L, 4L], result.Nodes.Keys.Order());
        Assert.Equal("ロック中・キャッシュ", result.Nodes[1].SubLabel);
        Assert.Equal("ロック中", result.Nodes[1].Badge!.Label);
        Assert.Contains(result.Details[1].SelectMany(s => s.Items), i => i.Value.StartsWith("田中・2026-12-17 09:30", StringComparison.Ordinal));
        Assert.Equal("ロック許可", result.Nodes[2].SubLabel);
        Assert.Equal("状態 1", result.Nodes[2].Badge!.Label);
        Assert.Equal("履歴を一覧に表示", result.Nodes[3].SubLabel);
        Assert.Contains(result.Details[4].SelectMany(s => s.Items), i => i.Value.Contains("見つからない", StringComparison.Ordinal));
        Assert.Contains(result.Notes, n => n.Contains("1 件", StringComparison.Ordinal));
    }

    [Fact]
    public void 何もない時は_注記を出す()
    {
        var result = SiteStateLayer.Build([new(1, 0, "a", "Sites")], [new(1, 1, null, null, false)], [], []);

        Assert.Empty(result.Nodes);
        Assert.Contains(result.Notes, n => n.Contains("見つからない", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    public void SQLは_3方言でSELECTだけ_テナントで絞る(DatabaseProvider provider)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 3));

        foreach (var text in new[] { sql.SiteStates, sql.SiteStateSettingsCandidates })
        {
            ReadOnlyGuard.EnsureSelectOnly(text);
            Assert.DoesNotContain('{', text);
            Assert.Contains("3", text, StringComparison.Ordinal);
        }
    }
}
