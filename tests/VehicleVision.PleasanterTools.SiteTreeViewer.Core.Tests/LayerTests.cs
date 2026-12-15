using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class LayerTests
{
    // 1 営業部門（独自） ─ 2 案件 ─ 3 案件一覧 / 4 アーカイブ ─ 5 過去案件（独自）、6 顧客（独自）、10 共有メモ（7 を承継）
    // 7 経理（独自） ─ 8 請求、9 給与（独自）、20 孤児（承継元 99 が存在しない）
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "営業部門", "Sites"), new(2, 1, "案件", "Sites"), new(3, 2, "案件一覧", "Issues"),
        new(4, 2, "アーカイブ", "Sites"), new(5, 4, "過去案件", "Results"), new(6, 1, "顧客", "Results"),
        new(7, 0, "経理", "Sites"), new(8, 7, "請求", "Results"), new(9, 7, "給与", "Sites"),
        new(10, 1, "共有メモ", "Wikis"), new(20, 1, "孤児", "Results"),
    ];

    private static readonly SiteInheritance[] Inherit =
    [
        new(1, 1), new(2, 1), new(3, 1), new(4, 1), new(5, 5), new(6, 6),
        new(7, 7), new(8, 7), new(9, 9), new(10, 7), new(20, 99),
    ];

    private static readonly PermissionRow[] Rows =
    [
        new(1, 1, 0, 0, 31), new(1, 0, 1, 0, 511), new(1, 0, 0, 2, 1),
        new(5, 0, 0, 3, 255),
        new(6, 0, 1, 0, 31), new(6, 0, 0, -1, 1),
        new(7, 2, 0, 0, 31),
        new(9, 0, 0, 2, 1),
    ];

    [Fact]
    public void 承継状態は_承継元ごとにまとまりを作り_独自設定と承継を見分ける()
    {
        var result = InheritanceLayer.Build(Sites, Inherit);

        Assert.Equal("独自設定", result.Nodes[1].SubLabel);
        Assert.Equal("営業部門から承継", result.Nodes[3].SubLabel);
        Assert.Equal("1", result.Nodes[3].Group);
        Assert.Equal("solid", result.Nodes[3].Branch);
        Assert.Equal("1", result.Nodes[1].Group); // 承継元自身も同じまとまり
        Assert.Contains(result.Groups, g => g.Key == "1" && g.SiteId == 1);
        Assert.Contains(result.Groups, g => g.Key == "7");
        // 承継しているサイトのいない独自設定（顧客・給与）は、まとまりを作らない
        Assert.Null(result.Nodes[6].Group);
        Assert.DoesNotContain(result.Groups, g => g.Key is "6" or "9");
    }

    [Fact]
    public void 親の承継を切ったサイトは_点線とハサミの印_最上位の独自設定には印を付けない()
    {
        var result = InheritanceLayer.Build(Sites, Inherit);

        Assert.Equal("dotted", result.Nodes[5].Branch);
        Assert.Equal("✂", result.Nodes[5].BranchSymbol);
        Assert.Equal("✂", result.Nodes[9].BranchSymbol);
        Assert.Equal("dotted", result.Nodes[1].Branch);
        Assert.Null(result.Nodes[1].BranchSymbol);
    }

    [Fact]
    public void 親とは別のサイトから承継するサイトと_承継元が見つからないサイトに印を付ける()
    {
        var result = InheritanceLayer.Build(Sites, Inherit);

        Assert.Equal("経理から承継", result.Nodes[10].SubLabel);
        Assert.Equal("↗", result.Nodes[10].BranchSymbol);
        Assert.Equal("7", result.Nodes[10].Group);
        Assert.Equal("承継元不明", result.Nodes[20].SubLabel);
        Assert.Equal("？", result.Nodes[20].BranchSymbol);
        Assert.Null(result.Nodes[20].Group);
        Assert.Contains(result.Details[20].SelectMany(s => s.Items), i => i.Value.Contains("見つからない", StringComparison.Ordinal));
    }

    [Fact]
    public void 詳細は_承継元へのリンクと_承継しているサイトの一覧を持つ()
    {
        var result = InheritanceLayer.Build(Sites, Inherit);

        var chain = result.Details[3].First(s => s.Title == "承継状態").Items;
        Assert.Contains(chain, i => i.Label == "承継元" && i.SiteId == 1);
        var inheritors = result.Details[1].First(s => s.Title == "承継の連鎖").Items;
        Assert.Contains(inheritors, i => i.Label == "承継しているサイト" && i.Value == "3 件");
    }

    [Fact]
    public void 権限の中身は_独自設定のサイトだけにピルを付け_承継するサイトは承継元の中身を詳細に出す()
    {
        var names = new PrincipalNames(
            [new DeptInfo(1, "sales", "営業部", false), new DeptInfo(2, "acct", "経理部", true)],
            [new GroupInfo(1, "営業マネージャー", false)],
            [new UserInfo(2, "alice", "田中 花子", 1, false), new UserInfo(3, "bob", "鈴木 一郎", 2, false)]);
        var result = PermissionsLayer.Build(Sites, Inherit, Rows, names);

        Assert.Equal("権限 3", result.Nodes[1].Badge?.Label);
        Assert.False(result.Nodes.ContainsKey(3));
        Assert.Equal("権限 1", result.Nodes[9].Badge?.Label);
        var inherited = Assert.Single(result.Details[3]);
        Assert.Contains("営業部門 から承継", inherited.Title, StringComparison.Ordinal);
        Assert.Equal(3, inherited.Items.Count);
        Assert.Contains(inherited.Items, i => i.Label == "組織: 営業部" && i.Value.StartsWith("読み書き", StringComparison.Ordinal));
        Assert.Contains(inherited.Items, i => i.Label == "グループ: 営業マネージャー" && i.Value.StartsWith("管理者", StringComparison.Ordinal));
        Assert.Contains(result.Details[7].Single().Items, i => i.Label.Contains("経理部", StringComparison.Ordinal) && i.Label.Contains("[無効]", StringComparison.Ordinal));
        Assert.Contains("全ユーザー", result.Details[6].Single().Items[0].Label, StringComparison.Ordinal);
    }

    [Fact]
    public void 権限の行がない承継元は_注記を出し_承継元が無いサイトは見つからない旨を出す()
    {
        var names = new PrincipalNames([], [], []);
        var result = PermissionsLayer.Build(Sites, Inherit, [], names);

        Assert.Equal("権限 0", result.Nodes[1].Badge?.Label);
        Assert.NotNull(result.Details[1].Single().Note);
        Assert.Contains("見つからない", result.Details[20].Single().Title, StringComparison.Ordinal);
    }

    private static (UserInfo User, AccessEvaluator Evaluator) Evaluator(UserInfo user, bool deptDisabled = false, bool groupDisabled = false) =>
        (user, new AccessEvaluator(
            user,
            [new DeptInfo(1, "sales", "営業部", false), new DeptInfo(2, "acct", "経理部", deptDisabled)],
            [new GroupInfo(1, "営業マネージャー", groupDisabled)],
            [new GroupMember(1, 0, 2), new GroupMember(1, 2, 0)]));

    private static Dictionary<long, bool> CanRead(UserInfo user, AccessEvaluator evaluator) =>
        AccessLayer.Build(Sites, Inherit, Rows, user, evaluator).Nodes.ToDictionary(p => p.Key, p => p.Value.Corner!.State == "ok");

    [Fact]
    public void 組織_グループ経由_本人_全ユーザーの行のビットを合わせて_読めるかを決める()
    {
        var (alice, ev) = Evaluator(new UserInfo(2, "alice", "田中 花子", 1, false));
        var read = CanRead(alice, ev);

        Assert.True(read[1]);   // 組織 営業部 ＋ グループ（直接のユーザー）＋ 本人
        Assert.True(read[3]);   // 承継
        Assert.False(read[5]);  // 独自設定。aliceの行はない
        Assert.True(read[6]);   // 全ユーザー
        Assert.False(read[7]);
        Assert.False(read[8]);
        Assert.True(read[9]);   // 本人の読み取り
        Assert.False(read[10]); // 経理を承継
    }

    [Fact]
    public void グループのメンバーが組織の場合は_その組織の利用者も入る_組織が無効なら入らない()
    {
        var (bob, ev) = Evaluator(new UserInfo(3, "bob", "鈴木 一郎", 2, false));
        var read = CanRead(bob, ev);
        Assert.True(read[1]);   // グループのメンバーに 経理部 → 営業部門の管理者
        Assert.True(read[5]);   // 本人の行
        Assert.True(read[7]);   // 組織 経理部

        var (bob2, disabledDept) = Evaluator(new UserInfo(3, "bob", "鈴木 一郎", 2, false), deptDisabled: true);
        var read2 = CanRead(bob2, disabledDept);
        Assert.False(read2[1]);
        Assert.False(read2[7]);
        Assert.True(read2[5]);
    }

    [Fact]
    public void 無効なグループは権限に含めず_無効な利用者は全サイトで不可()
    {
        var (alice, ev) = Evaluator(new UserInfo(2, "alice", "田中 花子", 1, false), groupDisabled: true);
        var result = AccessLayer.Build(Sites, Inherit, Rows, alice, ev);
        Assert.DoesNotContain(result.Details[1].SelectMany(s => s.Items), i => i.Label.Contains("グループ", StringComparison.Ordinal));

        var (gone, evGone) = Evaluator(new UserInfo(2, "alice", "田中 花子", 1, true));
        Assert.All(CanRead(gone, evGone).Values, can => Assert.False(can));
    }

    [Fact]
    public void アクセス不可は薄く表示し_承継元が無いサイトは判定できないとする()
    {
        var (alice, ev) = Evaluator(new UserInfo(2, "alice", "田中 花子", 1, false));
        var result = AccessLayer.Build(Sites, Inherit, Rows, alice, ev);

        Assert.True(result.Nodes[5].Dim);
        Assert.Equal("lock", result.Nodes[5].Corner!.Icon);
        Assert.False(result.Nodes[1].Dim);
        Assert.Equal("unknown", result.Nodes[20].Corner!.State);
        Assert.True(result.Nodes[20].Dim);
        Assert.Contains(result.Notes, n => n.Contains("特権ユーザー", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 利用者のアクセスは_利用者の指定が必須()
    {
        var layer = new AccessLayer();
        var context = new LayerContext(new FakeReader());
        await Assert.ThrowsAsync<ArgumentException>(() => layer.LoadAsync(context, new Dictionary<string, string>(), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => layer.LoadAsync(context, new Dictionary<string, string> { ["userId"] = "abc" }, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => layer.LoadAsync(context, new Dictionary<string, string> { ["userId"] = "999" }, CancellationToken.None));
    }

    [Fact]
    public async Task レイヤーは_有効にされた時だけ_必要な表を読む()
    {
        var reader = new FakeReader();
        var context = new LayerContext(reader);

        await new InheritanceLayer().LoadAsync(context, new Dictionary<string, string>(), CancellationToken.None);

        Assert.Equal(["sites", "inheritances"], reader.Calls.Order().Reverse());
        Assert.DoesNotContain("permissions", reader.Calls);
        Assert.DoesNotContain("users", reader.Calls);

        await new PermissionsLayer().LoadAsync(context, new Dictionary<string, string>(), CancellationToken.None);
        Assert.Equal(1, reader.Calls.Count(c => c == "sites")); // 同じ要求の中では、同じ表を読み直さない
        Assert.Contains("permissions", reader.Calls);
    }

    [Fact]
    public void 登録は_ID順に並び_同じIDの二重登録を拒む()
    {
        var registry = new LayerRegistry([new AccessLayer(), new InheritanceLayer(), new PermissionsLayer()]);
        Assert.Equal(["inheritance", "permissions", "access"], registry.Definitions.Select(d => d.Id));
        Assert.NotNull(registry.Find("access"));
        Assert.Null(registry.Find("unknown"));
        Assert.Throws<InvalidOperationException>(() => new LayerRegistry([new InheritanceLayer(), new InheritanceLayer()]));
    }
}
