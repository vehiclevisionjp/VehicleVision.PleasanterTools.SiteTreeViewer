using System.Text.Json;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Export;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class SiteExportTests
{
    // 1 営業部門（独自）─ 2 案件 ─ 3 案件一覧 / 4 アーカイブ ─ 5 過去案件（独自）、6 顧客（独自）、10 共有メモ（7 を承継）
    // 7 経理（独自）─ 8 請求、9 給与（独自）、20 孤児（承継元 99 が存在しない）、30 親が見つからない（親 77）
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "営業部門", "Sites"), new(2, 1, "案件", "Sites"), new(3, 2, "案件一覧", "Issues"),
        new(4, 2, "アーカイブ", "Sites"), new(5, 4, "過去案件", "Results"), new(6, 1, "顧客", "Results"),
        new(7, 0, "経理", "Sites"), new(8, 7, "請求", "Results"), new(9, 7, "給与", "Sites"),
        new(10, 1, "共有メモ", "Wikis"), new(20, 1, "孤児", "Results"), new(30, 77, "親なし", "Sites"),
    ];

    private static readonly SiteInheritance[] Inherit =
    [
        new(1, 1), new(2, 1), new(3, 1), new(4, 1), new(5, 5), new(6, 6),
        new(7, 7), new(8, 7), new(9, 9), new(10, 7), new(20, 99), new(30, 30),
    ];

    private static readonly PermissionRow[] Rows =
    [
        new(1, 1, 0, 0, 31), new(1, 0, 1, 0, 511), new(1, 0, 0, 2, 1),
        new(5, 0, 0, 3, 255),
        new(6, 0, 1, 0, 31), new(6, 0, 0, -1, 1),
        new(7, 2, 0, 0, 31),
        new(9, 0, 0, 2, 1),
        new(9, 0, 0, 99, 1),
    ];

    private static readonly DeptInfo[] Depts = [new(1, "D1", "営業部", false), new(2, "D2", "経理部", true)];

    private static readonly GroupInfo[] Groups = [new(1, "管理グループ", false)];

    private static readonly UserInfo[] Users = [new(2, "tanaka", "田中 =太郎", 1, false), new(3, "sato", "佐藤", 1, true)];

    private static SiteExport Build() => SiteExportBuilder.Build(Sites, Inherit, Rows, Depts, Groups, Users);

    private static ExportSite Site(SiteExport export, long id) => export.Sites.Single(s => s.SiteId == id);

    [Fact]
    public void サイトは_ツリーの順に並び_輪や孤児も落とさない()
    {
        var export = Build();

        Assert.Equal(Sites.Length, export.Sites.Count);
        Assert.Equal([1L, 2, 3, 4, 5, 6, 10, 20, 7, 8, 9, 30], export.Sites.Select(s => s.SiteId).ToArray());
    }

    [Fact]
    public void 親をたどると輪になるサイトも_末尾に出す()
    {
        SiteNode[] sites = [new(1, 0, "根", "Sites"), new(5, 6, "輪 A", "Sites"), new(6, 5, "輪 B", "Sites")];
        var export = SiteExportBuilder.Build(sites, [], [], [], [], []);

        Assert.Equal([1L, 5, 6], export.Sites.Select(s => s.SiteId).ToArray());
        Assert.Equal(["輪 B", "輪 A"], Site(export, 5).Path.ToArray());
    }

    [Fact]
    public void 独自設定と承継を見分け_承継元の名前を持つ()
    {
        var export = Build();

        var own = Site(export, 1);
        Assert.Equal("own", own.InheritanceState);
        Assert.Equal(1, own.InheritFromSiteId);
        Assert.Equal("営業部門", own.InheritFromTitle);

        var inherited = Site(export, 3);
        Assert.Equal("inherited", inherited.InheritanceState);
        Assert.Equal(1, inherited.InheritFromSiteId);
        Assert.Equal("営業部門", inherited.InheritFromTitle);
        Assert.Equal("案件", inherited.ParentTitle);
        Assert.Equal(["営業部門", "案件", "案件一覧"], inherited.Path.ToArray());
        Assert.Equal(2, inherited.Depth);

        var missing = Site(export, 20);
        Assert.Equal("missing", missing.InheritanceState);
        Assert.Equal(99, missing.InheritFromSiteId);
        Assert.Null(missing.InheritFromTitle);
        Assert.Empty(missing.Permissions);
    }

    [Fact]
    public void 親との関係を_5_種類に分ける()
    {
        var export = Build();

        Assert.Equal("top", Site(export, 1).ParentRelation);
        Assert.Equal("kept", Site(export, 2).ParentRelation);
        Assert.Equal("cut", Site(export, 6).ParentRelation);
        Assert.Equal("elsewhere", Site(export, 10).ParentRelation);
        Assert.Equal("unknown", Site(export, 20).ParentRelation);
        Assert.Equal("parentMissing", Site(export, 30).ParentRelation);
    }

    [Fact]
    public void 承継するサイトの権限は_承継元の行になる()
    {
        var export = Build();

        Assert.Equal(Site(export, 7).Permissions, Site(export, 10).Permissions);
        Assert.Single(Site(export, 10).Permissions);
        Assert.Equal(3, Site(export, 3).Permissions.Count);
        Assert.Empty(Site(export, 30).Permissions);
    }

    [Fact]
    public void 権限の行は_相手の種類と名前と状態を分けて持つ()
    {
        var export = Build();

        var rows = Site(export, 1).Permissions;
        Assert.Equal(["dept", "group", "user"], rows.Select(r => r.PrincipalType).ToArray());
        Assert.Equal("営業部", rows[0].PrincipalName);
        Assert.Null(rows[0].LoginId);
        var user = rows[2];
        Assert.Equal("田中 =太郎", user.PrincipalName);
        Assert.Equal("tanaka", user.LoginId);
        Assert.Equal("active", user.Status);
        Assert.Equal(1, user.PermissionType);
        Assert.Equal(["Read"], user.Permissions.ToArray());
        Assert.Equal("読み取りのみ", user.Pattern);
        Assert.Equal("管理者", rows[1].Pattern);
        Assert.Equal(9, rows[1].Permissions.Count);

        Assert.Equal("disabled", Site(export, 7).Permissions[0].Status);
        var everyone = Site(export, 6).Permissions[0];
        Assert.Equal("all", everyone.PrincipalType);
        Assert.Equal(-1, everyone.PrincipalId);

        var unknown = Site(export, 9).Permissions.Single(r => r.PrincipalId == 99);
        Assert.Equal("unknown", unknown.Status);
        Assert.Null(unknown.LoginId);
    }

    [Fact]
    public void 権限種別が既定のパターンでなければ_パターンは空()
    {
        var rows = new[] { new PermissionRow(1, 0, 0, 2, 5) };
        var export = SiteExportBuilder.Build([new(1, 0, "a", "Sites")], [new(1, 1)], rows, [], [], Users);

        var p = export.Sites[0].Permissions.Single();
        Assert.Null(p.Pattern);
        Assert.Equal(["Read", "Update"], p.Permissions.ToArray());
    }

    [Fact]
    public void JSON_の項目は固定で_接続文字列や認証情報の項目を持たない()
    {
        var json = JsonSerializer.Serialize(Build(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var doc = JsonDocument.Parse(json);
        var site = doc.RootElement.GetProperty("sites")[0];

        Assert.Equal(
            ["depth", "inheritFromSiteId", "inheritFromTitle", "inheritanceState", "parentRelation", "parentSiteId", "parentTitle", "path", "permissions", "siteId", "siteType", "title"],
            site.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["loginId", "pattern", "permissionType", "permissions", "principalId", "principalName", "principalType", "status"],
            site.GetProperty("permissions")[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("connection", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 読み込みは_読み取りの部品だけを呼ぶ()
    {
        var reader = new FakeReader();

        var export = await SiteExportBuilder.LoadAsync(reader, CancellationToken.None);

        Assert.Single(export.Sites);
        Assert.Equal(["depts", "groups", "inheritances", "permissions", "sites", "users"], reader.Calls.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void 権限ビットの識別子は_Pleasanter_の名前と同じ()
    {
        Assert.Equal(["Read", "Create", "Update", "Delete", "SendMail", "Export", "Import", "ManageSite", "ManagePermission"], PermissionBits.Keys(511).ToArray());
        Assert.Empty(PermissionBits.Keys(0));
    }
}
