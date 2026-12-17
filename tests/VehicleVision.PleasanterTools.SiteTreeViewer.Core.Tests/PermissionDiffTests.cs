using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class PermissionDiffTests
{
    private static readonly UserInfo[] Users =
    [
        new(1, "admin", "管理者", 10, false), new(2, "tanaka", "田中", 10, false), new(3, "suzuki", "鈴木", 20, false), new(4, "old", "退職者", 10, true),
    ];

    private static readonly DeptInfo[] Depts = [new(10, "D10", "営業", false), new(20, "D20", "開発", false)];

    private static PrincipalNames Names => new(Depts, [new GroupInfo(5, "管理グループ", false)], Users);

    private static PermissionRow User(long site, int id, long bits) => new(site, 0, 0, id, bits);

    private static PermissionRow Dept(long site, int id, long bits) => new(site, id, 0, 0, bits);

    [Fact]
    public void 比較は_相手ごとのビットで_片方だけと強さの違いと同じに分ける()
    {
        var left = new[] { User(1, 1, 511), User(1, 2, 1), Dept(1, 10, 31) };
        var right = new[] { User(2, 1, 511), User(2, 2, 31), User(2, -1, 1) };

        var c = PermissionDiff.Compare(left, right);

        Assert.Equal(1, c.SameCount);
        Assert.Equal(1, c.LeftOnlyCount);
        Assert.Equal(1, c.RightOnlyCount);
        Assert.Equal(1, c.BitsDifferCount);
        // 全ユーザー（-1）が先頭、次に組織、利用者
        Assert.Equal([-1, 10, 2], c.Differences.Select(d => d.Principal.Id));
        var differ = c.Differences.Single(d => d.Kind == RowDiffKind.BitsDiffer);
        Assert.Equal(0, differ.LeftOnlyBits);
        Assert.Equal(30, differ.RightOnlyBits);
    }

    [Fact]
    public void ビットが0の行は行なしと同じで_同じ相手の行は和にする()
    {
        var c = PermissionDiff.Compare(
            [User(1, 2, 0), User(1, 3, 1), User(1, 3, 2)],
            [User(2, 3, 3)]);

        Assert.True(c.IsSame);
        Assert.Equal(1, c.SameCount);
    }

    [Fact]
    public void 相手を解釈できない行は_比較に含めず数える()
    {
        var c = PermissionDiff.Compare([new PermissionRow(1, 0, 0, 0, 1), User(1, 1, 1)], [User(2, 1, 1)]);

        Assert.True(c.IsSame);
        Assert.Equal(1, c.LeftUnreadable);
        Assert.Equal(0, c.RightUnreadable);
        Assert.Contains(PermissionDiff.Lines(c, Names, "左", "右"), l => l.Label == "相手を解釈できない行");
    }

    [Fact]
    public void 説明は_相手の名前つきで_上限を超えたら件数にする()
    {
        var left = Enumerable.Range(100, 35).Select(i => User(1, i, 1)).ToList();
        var lines = PermissionDiff.Lines(PermissionDiff.Compare(left, []), Names, "このサイト", "基準のサイト");

        Assert.Equal(1 + PermissionDiff.LineLimit + 1, lines.Count);
        Assert.Contains("このサイトだけ 35 件", lines[0].Value);
        Assert.Equal("ほか 5 件", lines[^1].Value);

        var one = PermissionDiff.Lines(PermissionDiff.Compare([User(1, 2, 1)], [User(2, 2, 31), User(2, -1, 1)]), Names, "このサイト", "基準のサイト");
        Assert.Contains(one, l => l.Label == "全ユーザー: すべてのユーザー" && l.Value.StartsWith("基準のサイトだけ", StringComparison.Ordinal));
        Assert.Contains(one, l => l.Label.Contains("田中", StringComparison.Ordinal) && l.Value.Contains("権限の強さが違う", StringComparison.Ordinal));
    }

    [Fact]
    public void 読み取りの可否が変わる利用者は_前後で求め_無効な利用者を除く()
    {
        // 前: 営業部（10）に読み取り。後: 田中だけ
        var change = PermissionDiff.ReaderChanges(
            [Dept(1, 10, 1)],
            [User(1, 2, 1), User(1, 3, 1)],
            Users,
            Depts,
            [],
            []);

        Assert.Equal(["admin"], change.Lost.Select(u => u.LoginId));
        Assert.Equal(["suzuki"], change.Gained.Select(u => u.LoginId));
        Assert.Equal(0, change.Undecidable);
    }

    [Fact]
    public void 相手を解決できない行がある利用者は_断定せず数だけにする()
    {
        // 利用者 2 は、グループ 9（存在しない）の構成員。前の行にそのグループの読み取りがある
        var change = PermissionDiff.ReaderChanges(
            [new PermissionRow(1, 0, 9, 0, 1)],
            [],
            Users,
            Depts,
            [],
            [new GroupMember(9, 0, 2)]);

        Assert.Empty(change.Lost);
        Assert.Equal(1, change.Undecidable);
    }

    // 1 本部（独自 本部の行）・2 部門（1 を承継）・3 案件（1 を承継。自身の未使用の行あり）・4 別（独自）・5 親の見つからない承継（99）
    private static (SiteNode[] Sites, Dictionary<long, long> Holders, PermissionRow[] Rows) Fixture() =>
    (
        [new(1, 0, "本部", "Sites"), new(2, 1, "部門", "Sites"), new(3, 2, "案件", "Results"), new(4, 0, "別", "Sites"), new(5, 0, "孤立", "Sites")],
        new Dictionary<long, long> { [1] = 1, [2] = 1, [3] = 1, [4] = 4, [5] = 99 },
        [User(1, 1, 511), Dept(1, 10, 1), User(3, 2, 31), User(4, 1, 511), Dept(4, 10, 31), User(4, -1, 1)]);

    private static LayerResult Build(long? against, GoneSites? gone = null)
    {
        var (sites, holders, rows) = Fixture();
        var readers = against is null ? null : new PermissionDiff.ReaderEvaluation(Users, Depts, [], []);
        return PermissionDiffLayer.Build(sites, holders, rows, Names, readers, against, gone);
    }

    [Fact]
    public void 基準を選ばないと_承継しているサイトに切断の内容だけが出て_未使用の行にバッジが付く()
    {
        var result = Build(null);

        Assert.False(result.Details.ContainsKey(1)); // 独自のサイトには出さない
        var s2 = result.Details[2].Single();
        Assert.Contains("承継を切ったときに変わる内容", s2.Title);
        Assert.Contains(s2.Items, i => i.Label == "読み取りの可否" && i.Value.Contains("変わらない") && i.Value.Contains("2 件"));
        Assert.Contains(s2.Items, i => i.Label == "同じ承継元のほかのサイト" && i.Value.Contains("1 件") && i.Value.Contains("子孫 1 件"));
        Assert.False(result.Nodes.ContainsKey(2));
        Assert.Equal("未使用 1", result.Nodes[3].Badge!.Label);
        var s3 = result.Details[3].Single();
        Assert.Contains(s3.Items, i => i.Label == "このサイト自身の使われていない行" && i.Value.Contains("1 件"));
        Assert.Contains(s3.Items, i => i.Label.Contains("田中", StringComparison.Ordinal));
    }

    [Fact]
    public void 承継元が見つからないサイトは_複製できないと示す()
    {
        var result = Build(null, GoneSites.FromIds([99]));

        var item = result.Details[5].Single().Items;
        Assert.Contains(item, i => i.Label == "承継元" && i.Value.Contains("ゴミ箱にある"));
        Assert.Contains(item, i => i.Label == "切断（複製）" && i.Value.Contains("ゴミ箱にある") && i.Value.Contains("複製できない"));
        Assert.False(result.Nodes.ContainsKey(5));
    }

    [Fact]
    public void 基準を選ぶと_承継元の行を実効として比べ_印とバッジを付ける()
    {
        var result = Build(4);

        Assert.Equal("比較の基準", result.Nodes[4].SubLabel);
        Assert.Equal("compare_arrows", result.Nodes[4].Corner!.Icon);
        // 2・3 は、承継元 1 の行（本部）で比べる: 利用者 1 が同じ・組織 10 の強さが違う・全ユーザーが基準だけ
        Assert.Equal("差 2", result.Nodes[2].Badge!.Label);
        Assert.Equal(result.Nodes[2].Badge!.Label, result.Nodes[3].Badge!.Label);
        var diff = result.Details[2].First();
        Assert.Contains("「別」との権限の違い", diff.Title);
        Assert.Contains(diff.Items, i => i.Label == "このサイトの権限" && i.Value.Contains("承継元") && i.Value.Contains("本部"));
        Assert.Contains(diff.Items, i => i.Label == "全ユーザー: すべてのユーザー");
        // 親の見つからない承継（5）は比べられない
        Assert.Equal("unknown", result.Nodes[5].Corner!.State);
        Assert.Equal("比較できない", result.Nodes[5].SubLabel);
    }

    [Fact]
    public void 承継元を基準へ変えたとき_読み取りの可否が変わる利用者を出す()
    {
        var result = Build(4);

        // 基準 4 は、全ユーザーに読み取りがあるため、1（営業部だけ）からの変更で、鈴木（開発部）が読めるようになる
        var section = result.Details[2].Single(s => s.Title.StartsWith("承継元を「別」に変えたとき", StringComparison.Ordinal));
        Assert.Contains(section.Items, i => i.Label == "読み取りができるようになる利用者" && i.Value.Contains("鈴木"));
        Assert.DoesNotContain(section.Items, i => i.Label == "読み取りができなくなる利用者");
    }

    [Fact]
    public void 同じ承継元のサイトは_基準と同じ権限として薄くする()
    {
        var result = Build(1);

        Assert.True(result.Nodes[2].Dim);
        Assert.Equal("基準と同じ権限", result.Nodes[2].SubLabel);
        Assert.Contains(result.Details[2].First().Items, i => i.Label == "違い" && i.Value.Contains("同じ承継元"));
        // 自分自身（独自）と 4 を比べる
        Assert.Equal("比較の基準", result.Nodes[1].SubLabel);
        Assert.Equal("差 2", result.Nodes[4].Badge!.Label);
    }

    [Fact]
    public void 基準がゴミ箱にある_または見つからないとき_比較せず注記を出す()
    {
        var trash = Build(77, GoneSites.FromIds([77]));
        Assert.Contains(trash.Notes, n => n.Contains("ID 77") && n.Contains("ゴミ箱にある") && n.Contains("比較できない"));
        Assert.DoesNotContain(trash.Nodes, n => n.Value.Badge?.Icon == "difference");

        var missing = Build(77);
        Assert.Contains(missing.Notes, n => n.Contains("見つからない"));
    }

    [Fact]
    public void 利用者と承継元の数が多いと_利用者の計算を省く()
    {
        var many = Enumerable.Range(1, 200_001).Select(i => new UserInfo(i, $"u{i}", $"U{i}", 0, false)).ToArray();
        var (sites, holders, rows) = Fixture();
        var result = PermissionDiffLayer.Build(sites, holders, rows, Names, new PermissionDiff.ReaderEvaluation(many, [], [], []), 4);

        Assert.Contains(result.Notes, n => n.Contains("計算していない"));
        Assert.Contains(result.Details[2].Single(s => s.Title.StartsWith("承継元を", StringComparison.Ordinal)).Items, i => i.Label == "影響を受ける利用者");
    }

    [Fact]
    public void 定義は_基準を任意のサイト引数にする()
    {
        var def = new PermissionDiffLayer().Definition;

        var parameter = Assert.Single(def.Parameters);
        Assert.Equal("site", parameter.Kind);
        Assert.False(parameter.Required);
        Assert.True(new LayerParameter("userId", "user", "利用者").Required);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-3")]
    public async Task 基準のIDが不正なら_DBを読む前に引数の例外にする(string value)
    {
        var reader = new FakeReader();
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => new PermissionDiffLayer().LoadAsync(
            new LayerContext(reader), new Dictionary<string, string> { ["against"] = value }, CancellationToken.None));

        Assert.Equal("against", ex.ParamName);
        Assert.Empty(reader.Calls);
    }
}
