using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Inspection;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>無効・存在しない相手を指す権限の検出（Issue #47）。定義は _documents/無効な権限の対象.md。</summary>
public sealed class InvalidPrincipalTests
{
    private static readonly DeptInfo[] Depts = [new(1, "d1", "営業", false), new(2, "d2", "廃止した部", true)];
    private static readonly GroupInfo[] Groups = [new(1, "管理者", false), new(2, "旧プロジェクト", true)];
    private static readonly UserInfo[] Users = [new(1, "admin", "管理者", 1, false), new(2, "retired", "退職者", 1, true)];

    private static IReadOnlyList<InvalidPermission> Detect(params PermissionRow[] rows) =>
        InvalidPrincipalDetector.Detect(rows, Depts, Groups, Users);

    [Fact]
    public void 存在しない利用者_グループ_組織は_存在しないとして_名前は取れない()
    {
        var found = Detect(new(1, 0, 0, 99, 1), new(1, 0, 99, 0, 1), new(1, 99, 0, 0, 1));

        Assert.Equal(3, found.Count);
        Assert.All(found, f => Assert.Equal(InvalidState.Missing, f.State));
        Assert.All(found, f => Assert.Null(f.Name));
        Assert.Equal([PrincipalKind.User, PrincipalKind.Group, PrincipalKind.Dept], found.Select(f => f.Kind));
    }

    [Fact]
    public void 無効な利用者_グループ_組織は_無効として_名前を添える()
    {
        var found = Detect(new(1, 0, 0, 2, 1), new(1, 0, 2, 0, 1), new(1, 2, 0, 0, 1));

        Assert.All(found, f => Assert.Equal(InvalidState.Disabled, f.State));
        Assert.Equal(["退職者（retired）", "旧プロジェクト", "廃止した部"], found.Select(f => f.Name));
    }

    [Fact]
    public void 正常な行_全ユーザー_は_誤検出しない()
    {
        Assert.Empty(Detect(new(1, 1, 0, 0, 31), new(1, 0, 1, 0, 31), new(1, 0, 0, 1, 31), new(1, 0, 0, -1, 1)));
    }

    [Fact]
    public void 相手の指定がない行は_対象なしとして出す_全ユーザーは_出さない()
    {
        var found = Detect(new(1, 0, 0, 0, 1), new(1, 0, 0, -5, 1), new(1, 0, 0, -1, 1));

        Assert.Equal(2, found.Count);
        Assert.All(found, f => Assert.Equal(InvalidState.NoTarget, f.State));
        Assert.All(found, f => Assert.Equal(PrincipalKind.None, f.Kind));
    }

    [Fact]
    public void 一行に複数の列が入る異常な行は_列ごとに独立に確かめる()
    {
        // 利用者は正常・組織は無効 → 組織だけを出す（Pleasanter は列ごとに独立に照合するため、無効側だけが無効）
        var found = Detect(new PermissionRow(1, 2, 0, 1, 1));

        var only = Assert.Single(found);
        Assert.Equal(PrincipalKind.Dept, only.Kind);
        Assert.Equal(InvalidState.Disabled, only.State);
        // 全ユーザー + 存在しない組織
        Assert.Equal(InvalidState.Missing, Assert.Single(Detect(new PermissionRow(1, 99, 0, -1, 1))).State);
    }

    [Fact]
    public void 点検の項目と_件数が一致する_定義が同じ()
    {
        var sites = new SiteNode[] { new(1, 0, "a", "Sites"), new(2, 1, "b", "Sites") };
        PermissionRow[] rows =
        [
            new(1, 0, 0, 99, 1), new(1, 0, 0, 2, 31), new(1, 99, 0, 0, 1), new(1, 0, 2, 0, 1), new(1, 0, 0, -1, 1),
            new(1, 0, 0, 1, 511), new(2, 0, 99, 0, 1),
        ];
        var report = SiteInspector.Inspect(new InspectionInput(
            sites, [new(1, 1), new(2, 2)], rows, Depts, Groups, Users, Trash.GoneSites.None, new Links.LinkReport([], [], [], [])));

        var inspectionCount = report.Items.Single(i => i.Kind == InspectionKinds.InvalidPrincipal).Findings.Count;

        Assert.Equal(inspectionCount, Detect(rows).Count);
    }

    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "営業", "Sites"), new(2, 1, "案件", "Results"), new(3, 1, "顧客", "Results"),
        new(4, 0, "経理", "Sites"), new(5, 4, "請求", "Results"),
    ];

    // 2 は 1 を承継、3 は独自、5 は 4 を承継（4 は正常）
    private static readonly SiteInheritance[] Inherit = [new(1, 1), new(2, 1), new(3, 3), new(4, 4), new(5, 4)];

    [Fact]
    public void レイヤーは_権限の持ち主に件数と内訳を出し_承継しているサイトにも承継元の件数を出す()
    {
        PermissionRow[] rows = [new(1, 0, 0, 99, 1), new(1, 0, 0, 2, 31), new(1, 0, 0, 1, 511), new(4, 1, 0, 0, 31)];
        var result = InvalidPrincipalLayer.Build(Sites, Inherit, InvalidPrincipalDetector.Detect(rows, Depts, Groups, Users));

        Assert.Equal(InvalidPrincipalLayer.LayerId, result.LayerId);
        Assert.Equal([1L, 2L], result.Nodes.Keys.Order());
        Assert.Equal("無効 2", result.Nodes[1].Badge!.Label);
        Assert.Equal("person_off", result.Nodes[1].Badge!.Icon);
        Assert.Equal("warn", result.Nodes[1].Corner!.State);
        Assert.Equal("無効な権限 2 件", result.Nodes[1].SubLabel);
        Assert.Equal("無効な権限 2 件（存在しない: 利用者 1／無効: 利用者 1）", result.Nodes[1].Corner!.Label);
        Assert.Equal("承継元に無効な権限 2 件", result.Nodes[2].SubLabel);

        var own = Assert.Single(result.Details[1]);
        Assert.Equal("無効な権限の対象（2 件）", own.Title);
        Assert.All(own.Items, i => Assert.Null(i.SiteId));
        Assert.Equal("利用者: ID 99（名前を取得できません）", own.Items[0].Label);
        Assert.StartsWith("存在しない（権限: 読み取りのみ", own.Items[0].Value, StringComparison.Ordinal);
        Assert.Equal("利用者: 退職者（retired）（ID 2）", own.Items[1].Label);
        Assert.StartsWith("無効（権限: 読み書き", own.Items[1].Value, StringComparison.Ordinal);

        var inherited = Assert.Single(result.Details[2]);
        Assert.Contains("承継元「営業」", inherited.Title, StringComparison.Ordinal);
        Assert.All(inherited.Items, i => Assert.Equal(1L, i.SiteId));
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void 正常なサイトと_独自の行がない承継元_無関係なサイトには印を付けない()
    {
        // 3 は独自で正常、5 は 4 を承継して正常。レコード単位の権限（サイトに無い ReferenceId）は結合の段階で除かれるが、念のため無視する
        PermissionRow[] rows = [new(3, 0, 0, 1, 1), new(4, 1, 0, 0, 31), new(777, 0, 0, 99, 1)];
        var result = InvalidPrincipalLayer.Build(Sites, Inherit, InvalidPrincipalDetector.Detect(rows, Depts, Groups, Users));

        Assert.Empty(result.Nodes);
        Assert.Empty(result.Details);
        Assert.Single(result.Notes);
    }

    [Fact]
    public void 承継元が見つからないサイトは_印を付けず_落ちない()
    {
        PermissionRow[] rows = [new(99, 0, 0, 99, 1)];
        SiteInheritance[] inherit = [new(1, 99), new(2, 1), new(3, 3), new(4, 4), new(5, 4)];

        var result = InvalidPrincipalLayer.Build(Sites, inherit, InvalidPrincipalDetector.Detect(rows, Depts, Groups, Users));

        Assert.Empty(result.Nodes);
    }

    [Fact]
    public void 相手の指定なしの行がある時だけ_権限の編集では扱えない旨を添える()
    {
        var plain = InvalidPrincipalLayer.Build(Sites, Inherit, Detect(new PermissionRow(1, 0, 0, 99, 1)));
        var withNone = InvalidPrincipalLayer.Build(Sites, Inherit, Detect(new PermissionRow(1, 0, 0, 99, 1), new PermissionRow(1, 0, 0, 0, 1)));

        Assert.DoesNotContain("権限の編集では扱えません", plain.Details[1][0].Note, StringComparison.Ordinal);
        Assert.Contains("権限の編集では扱えません", withNone.Details[1][0].Note, StringComparison.Ordinal);
    }

    [Fact]
    public void 種類の内訳は_存在しない_無効_相手の指定なしの順にまとめる()
    {
        PermissionRow[] rows = [new(1, 2, 0, 0, 1), new(1, 0, 2, 0, 1), new(1, 99, 0, 0, 1), new(1, 0, 0, 0, 1), new(1, 0, 99, 0, 1)];

        var summary = InvalidPrincipalLayer.Summary(InvalidPrincipalDetector.Detect(rows, Depts, Groups, Users));

        Assert.Equal("存在しない: グループ 1・組織 1／無効: グループ 1・組織 1／相手の指定なし 1", summary);
    }

    [Fact]
    public async Task レイヤーは_読んだ表だけを読み_要求の中で読み直さない()
    {
        var reader = new FakeReader();
        var context = new LayerContext(reader);

        var result = await new InvalidPrincipalLayer().LoadAsync(context, new Dictionary<string, string>(), CancellationToken.None);

        Assert.Empty(result.Nodes);
        Assert.Equal(["sites", "inheritances", "permissions", "depts", "groups", "users"], reader.Calls);
    }

    [Fact]
    public void レイヤーは_標準のレイヤーと_ID_が重ならない()
    {
        var registry = new LayerRegistry([new InheritanceLayer(), new PermissionsLayer(), new AccessLayer(), new InspectionLayer(), new InvalidPrincipalLayer()]);

        Assert.Equal(["inheritance", "permissions", "access", "inspection", "invalidprincipal"], registry.Definitions.Select(d => d.Id));
    }
}
