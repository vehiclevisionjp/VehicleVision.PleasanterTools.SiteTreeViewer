using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Inspection;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class InspectionTests
{
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "営業", "Sites"), new(2, 1, "案件", "Issues"), new(3, 1, "顧客", "Results"),
        new(4, 1, "権限なし", "Sites"), new(5, 4, "子の承継", "Sites"),
        new(6, 1, "承継元なし", "Sites"), new(7, 1, "承継元は削除", "Sites"),
        new(8, 99, "親なし", "Sites"), new(9, 98, "親は削除", "Sites"),
        new(10, 11, "輪の A", "Sites"), new(11, 10, "輪の B", "Sites"), new(12, 12, "自分の親", "Sites"),
        new(13, 1, "承継の輪 A", "Sites"), new(14, 1, "承継の輪 B", "Sites"),
        new(15, 1, "無効な対象", "Sites"), new(16, 15, "15 を承継", "Sites"),
        new(17, 1, "承継元の連鎖", "Sites"),
    ];

    private static readonly SiteInheritance[] Inherit =
    [
        new(1, 1), new(2, 1), new(3, 3), new(4, 4), new(5, 4), new(6, 50), new(7, 51),
        new(8, 8), new(9, 9), new(10, 10), new(11, 11), new(12, 12),
        new(13, 14), new(14, 13), new(15, 15), new(16, 15), new(17, 3),
    ];

    private static readonly PermissionRow[] Rows =
    [
        new(1, 1, 0, 0, 31), new(3, 0, 0, 1, 31), new(8, 0, 0, -1, 1), new(9, 0, 0, 1, 1),
        new(10, 0, 0, 1, 1), new(11, 0, 0, 1, 1), new(12, 0, 0, 1, 1),
        new(15, 0, 0, 2, 31), new(15, 0, 3, 0, 1), new(15, 0, 0, 77, 1), new(15, 9, 0, 0, 1), new(15, 88, 0, 0, 1),
        new(15, 0, 0, -1, 1), new(15, 0, 0, 0, 1), new(15, 0, 0, 1, 255),
    ];

    private static InspectionReport Run(
        GoneSites? gone = null, LinkReport? links = null, SiteNode[]? sites = null, SiteInheritance[]? inherit = null, PermissionRow[]? rows = null) =>
        SiteInspector.Inspect(new InspectionInput(
            sites ?? Sites,
            inherit ?? Inherit,
            rows ?? Rows,
            [new DeptInfo(1, "d1", "営業部", false), new DeptInfo(9, "d9", "旧部", true)],
            [new GroupInfo(3, "旧グループ", true)],
            [new UserInfo(1, "u1", "有効", 1, false), new UserInfo(2, "u2", "退職者", 1, true)],
            gone ?? GoneSites.FromIds([51, 98]),
            links ?? new LinkReport([], [], [], [])));

    private static IReadOnlyList<InspectionFinding> Of(InspectionReport r, string kind) => r.Items.Single(i => i.Kind == kind).Findings;

    [Fact]
    public void 項目は_所見がなくても_6_つ_決まった順で出る()
    {
        var report = Run(sites: [], inherit: [], rows: []);

        Assert.Equal(
            [InspectionKinds.NoPermission, InspectionKinds.InheritMissing, InspectionKinds.InheritCycle, InspectionKinds.ParentMissing, InspectionKinds.InvalidPrincipal, InspectionKinds.BrokenLink],
            report.Items.Select(i => i.Kind));
        Assert.All(report.Items, i => Assert.Empty(i.Findings));
        Assert.Equal(0, report.Summary.Findings);
    }

    [Fact]
    public void 権限の持ち主に行がないサイトと_その持ち主を承継するサイトを出す()
    {
        var found = Of(Run(), InspectionKinds.NoPermission);

        Assert.Contains(found, f => f.SiteId == 4 && f.RelatedSiteId is null);
        var child = Assert.Single(found, f => f.SiteId == 5);
        Assert.Equal(4, child.RelatedSiteId);
        Assert.Contains("承継元", child.Detail, StringComparison.Ordinal);
        // 持ち主に行があるサイト・承継元不明・承継の輪は含めない（別の項目に出る）
        Assert.DoesNotContain(found, f => f.SiteId is 1 or 2 or 3 or 6 or 7 or 13 or 14);
    }

    [Fact]
    public void 承継元が存在しないサイトは_削除済みと存在しないを区別する()
    {
        var found = Of(Run(), InspectionKinds.InheritMissing);

        Assert.Equal(InspectionReasons.Missing, Assert.Single(found, f => f.SiteId == 6).Reason);
        Assert.Equal(InspectionReasons.Deleted, Assert.Single(found, f => f.SiteId == 7).Reason);
        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void 親が見つからないサイトは_削除済みと存在しないを区別し_最上位は含めない()
    {
        var found = Of(Run(), InspectionKinds.ParentMissing);

        Assert.Equal(InspectionReasons.Missing, Assert.Single(found, f => f.SiteId == 8).Reason);
        Assert.Equal(InspectionReasons.Deleted, Assert.Single(found, f => f.SiteId == 9).Reason);
        Assert.Equal(2, found.Count); // 親が 0 の営業・自分を親にしている 12 は含めない
    }

    [Fact]
    public void 親子の輪と自分を親にするサイトと承継元の輪を_輪に入るサイトごとに出す()
    {
        var found = Of(Run(), InspectionKinds.InheritCycle);

        Assert.Equal(new long[] { 10, 11, 12, 13, 14 }, found.Select(f => f.SiteId));
        Assert.Equal(InspectionReasons.ParentCycle, found.Single(f => f.SiteId == 10).Reason);
        Assert.Equal(11, found.Single(f => f.SiteId == 10).RelatedSiteId);
        Assert.Contains("→", found.Single(f => f.SiteId == 10).Detail, StringComparison.Ordinal);
        var self = found.Single(f => f.SiteId == 12);
        Assert.Equal(InspectionReasons.ParentCycle, self.Reason);
        Assert.Null(self.RelatedSiteId);
        Assert.Equal(InspectionReasons.InheritCycle, found.Single(f => f.SiteId == 13).Reason);
        Assert.Equal(13, found.Single(f => f.SiteId == 14).RelatedSiteId);
    }

    [Fact]
    public void 承継元が自分自身と_輪ではない承継の連鎖は_循環に入れない()
    {
        var found = Of(Run(), InspectionKinds.InheritCycle);

        Assert.DoesNotContain(found, f => f.SiteId is 1 or 2 or 3 or 15 or 17);
    }

    [Fact]
    public void 無効な対象への権限は_無効と存在しないと対象なしを出し_全ユーザーと有効な対象は出さない()
    {
        var found = Of(Run(), InspectionKinds.InvalidPrincipal);

        Assert.All(found, f => Assert.Equal(15, f.SiteId));
        Assert.Equal(
            new[] { InspectionReasons.Disabled, InspectionReasons.Disabled, InspectionReasons.Missing, InspectionReasons.Disabled, InspectionReasons.Missing, InspectionReasons.NoTarget }.Order(),
            found.Select(f => f.Reason).Order());
        Assert.Contains(found, f => f.Detail.Contains("退職者", StringComparison.Ordinal));
        Assert.Contains(found, f => f.Detail.Contains("ID 77", StringComparison.Ordinal));
        Assert.Contains(found, f => f.Detail.Contains("ID 88", StringComparison.Ordinal));
        Assert.All(found, f => Assert.Contains("承継している 1 件", f.Detail, StringComparison.Ordinal));
        Assert.DoesNotContain(found, f => f.Detail.Contains("有効", StringComparison.Ordinal) && !f.Detail.Contains("無効", StringComparison.Ordinal));
    }

    [Fact]
    public void リンク切れと設定を読めないサイトは_同じ項目に出す()
    {
        var links = new LinkReport(
            [],
            [],
            [new BrokenLink(2, "案件", "ClassA", 500, "Missing"), new BrokenLink(3, "顧客", "ClassB", 501, "Deleted")],
            [new UnreadableSettings(2, "案件", "JSON を解釈できない（JsonException）")]);

        var found = Of(Run(links: links), InspectionKinds.BrokenLink);

        Assert.Equal(3, found.Count);
        Assert.Contains(found, f => f.SiteId == 2 && f.Reason == InspectionReasons.Missing && f.Detail.Contains("ClassA", StringComparison.Ordinal));
        Assert.Contains(found, f => f.SiteId == 3 && f.Reason == InspectionReasons.Deleted);
        Assert.Contains(found, f => f.SiteId == 2 && f.Reason == InspectionReasons.Unreadable);
    }

    [Fact]
    public void FindCycles_は輪に着くだけの枝を含めず_最小の_ID_から始める()
    {
        var cycles = SiteInspector.FindCycles(new Dictionary<long, long> { [5] = 3, [3] = 4, [4] = 3, [9] = 5, [7] = 7 });

        Assert.Equal(2, cycles.Count);
        Assert.Equal(new long[] { 3, 4 }, cycles.Single(c => c.Contains(3)));
        Assert.Equal(new long[] { 7 }, cycles.Single(c => c.Contains(7)));
        Assert.DoesNotContain(cycles, c => c.Contains(5) || c.Contains(9));
    }

    [Fact]
    public void FindCycles_は長い輪と空の入力でも落ちない()
    {
        Assert.Empty(SiteInspector.FindCycles(new Dictionary<long, long>()));
        var ring = Enumerable.Range(1, 5000).ToDictionary(i => (long)i, i => (long)(i % 5000) + 1);
        Assert.Equal(5000, Assert.Single(SiteInspector.FindCycles(ring)).Count);
    }

    [Fact]
    public async Task 壊れた設定_Links_が無い設定_存在しない_SiteId_を例外にせず結果で返す()
    {
        var reader = new InspectReader
        {
            Candidates =
            [
                new(2, "壊れた", "Issues", "{ not json"),
                new(3, "Links なし", "Results", "{\"Columns\":[],\"Note\":\"[[\"}"),
                new(4, "存在しない先", "Results", "{\"Links\":[{\"ColumnName\":\"ClassA\",\"SiteId\":999}]}"),
            ],
        };

        var report = await SiteInspector.InspectAsync(reader, CancellationToken.None);

        var links = Of(report, InspectionKinds.BrokenLink);
        Assert.Contains(links, f => f.SiteId == 2 && f.Reason == InspectionReasons.Unreadable);
        Assert.Contains(links, f => f.SiteId == 4 && f.Reason == InspectionReasons.Missing);
        Assert.DoesNotContain(links, f => f.SiteId == 3);
        // 親・承継元の消えたサイトを、削除済みかどうか引く（見つからない ID だけ）
        Assert.Equal(new long[] { 50, 51, 98, 99 }, reader.DeletedQueries.Last().Order());
    }

    [Fact]
    public void 点検レイヤーは_所見のあるサイトに_警告のアイコンと文言_詳細を付ける()
    {
        var layer = InspectionLayer.Build(Run());

        Assert.Equal("点検", layer.Nodes[6].SubLabel![..2]);
        Assert.Equal("warn", layer.Nodes[6].Corner!.State);
        Assert.Equal("warning", layer.Nodes[6].Corner!.Icon);
        Assert.Contains("承継元なし", layer.Nodes[6].SubLabel, StringComparison.Ordinal);
        Assert.False(layer.Nodes.ContainsKey(2)); // 所見のないサイトには印を付けない
        var detail = Assert.Single(layer.Details[15]);
        Assert.Equal(6, detail.Items.Count);
        Assert.Empty(layer.Notes);
    }

    [Fact]
    public void 点検レイヤーは_所見がなければ_その旨の注記だけを返す()
    {
        var layer = InspectionLayer.Build(Run(sites: [], inherit: [], rows: []));

        Assert.Empty(layer.Nodes);
        Assert.Single(layer.Notes);
    }

    [Fact]
    public void 点検レイヤーは_標準のレイヤーとして_ID_が重ならない()
    {
        var registry = new LayerRegistry([new InheritanceLayer(), new PermissionsLayer(), new AccessLayer(), new InspectionLayer()]);

        Assert.Equal(["inheritance", "permissions", "access", "inspection"], registry.Definitions.Select(d => d.Id));
    }

    private sealed class InspectReader : IPleasanterReader
    {
        public IReadOnlyList<SiteSettingsRaw> Candidates { get; init; } = [];

        public List<IReadOnlyCollection<long>> DeletedQueries { get; } = [];

        public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteNode>>(
            [new(1, 0, "営業", "Sites"), new(2, 1, "壊れた", "Issues"), new(3, 1, "Links なし", "Results"), new(4, 1, "存在しない先", "Results"), new(5, 99, "親なし", "Sites"), new(6, 98, "親は削除", "Sites")]);

        public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteInheritance>>(
            [new(1, 1), new(2, 1), new(3, 1), new(4, 1), new(5, 50), new(6, 51)]);

        public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PermissionRow>>([new(1, 0, 0, -1, 1)]);

        public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DeptInfo>>([]);

        public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<GroupInfo>>([]);

        public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<UserInfo>>([]);

        public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<GroupMember>>([]);

        public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) => Task.FromResult(Candidates);

        public Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken)
        {
            DeletedQueries.Add(siteIds.ToList());
            return Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
        }
    }
}
