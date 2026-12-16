using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Access;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Export;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Inspection;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>
/// 「ゴミ箱にある」（<c>Sites_deleted</c>）と「見つからない」（物理的に削除済み、または存在しない）の区別（Issue #63）。
/// 区別の定義は <c>_documents/ゴミ箱と見つからないサイト.md</c>。
/// </summary>
public sealed class TrashDistinctionTests
{
    // 7 はゴミ箱にある（削除前のタイトル「請求書」・2026-12-16 14:15 に利用者 3「鈴木」が削除）。99 は見つからない
    private static readonly DateTime DeletedTime = new(2026, 12, 16, 14, 15, 21, DateTimeKind.Unspecified);

    private static GoneSites Gone() => new(
        [new DeletedSite(7, 0, "請求書", "Sites", 3, DeletedTime)],
        new Dictionary<int, string> { [3] = "鈴木" });

    // 1 営業（独自）─ 2 親がゴミ箱（親 7）・3 親が見つからない（親 99）・4 承継元がゴミ箱（7）・5 承継元が見つからない（99）
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "営業", "Sites"), new(2, 7, "親がゴミ箱", "Sites"), new(3, 99, "親が不明", "Sites"),
        new(4, 1, "承継元がゴミ箱", "Results"), new(5, 1, "承継元が不明", "Results"),
    ];

    private static readonly SiteInheritance[] Inherit = [new(1, 1), new(2, 2), new(3, 3), new(4, 7), new(5, 99)];

    private static readonly PermissionRow[] Rows = [new(1, 0, 0, -1, 1), new(2, 0, 0, -1, 1), new(3, 0, 0, -1, 1)];

    // ---- 区別の部品 ---------------------------------------------------------------------------

    [Fact]
    public void ゴミ箱にあるサイトは_タイトル_削除の時刻と利用者を添え_見つからないサイトは添えない()
    {
        var gone = Gone();

        Assert.True(gone.InTrash(7));
        Assert.False(gone.InTrash(99));
        Assert.Equal("trash", gone.Code(7));
        Assert.Equal("missing", gone.Code(99));
        Assert.Equal("ゴミ箱にある", gone.Short(7));
        Assert.Equal("見つからない", gone.Short(99));
        Assert.Equal("請求書", gone.TitleOf(7));
        Assert.Equal("2026-12-16 14:15", gone.DeletedAt(7));
        Assert.Equal("鈴木", gone.DeletedBy(7));
        Assert.Equal("ゴミ箱にある（ID 7。タイトル「請求書」、2026-12-16 14:15 に 鈴木 が削除、ゴミ箱から戻せる）", gone.Describe(7));
        Assert.Equal("見つからない（ID 99。物理的に削除済み、または存在しない）", gone.Describe(99));
        Assert.Null(gone.Facts(99));
        Assert.Null(gone.TitleOf(99));
        Assert.Null(gone.DeletedAt(99));
        Assert.Null(gone.DeletedBy(99));
    }

    [Fact]
    public void 削除した利用者が引けなければ_利用者IDで示し_時刻や利用者が無ければ省く()
    {
        var gone = new GoneSites(
            [new DeletedSite(7, 0, "x", "Sites", 42, null), new DeletedSite(8, 0, string.Empty, string.Empty, 0, null)],
            new Dictionary<int, string>());

        Assert.Equal("利用者 ID 42", gone.DeletedBy(7));
        Assert.Null(gone.DeletedAt(7));
        Assert.Equal("ゴミ箱にある（ID 7。タイトル「x」、利用者 ID 42 が削除、ゴミ箱から戻せる）", gone.Describe(7));
        Assert.Equal("2026-12-16 14:15 に削除", GoneSites.DeletedPhrase("2026-12-16 14:15", null));
        Assert.Null(GoneSites.DeletedPhrase(null, null));
        // 利用者・時刻・タイトルが分からない（ID だけ）
        Assert.Null(gone.TitleOf(8));
        Assert.Null(gone.DeletedBy(8));
        Assert.Equal("ゴミ箱にある（ID 8。ゴミ箱から戻せる）", gone.Describe(8));
    }

    [Fact]
    public void 見つからないIDは_親と承継元のうち_Sitesに無いものだけで_0と自分は含めない()
    {
        Assert.Equal([7L, 99L], GoneSites.LostIds(Sites, Inherit));
        Assert.Empty(GoneSites.LostIds([new(1, 0, "a", "Sites"), new(2, 1, "b", "Sites")], [new(1, 1), new(2, 0)]));
    }

    [Fact]
    public async Task 読み込みは_見つからないIDだけを引き_ゴミ箱が空なら利用者を読まない()
    {
        var reader = new TrashReader([new DeletedSite(7, 0, "請求書", "Sites", 3, DeletedTime)]);

        var gone = await GoneSites.LoadAsync(reader, [7, 99], CancellationToken.None);

        Assert.Equal([[7L, 99L]], reader.Queries);
        Assert.Equal("鈴木", gone.DeletedBy(7));
        Assert.Equal(1, reader.UserReads);

        var empty = new TrashReader([]);
        var none = await GoneSites.LoadAsync(empty, [99], CancellationToken.None);
        Assert.False(none.InTrash(99));
        Assert.Equal(0, empty.UserReads);

        // 引く ID が無ければ、何も読まない
        var skipped = new TrashReader([]);
        await GoneSites.LoadAsync(skipped, [], CancellationToken.None);
        Assert.Empty(skipped.Queries);
    }

    [Fact]
    public async Task 読み取りの既定の実装は_ID_だけから作る_タイトルや時刻は空()
    {
        IPleasanterReader reader = new IdsOnlyReader();

        var rows = await reader.GetDeletedSitesAsync([5, 7], CancellationToken.None);

        var row = Assert.Single(rows);
        Assert.Equal(7, row.SiteId);
        Assert.Equal(string.Empty, row.Title);
        Assert.Null(row.DeletedTime);
    }

    // ---- SQL（読み取り専用・3 方言・テナント）------------------------------------------------

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql, "\"Sites_deleted\" WHERE \"SiteId\" = ANY(@ids) AND \"TenantId\" = 5")]
    [InlineData(DatabaseProvider.SqlServer, "[Sites_deleted] WHERE [SiteId] IN @ids AND [TenantId] = 5")]
    [InlineData(DatabaseProvider.MySql, "`Sites_deleted` WHERE `SiteId` IN @ids AND `TenantId` = 5")]
    public void ゴミ箱の検索は_指したIDだけを_テナントで絞って引く(DatabaseProvider provider, string expected)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 5)).DeletedSites;

        Assert.EndsWith(expected, sql, StringComparison.Ordinal);
        ReadOnlyGuard.EnsureSelectOnly(sql);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    public void ゴミ箱の検索が読む列は_判別と表示に要るものだけで_本文_設定_秘密の列を含まない(DatabaseProvider provider)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 5)).DeletedSites;
        var quote = provider switch { DatabaseProvider.PostgreSql => '"', DatabaseProvider.SqlServer => '[', _ => '`' };
        var close = provider is DatabaseProvider.SqlServer ? ']' : quote;

        foreach (var column in new[] { "SiteId", "ParentId", "Title", "ReferenceType", "Updator", "UpdatedTime" })
        {
            Assert.Contains($"{quote}{column}{close}", sql, StringComparison.Ordinal);
        }

        foreach (var forbidden in new[] { "Body", "SiteSettings", "ApiKey", "Password", "*" })
        {
            Assert.DoesNotContain(forbidden, sql, StringComparison.Ordinal);
        }
    }

    // ---- 点検 -----------------------------------------------------------------------------

    private static InspectionReport Inspect(LinkReport? links = null) => SiteInspector.Inspect(new InspectionInput(
        Sites, Inherit, Rows, [], [], [new UserInfo(3, "suzuki", "鈴木", 1, false)], Gone(), links ?? new LinkReport([], [], [], [])));

    [Fact]
    public void 点検は_親と承継元の_ゴミ箱にある_見つからないを_符号と文言で分ける()
    {
        var report = Inspect();
        var parents = report.Items.Single(i => i.Kind == InspectionKinds.ParentMissing).Findings;
        var holders = report.Items.Single(i => i.Kind == InspectionKinds.InheritMissing).Findings;

        var trashParent = Assert.Single(parents, f => f.SiteId == 2);
        Assert.Equal(InspectionReasons.Deleted, trashParent.Reason);
        Assert.Equal("親（ID 7）がゴミ箱にある。タイトル「請求書」、2026-12-16 14:15 に 鈴木 が削除、ゴミ箱から戻せる", trashParent.Detail);
        var missingParent = Assert.Single(parents, f => f.SiteId == 3);
        Assert.Equal(InspectionReasons.Missing, missingParent.Reason);
        Assert.Equal("親（ID 99）が見つからない（物理的に削除済み、または存在しない）", missingParent.Detail);

        Assert.Equal(InspectionReasons.Deleted, Assert.Single(holders, f => f.SiteId == 4).Reason);
        Assert.Contains("承継元（ID 7）がゴミ箱にある", Assert.Single(holders, f => f.SiteId == 4).Detail, StringComparison.Ordinal);
        Assert.Equal(InspectionReasons.Missing, Assert.Single(holders, f => f.SiteId == 5).Reason);
        Assert.Contains("承継元（ID 99）が見つからない", Assert.Single(holders, f => f.SiteId == 5).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void リンク切れは_ゴミ箱にあるリンク先の_タイトル_時刻_利用者を添える()
    {
        var links = LinkInspector.Build(
            [new(1, 0, "営業", "Sites"), new(2, 1, "受注", "Results")],
            [new SiteSettingsRaw(2, "受注", "Results", null)],
            [new ErRelation(2, "ClassA", 7, "Links", []), new ErRelation(2, "ClassB", 99, "Links", [])],
            [],
            Gone());

        var trash = links.Broken.Single(b => b.TargetSiteId == 7);
        Assert.Equal("Deleted", trash.Reason);
        Assert.Equal("請求書", trash.TargetTitle);
        Assert.Equal("2026-12-16 14:15", trash.DeletedAt);
        Assert.Equal("鈴木", trash.DeletedBy);
        var missing = links.Broken.Single(b => b.TargetSiteId == 99);
        Assert.Equal("Missing", missing.Reason);
        Assert.Null(missing.TargetTitle);

        var findings = Inspect(links).Items.Single(i => i.Kind == InspectionKinds.BrokenLink).Findings;
        Assert.Equal(
            "列「ClassA」のリンク先（サイト ID 7）がゴミ箱にある。タイトル「請求書」、2026-12-16 14:15 に 鈴木 が削除、ゴミ箱から戻せる",
            findings.Single(f => f.Reason == InspectionReasons.Deleted).Detail);
        Assert.Equal(
            "列「ClassB」のリンク先（サイト ID 99）が見つからない（物理的に削除済み、または存在しない）",
            findings.Single(f => f.Reason == InspectionReasons.Missing).Detail);
    }

    [Fact]
    public async Task 点検の読み取りは_Sitesに無い親と承継元だけを_ゴミ箱から引く()
    {
        var reader = new TrashReader([new DeletedSite(7, 0, "請求書", "Sites", 3, DeletedTime)], Sites, Inherit);

        var report = await SiteInspector.InspectAsync(reader, CancellationToken.None);

        Assert.Contains(reader.Queries, q => q.SequenceEqual(new long[] { 7, 99 }));
        Assert.Equal(InspectionReasons.Deleted, report.Items.Single(i => i.Kind == InspectionKinds.ParentMissing).Findings.Single(f => f.SiteId == 2).Reason);
    }

    // ---- レイヤー ---------------------------------------------------------------------------

    [Fact]
    public void 承継状態は_承継元がゴミ箱にあるのと_見つからないのを_文言と記号で分ける()
    {
        var result = InheritanceLayer.Build(Sites, Inherit, Gone());

        Assert.Equal("承継元がゴミ箱", result.Nodes[4].SubLabel);
        Assert.Equal("✕", result.Nodes[4].BranchSymbol);
        Assert.Contains("ゴミ箱にある", result.Nodes[4].BranchSymbolLabel!, StringComparison.Ordinal);
        Assert.Equal("承継元不明", result.Nodes[5].SubLabel);
        Assert.Equal("？", result.Nodes[5].BranchSymbol);
        Assert.Contains("見つからない", result.Nodes[5].BranchSymbolLabel!, StringComparison.Ordinal);

        var trash = result.Details[4].SelectMany(s => s.Items).Single(i => i.Label == "承継元");
        Assert.Equal("delete", trash.Icon);
        Assert.Contains("ゴミ箱にある（ID 7。タイトル「請求書」", trash.Value, StringComparison.Ordinal);
        var missing = result.Details[5].SelectMany(s => s.Items).Single(i => i.Label == "承継元");
        Assert.Equal("search_off", missing.Icon);
        Assert.Equal("見つからない（ID 99。物理的に削除済み、または存在しない）", missing.Value);
    }

    [Fact]
    public void 承継状態の詳細は_親がツリーに無いサイトを_最上位とは示さず_親の状態を示す()
    {
        var result = InheritanceLayer.Build(Sites, Inherit, Gone());

        var trash = result.Details[2].SelectMany(s => s.Items).Single(i => i.Label == "親との関係");
        Assert.StartsWith("親がゴミ箱にある（ID 7", trash.Value, StringComparison.Ordinal);
        Assert.Equal("delete", trash.Icon);
        var missing = result.Details[3].SelectMany(s => s.Items).Single(i => i.Label == "親との関係");
        Assert.StartsWith("親が見つからない（ID 99", missing.Value, StringComparison.Ordinal);
        var top = result.Details[1].SelectMany(s => s.Items).Single(i => i.Label == "親との関係");
        Assert.Equal("最上位のサイト", top.Value);
    }

    [Fact]
    public void ゴミ箱の情報を渡さない場合は_すべて_見つからないとして扱う()
    {
        var result = InheritanceLayer.Build(Sites, Inherit);

        Assert.Equal("承継元不明", result.Nodes[4].SubLabel);
        Assert.Equal("？", result.Nodes[4].BranchSymbol);
    }

    [Fact]
    public void 権限の中身は_承継元の状態を題に出す()
    {
        var result = PermissionsLayer.Build(Sites, Inherit, Rows, new PrincipalNames([], [], []), Gone());

        Assert.Equal("権限の中身（承継元 ID 7 がゴミ箱にある）", result.Details[4][0].Title);
        Assert.Equal("権限の中身（承継元 ID 99 が見つからない（物理的に削除済み、または存在しない））", result.Details[5][0].Title);
    }

    [Fact]
    public void 利用者のアクセスは_判定できない理由を_ゴミ箱にあるのと_見つからないで分ける()
    {
        var user = new UserInfo(3, "suzuki", "鈴木", 1, false);
        var evaluator = new AccessEvaluator(user, [], [], []);

        var result = AccessLayer.Build(Sites, Inherit, Rows, user, evaluator, Gone());

        Assert.Equal("承継元がゴミ箱にあるため判定できない", result.Nodes[4].Corner!.Label);
        Assert.Equal("承継元が見つからないため判定できない", result.Nodes[5].Corner!.Label);
        Assert.Equal("判定できない（承継元がゴミ箱にある）", result.Details[4][0].Items.Single().Value);
        Assert.Equal("判定できない（承継元が見つからない）", result.Details[5][0].Items.Single().Value);
    }

    // ---- 逆引き -----------------------------------------------------------------------------

    [Fact]
    public void 逆引きの注記は_承継元がゴミ箱にあるサイトと_見つからないサイトの件数を分ける()
    {
        var user = new UserInfo(3, "suzuki", "鈴木", 1, false);
        var data = new AccessData(Sites, Inherit, Rows, [], [], [user], [], [], Gone());

        var result = AccessReverse.ForUser(data, 3);

        Assert.Contains(result.Notes, n => n.StartsWith("承継元がゴミ箱にあるサイトが 1 件", StringComparison.Ordinal));
        Assert.Contains(result.Notes, n => n.StartsWith("承継元が見つからないサイト（物理的に削除済み、または存在しない）が 1 件", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Sites, s => s.SiteId is 4 or 5);
    }

    // ---- 書き出し ---------------------------------------------------------------------------

    [Fact]
    public void 書き出しは_承継元と親の_ゴミ箱にある_見つからないを_状態の値とタイトルで分ける()
    {
        var export = SiteExportBuilder.Build(Sites, Inherit, Rows, [], [], [], Gone());
        ExportSite Site(long id) => export.Sites.Single(s => s.SiteId == id);

        Assert.Equal("trash", Site(4).InheritanceState);
        Assert.Equal("holderTrash", Site(4).ParentRelation);
        Assert.Equal("請求書", Site(4).InheritFromTitle);
        Assert.Equal("missing", Site(5).InheritanceState);
        Assert.Equal("unknown", Site(5).ParentRelation);
        Assert.Null(Site(5).InheritFromTitle);

        Assert.Equal("parentTrash", Site(2).ParentRelation);
        Assert.Equal("請求書", Site(2).ParentTitle);
        Assert.Equal("parentMissing", Site(3).ParentRelation);
        Assert.Null(Site(3).ParentTitle);
        Assert.Equal("own", Site(2).InheritanceState);
    }

    [Fact]
    public void 書き出しは_ゴミ箱の情報を渡さなければ_従来どおり_見つからないとする()
    {
        var export = SiteExportBuilder.Build(Sites, Inherit, Rows, [], [], []);

        Assert.Equal("missing", export.Sites.Single(s => s.SiteId == 4).InheritanceState);
        Assert.Equal("parentMissing", export.Sites.Single(s => s.SiteId == 2).ParentRelation);
    }

    // ---- ツリーの API -------------------------------------------------------------------------

    [Fact]
    public async Task ツリーの本文は_見つからない親だけを_ゴミ箱にあるか区別して返す()
    {
        var reader = new TrashReader([new DeletedSite(7, 0, "請求書", "Sites", 3, DeletedTime)], Sites, Inherit);

        var tree = await SiteTreeData.LoadAsync(reader, CancellationToken.None);

        Assert.Equal(Sites.Length, tree.Sites.Count);
        Assert.Equal([7L, 99L], tree.Gone.Select(g => g.SiteId));
        var trash = tree.Gone.Single(g => g.SiteId == 7);
        Assert.Equal("trash", trash.State);
        Assert.Equal("請求書", trash.Title);
        Assert.Equal("Sites", trash.SiteType);
        Assert.Equal("2026-12-16 14:15", trash.DeletedAt);
        Assert.Equal("鈴木", trash.DeletedBy);
        Assert.StartsWith("ゴミ箱にある（ID 7", trash.Description, StringComparison.Ordinal);
        var missing = tree.Gone.Single(g => g.SiteId == 99);
        Assert.Equal("missing", missing.State);
        Assert.Null(missing.Title);
        Assert.Null(missing.DeletedAt);
    }

    [Fact]
    public async Task ツリーの本文は_親がすべて見つかるなら_ゴミ箱を読まない()
    {
        var reader = new TrashReader([], [new(1, 0, "a", "Sites"), new(2, 1, "b", "Sites")], [new(1, 1), new(2, 1)]);

        var tree = await SiteTreeData.LoadAsync(reader, CancellationToken.None);

        Assert.Empty(tree.Gone);
        Assert.Empty(reader.Queries);
    }

    // ---- テスト用の読み取り ---------------------------------------------------------------------

    private sealed class IdsOnlyReader : IPleasanterReader
    {
        public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<long>>(siteIds.Where(id => id == 7).ToHashSet());
    }

    private sealed class TrashReader(IReadOnlyList<DeletedSite> trash, IReadOnlyList<SiteNode>? sites = null, IReadOnlyList<SiteInheritance>? inheritances = null) : IPleasanterReader
    {
        public List<long[]> Queries { get; } = [];

        public int UserReads { get; private set; }

        public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) => Task.FromResult(sites ?? []);

        public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) => Task.FromResult(inheritances ?? []);

        public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PermissionRow>>([]);

        public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DeptInfo>>([]);

        public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<GroupInfo>>([]);

        public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken)
        {
            UserReads++;
            return Task.FromResult<IReadOnlyList<UserInfo>>([new UserInfo(3, "suzuki", "鈴木", 1, false)]);
        }

        public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<GroupMember>>([]);

        public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteSettingsRaw>>([]);

        public Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<long>>(trash.Select(t => t.SiteId).Where(siteIds.Contains).ToHashSet());

        public Task<IReadOnlyList<DeletedSite>> GetDeletedSitesAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken)
        {
            Queries.Add([.. siteIds]);
            return Task.FromResult<IReadOnlyList<DeletedSite>>([.. trash.Where(t => siteIds.Contains(t.SiteId))]);
        }
    }
}
