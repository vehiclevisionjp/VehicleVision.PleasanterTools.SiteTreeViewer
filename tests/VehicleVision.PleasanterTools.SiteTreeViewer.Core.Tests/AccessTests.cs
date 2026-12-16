using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Access;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>利用者のアクセス（実効権限）と逆引き。評価の規則は、Pleasanter 1.5.11.0 の実機とソースで確かめたもの（_documents/利用者のアクセスと逆引き.md）。</summary>
public sealed class AccessTests
{
    // 1001 総務（全ユーザー 読み取り・営業部 読み書き）─ 1005 配下（1001 を承継）
    // 1002 営業（本人 101 管理者・営業部 読み取り）、1003 開発（親グループ 3 読み取り・開発部 更新のみ）
    // 1004 秘密（無効グループ 4・無効な旧部門 12・無効な利用者 104）、1006 祖父グループ 5（読み書き）
    // 1007 権限の行なし、1008 全ユーザーの作成のみ、1009 未展開のグループ 6、1010 別テナントのグループ 99 だけ
    private static readonly SiteNode[] Sites =
    [
        new(1001, 0, "総務", "Sites"), new(1002, 1001, "営業", "Results"), new(1003, 1001, "開発", "Issues"),
        new(1004, 0, "秘密", "Results"), new(1005, 1001, "総務の配下", "Wikis"), new(1006, 1003, "祖父", "Results"),
        new(1007, 0, "行なし", "Results"), new(1008, 0, "作成のみ", "Results"), new(1009, 0, "未展開", "Results"),
        new(1010, 0, "他テナント", "Results"),
    ];

    private static readonly SiteInheritance[] Inherit =
    [
        new(1001, 1001), new(1002, 1002), new(1003, 1003), new(1004, 1004), new(1005, 1001),
        new(1006, 1006), new(1007, 1007), new(1008, 1008), new(1009, 1009), new(1010, 1010),
    ];

    private static readonly PermissionRow[] Rows =
    [
        new(1001, 0, 0, -1, 1), new(1001, 10, 0, 0, 31),
        new(1002, 0, 0, 101, 511), new(1002, 10, 0, 0, 1),
        new(1003, 0, 3, 0, 1), new(1003, 11, 0, 0, 4),
        new(1004, 0, 4, 0, 1), new(1004, 12, 0, 0, 1), new(1004, 0, 0, 104, 1),
        new(1006, 0, 5, 0, 31),
        new(1008, 0, 0, -1, 2),
        new(1009, 0, 6, 0, 1),
        new(1010, 0, 99, 0, 1),
    ];

    private static readonly DeptInfo[] Depts =
    [
        new(10, "D10", "営業部", false), new(11, "D11", "開発部", false), new(12, "D12", "旧部門", true),
    ];

    private static readonly GroupInfo[] Groups =
    [
        new(1, "全社", false), new(2, "開発子", false), new(3, "開発親", false), new(4, "無効G", true),
        new(5, "開発祖父", false), new(6, "未展開", false),
    ];

    // グループ 2 の構成員 102 は、親 3・祖父 5 へ ChildGroup = true で展開済み。親 6 は GroupChildren にあるが、展開されていない
    private static readonly GroupMember[] Members =
    [
        new(1, 10, 0), new(1, 12, 0),
        new(2, 0, 102), new(3, 0, 102, true), new(5, 0, 102, true),
        new(4, 0, 101), new(5, 0, 105), new(99, 0, 106),
    ];

    private static readonly GroupChild[] Children = [new(3, 2), new(5, 3), new(6, 2)];

    private static readonly UserInfo Alice = new(101, "alice", "アリス", 10, false);
    private static readonly UserInfo Bob = new(102, "bob", "ボブ", 11, false);
    private static readonly UserInfo Carol = new(103, "carol", "キャロル", 12, false);
    private static readonly UserInfo Dave = new(104, "dave", "デイブ", 10, true);
    private static readonly UserInfo Erin = new(105, "erin", "エリン", 0, false);
    private static readonly UserInfo Zed = new(106, "zed", "ゼッド", 0, false);
    private static readonly UserInfo[] Users = [Alice, Bob, Carol, Dave, Erin, Zed];

    private static AccessEvaluator EvaluatorFor(UserInfo user) => new(user, Depts, Groups, Members);

    private static AccessData Data() => new(Sites, Inherit, Rows, Depts, Groups, Users, Members, Children);

    private static Dictionary<long, string> Corners(UserInfo user) =>
        AccessLayer.Build(Sites, Inherit, Rows, user, EvaluatorFor(user)).Nodes.ToDictionary(p => p.Key, p => p.Value.Corner!.State);

    [Fact]
    public void 本人と組織と全ユーザーの行を合わせ_承継した配下も同じ可否になる()
    {
        var alice = Corners(Alice);

        Assert.Equal("ok", alice[1001]);   // 全ユーザー + 営業部
        Assert.Equal("ok", alice[1005]);   // 1001 を承継
        Assert.Equal("ok", alice[1002]);   // 本人 + 営業部
        Assert.Equal("deny", alice[1003]);
        Assert.Equal("deny", alice[1007]); // 権限の行なし
        Assert.Equal("deny", alice[1008]); // 全ユーザーだが、作成だけ（読み取りのビットがない）
    }

    [Fact]
    public void 無効なグループは効かず_所属組織が無効なら_組織の行は効かないが_全ユーザーは効く()
    {
        Assert.Equal("deny", Corners(Alice)[1004]);   // 無効グループの構成員
        var carol = Corners(Carol);
        Assert.Equal("deny", carol[1004]);            // 旧部門（無効）の行は効かない
        Assert.Equal("ok", carol[1001]);              // 全ユーザーは効く
        var carolRows = EvaluatorFor(Carol).Evaluate(Rows.Where(r => r.ReferenceId == 1001));
        Assert.DoesNotContain(carolRows.Reasons, r => r.Source == AccessSource.Dept);
    }

    [Fact]
    public void 無効な利用者は_直接の行があっても不可()
    {
        Assert.Equal("deny", Corners(Dave)[1004]);
        Assert.Equal("deny", Corners(Dave)[1001]);
        Assert.Equal("無効なユーザー", EvaluatorFor(Dave).Evaluate(Rows.Where(r => r.ReferenceId == 1004)).Blocked);
    }

    [Fact]
    public void 入れ子のグループは_展開済みの行を読み_入れ子として理由に出す()
    {
        var bob = EvaluatorFor(Bob);
        var nested = bob.Evaluate(Rows.Where(r => r.ReferenceId == 1003));
        Assert.True(nested.CanRead);
        Assert.Equal(5, nested.Bits); // 親グループ 1 + 開発部 4
        Assert.Contains(nested.Reasons, r => r.Kind == "nested" && r.Label.Contains("入れ子", StringComparison.Ordinal));
        Assert.Contains(nested.Reasons, r => r.Kind == "dept");

        var grand = bob.Evaluate(Rows.Where(r => r.ReferenceId == 1006));
        Assert.Equal(31, grand.Bits);
        Assert.Equal("nested", Assert.Single(grand.Reasons).Kind);

        // 直接の構成員は「構成員」、展開されていない定義（GroupChildren だけ）は権限にならない
        Assert.Equal("group", Assert.Single(EvaluatorFor(Erin).Evaluate(Rows.Where(r => r.ReferenceId == 1006)).Reasons).Kind);
        Assert.False(bob.Evaluate(Rows.Where(r => r.ReferenceId == 1009)).CanRead);
    }

    [Fact]
    public void 組織が構成員のグループ_経由は_利用者の所属組織が有効なときだけ()
    {
        var viaDept = EvaluatorFor(Alice).Evaluate([new PermissionRow(1, 0, 1, 0, 1)]);
        Assert.Equal("group", Assert.Single(viaDept.Reasons).Kind);
        Assert.Contains("所属組織", viaDept.Reasons[0].Label, StringComparison.Ordinal);
        Assert.False(EvaluatorFor(Carol).Evaluate([new PermissionRow(1, 0, 1, 0, 1)]).CanRead); // 12 は無効
    }

    [Fact]
    public void テナント管理者の利用者は_サイトの読み取りの特例を受けない()
    {
        // TenantManager の列は、評価の入力にそもそも無い（Pleasanter も、サイトの読み取りには使わない）。行がなければ読めない
        Assert.False(EvaluatorFor(new UserInfo(200, "tmgr", "管理者", 0, false)).Evaluate(Rows.Where(r => r.ReferenceId == 1002)).CanRead);
    }

    [Fact]
    public void 相手を解決できないグループの構成員は_可にせず_判定できないとする()
    {
        var result = EvaluatorFor(Zed).Evaluate(Rows.Where(r => r.ReferenceId == 1010));
        Assert.False(result.CanRead);
        Assert.True(result.Undecidable);
        Assert.Equal("unknown", Corners(Zed)[1010]);
        Assert.Equal("deny", Corners(Alice)[1010]); // 構成員でなければ、決められないことにはならない
    }

    [Fact]
    public void 読み取りのある理由には_経由が出て_未確認の範囲が注記に入る()
    {
        var result = AccessLayer.Build(Sites, Inherit, Rows, Alice, EvaluatorFor(Alice));
        Assert.StartsWith("経由:", result.Nodes[1001].SubLabel, StringComparison.Ordinal);
        Assert.Contains(result.Notes, n => n.StartsWith("未確認:", StringComparison.Ordinal) && n.Contains("レコード単位", StringComparison.Ordinal));
        Assert.Contains(result.Notes, n => n.Contains("特権ユーザー", StringComparison.Ordinal));
    }

    [Fact]
    public void 逆引き_利用者は_読み取りのあるサイトだけを理由つきで返す()
    {
        var result = AccessReverse.ForUser(Data(), 101);
        Assert.Equal("alice", result.Target.LoginId);
        Assert.Equal(Sites.Length, result.Total);
        Assert.Equal([1001, 1002, 1005], result.Sites.Select(s => s.SiteId).Order());
        Assert.All(result.Sites, s => Assert.Equal("ok", s.State));
        Assert.Contains(result.Sites.Single(s => s.SiteId == 1002).Reasons, r => r.Kind == "self");
        Assert.Equal("総務 / 営業", result.Sites.Single(s => s.SiteId == 1002).Path);
        Assert.Contains(result.Unverified, n => n.Contains("特権ユーザー", StringComparison.Ordinal));

        var zed = AccessReverse.ForUser(Data(), 106);
        Assert.Equal("unknown", Assert.Single(zed.Sites, s => s.SiteId == 1010).State);
        Assert.Throws<ArgumentException>(() => AccessReverse.ForUser(Data(), 999));
    }

    [Fact]
    public void 逆引き_組織は_組織の行と_組織が構成員のグループの行だけで_全ユーザーを含まない()
    {
        var sales = AccessReverse.ForDept(Data(), 10);
        Assert.Equal([1001, 1002, 1005], sales.Sites.Select(s => s.SiteId).Order());
        Assert.DoesNotContain(sales.Sites.SelectMany(s => s.Reasons), r => r.Kind is "all" or "self");
        Assert.DoesNotContain(sales.Sites, s => s.SiteId == 1008);

        var disabled = AccessReverse.ForDept(Data(), 12);
        Assert.Empty(disabled.Sites);
        Assert.Equal("disabled", disabled.Target.Status);
        Assert.Throws<ArgumentException>(() => AccessReverse.ForDept(Data(), 999));
    }

    [Fact]
    public void 逆引き_グループは_自身の行と_展開済みの親グループの行を返し_未展開の親は含めず注記する()
    {
        var child = AccessReverse.ForGroup(Data(), 2);
        // 子グループ 2 自身の行はない。親 3（展開済み）・祖父 5（展開済み）の行が入る。親 6 は未展開
        Assert.Equal([1003, 1006], child.Sites.Select(s => s.SiteId).Order());
        Assert.All(child.Sites.SelectMany(s => s.Reasons), r => Assert.Equal("nested", r.Kind));
        Assert.DoesNotContain(child.Sites, s => s.SiteId == 1009);
        Assert.Contains(child.Notes, n => n.Contains("展開されていない", StringComparison.Ordinal));

        var parent = AccessReverse.ForGroup(Data(), 3);
        var own = Assert.Single(parent.Sites, s => s.SiteId == 1003);
        Assert.Equal("group", Assert.Single(own.Reasons).Kind);

        var disabled = AccessReverse.ForGroup(Data(), 4);
        Assert.Empty(disabled.Sites);
        Assert.Equal("disabled", disabled.Target.Status);
    }

    [Fact]
    public void 逆引き_承継元が見つからないサイトは_可にせず_注記する()
    {
        var data = Data() with { Inheritances = [.. Inherit.Where(i => i.SiteId != 1002), new SiteInheritance(1002, 9999)] };
        var result = AccessReverse.ForUser(data, 101);
        Assert.DoesNotContain(result.Sites, s => s.SiteId == 1002);
        Assert.Contains(result.Notes, n => n.Contains("承継元が見つからない", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 点検レイヤーは_読み取りを持たず_要求のコンテキストの読み取りを使う()
    {
        var reader = new FakeReader();
        await new InspectionLayer().LoadAsync(new LayerContext(reader), new Dictionary<string, string>(), CancellationToken.None);
        Assert.Contains("sites", reader.Calls);
    }
}
