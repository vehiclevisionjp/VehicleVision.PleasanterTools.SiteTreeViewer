using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class InheritImpactTests
{
    // 1 本部（独自）─ 2 部門フォルダ ─ 3 共有（独自。子 4・5）、4（親 2・3 を承継）、5（親 1・3 を承継）、6 孤立（独自・子なし）、
    // 7 フォルダ ─ 8（親 7・3 を承継。範囲の中の自己完結: 7 は独自で 8 の承継元は 7）
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "本部", "Sites"), new(2, 1, "部門", "Sites"), new(3, 2, "共有", "Sites"),
        new(4, 2, "案件", "Results"), new(5, 1, "顧客", "Results"), new(6, 0, "孤立", "Sites"),
        new(7, 0, "フォルダ", "Sites"), new(8, 7, "内部の子", "Results"),
    ];

    private static readonly SiteInheritance[] Inherit =
    [
        new(1, 1), new(2, 1), new(3, 3), new(4, 3), new(5, 3), new(6, 6), new(7, 7), new(8, 7),
    ];

    private static Dictionary<long, long> Holders => InheritImpact.HolderMap(Inherit);

    [Fact]
    public void 承継の子は_承継元のIDを直接指す自分以外のサイトだけ_親は関係しない()
    {
        var byHolder = InheritImpact.ChildrenByHolder(Sites, Holders);

        Assert.Equal([4L, 5L], byHolder[3].Select(s => s.SiteId));
        Assert.Equal([2L], byHolder[1].Select(s => s.SiteId)); // 2 は、親ではなく承継元として 1 を指す
        Assert.False(byHolder.ContainsKey(6));
        Assert.Equal([8L], byHolder[7].Select(s => s.SiteId));
        Assert.Equal([4L, 5L], InheritImpact.Children(Sites, Holders, 3).Select(s => s.SiteId));
        Assert.Empty(InheritImpact.Children(Sites, Holders, 6));
    }

    [Fact]
    public void 承継元が0や自分自身の行は_子に数えない()
    {
        var holders = new Dictionary<long, long> { [1] = 1, [2] = 0 };
        Assert.Empty(InheritImpact.ChildrenByHolder(Sites, holders));
    }

    [Fact]
    public void 削除の範囲の外に承継の子があれば_その承継元と祖先の削除を止める()
    {
        var blockers = InheritImpact.DeleteBlockers(Sites, InheritImpact.ChildrenByHolder(Sites, Holders));

        // 3 の子 4（3 と同じ部門の下）は、3 を削除しても範囲の外 → 3 は止まる。2 は 3・4 とも範囲の内 → 止まらない
        Assert.Equal([5L], blockers[3].Where(b => b.ChildId == 5).Select(b => b.ChildId));
        Assert.Contains(blockers[3], b => b.ChildId == 4); // 3 を消すと、3 の子孫ではない 4 が残る
        Assert.DoesNotContain(blockers[2], b => b.ChildId == 4);
        Assert.Contains(blockers[2], b => b.ChildId == 5); // 5 は 2 の子孫ではない
        // 1 は、3・4・5 のすべてを含むので止まらない（1 の子の 2 も範囲の中）
        Assert.False(blockers.ContainsKey(1));
        // 7 と、その子 8: 子は、削除の範囲の中
        Assert.False(blockers.ContainsKey(7));
        Assert.False(blockers.ContainsKey(6));
    }

    [Fact]
    public void 親子の輪があっても_止まる()
    {
        SiteNode[] sites = [new(1, 2, "a", "Sites"), new(2, 1, "b", "Sites"), new(3, 0, "c", "Sites")];
        var holders = new Dictionary<long, long> { [1] = 1, [2] = 1, [3] = 1 };
        var blockers = InheritImpact.DeleteBlockers(sites, InheritImpact.ChildrenByHolder(sites, holders));
        Assert.Contains(blockers[1], b => b.ChildId == 3);
        Assert.Equal(3, InheritImpact.Subtree(sites, 1).Count + 1);
    }

    [Fact]
    public void レイヤーは_子を持つ承継元にバッジを付け_削除を止めるサイトに印を付ける()
    {
        var result = InheritImpactLayer.Build(Sites, Holders, new Dictionary<long, HolderReaders>());

        Assert.Equal("子 2・削除不可", result.Nodes[3].Badge!.Label);
        Assert.Equal("block", result.Nodes[3].Badge!.Icon);
        Assert.Equal("削除不可", result.Nodes[2].Badge!.Label);
        Assert.Equal("承継の子 1", result.Nodes[7].Badge!.Label);
        Assert.False(result.Nodes.ContainsKey(6));
        Assert.False(result.Nodes.ContainsKey(8));
    }

    [Fact]
    public void 詳細は_子のID_名前_親の場所と_影響を出し_子のないサイトには子がない旨を出す()
    {
        var readers = new Dictionary<long, HolderReaders>
        {
            [3] = new([new UserInfo(2, "a", "甲", 0, false)], 1, false),
        };
        var result = InheritImpactLayer.Build(Sites, Holders, readers);

        var children = result.Details[3].First(s => s.Title == "承継の子");
        Assert.Contains(children.Items, i => i.Label == "ID 4" && i.Value == "案件（親: 部門（ID 2））" && i.SiteId == 4);
        Assert.Contains(children.Items, i => i.Label == "ID 5" && i.Value.Contains("親: 本部", StringComparison.Ordinal));
        var impact = result.Details[3].First(s => s.Title == "承継元を変えたときの影響");
        Assert.Contains(impact.Items, i => i.Label == "削除" && i.Value.StartsWith("削除できない", StringComparison.Ordinal));
        Assert.Contains(impact.Items, i => i.Value.Contains("1 人（甲（a））", StringComparison.Ordinal));
        Assert.Contains(impact.Items, i => i.Label == "判定できない利用者");

        var removable = result.Details[7].First(s => s.Title == "承継元を変えたときの影響");
        Assert.Contains(removable.Items, i => i.Label == "削除" && i.Value.StartsWith("削除できる", StringComparison.Ordinal));
        Assert.Contains(result.Details[6][0].Items, i => i.Value.StartsWith("なし", StringComparison.Ordinal));
        Assert.Contains(result.Details[4][0].Items, i => i.Label == "同じ承継元の子" && i.Value == "ほか 1 件");
    }

    [Fact]
    public void 利用者の読み取りの可否は_利用者のアクセスと同じ規則で数え_規模が大きければ計算しない()
    {
        PermissionRow[] rows = [new(3, 0, 0, 2, 1), new(3, 1, 0, 0, 31), new(1, 0, 0, 5, 1)];
        UserInfo[] users =
        [
            new(2, "a", "甲", 0, false), new(3, "b", "乙", 1, false), new(4, "c", "丙", 1, true), new(5, "d", "丁", 0, false),
        ];
        DeptInfo[] depts = [new(1, "d1", "営業", false)];

        var result = InheritImpact.ReadersByHolder([3, 1], rows, users, depts, [], []);

        Assert.Equal(["a", "b"], result[3].Readers.Select(u => u.LoginId)); // 丙は無効
        Assert.Equal(["d"], result[1].Readers.Select(u => u.LoginId));
        Assert.False(result[3].Skipped);

        var many = Enumerable.Range(1, 1000).Select(i => new UserInfo(i, $"u{i}", "x", 0, false)).ToList();
        var skipped = InheritImpact.ReadersByHolder(Enumerable.Range(1, 300).Select(i => (long)i).ToList(), [], many, [], [], []);
        Assert.All(skipped.Values, r => Assert.True(r.Skipped));
    }

    [Fact]
    public void 定義は_引数を持たない()
    {
        var layer = new InheritImpactLayer();
        Assert.Equal("inheritimpact", layer.Definition.Id);
        Assert.Empty(layer.Definition.Parameters);
    }
}
