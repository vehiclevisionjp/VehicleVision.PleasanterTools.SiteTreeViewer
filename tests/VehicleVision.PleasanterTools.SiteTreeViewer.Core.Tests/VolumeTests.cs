using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class VolumeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 0, 0, 0, TimeSpan.Zero);

    private static SiteAttachmentRow Att(long site, string type, string? ext, string? contentType, long count, long size) =>
        new() { SiteId = site, BinaryType = type, Extension = ext, ContentType = contentType, Count = count, TotalSize = size };

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1536 * 1024, "1.5 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3.0 GB")]
    public void 容量は人が読める単位にする(long bytes, string expected) =>
        Assert.Equal(expected, VolumeLayer.FormatSize(bytes));

    [Fact]
    public void 件数の上限を超えたら以上と表示する()
    {
        Assert.Equal("1000 件", VolumeLayer.FormatCount(1000));
        Assert.Equal("1000 件以上", VolumeLayer.FormatCount(1001));
    }

    [Fact]
    public void 長く更新のないサイトと大きなサイトと空のサイトに印を付ける()
    {
        var sites = new List<SiteNode> { new(1, 0, "f", "Sites"), new(2, 1, "old", "Results"), new(3, 1, "big", "Results"), new(4, 1, "empty", "Results"), new(5, 1, "new", "Results") };
        var records = new List<SiteRecordStat>
        {
            new() { SiteId = 2, Count = 3, LastUpdated = Now.UtcDateTime.AddDays(-400) },
            new() { SiteId = 3, Count = 1001, LastUpdated = Now.UtcDateTime },
            new() { SiteId = 4, Count = 0, LastUpdated = null },
            new() { SiteId = 5, Count = 2, LastUpdated = Now.UtcDateTime.AddDays(-364) },
            new() { SiteId = 99, Count = 9, LastUpdated = Now.UtcDateTime },
        };
        var attachments = new List<SiteAttachmentRow>
        {
            Att(3, "Attachments", ".pdf", "application/pdf", 2, VolumeLayer.LargeBytes),
            Att(1, "SiteImage", ".png", "image/png", 1, 4000),
            Att(98, "Attachments", ".txt", "text/plain", 1, 1),
        };

        var result = VolumeLayer.Build(sites, records, attachments, Now, Now);

        Assert.Equal([1L, 2, 3, 4, 5], result.Nodes.Keys.Order());
        Assert.Contains("⌛ 400 日", result.Nodes[2].SubLabel);
        Assert.Equal("database", result.Nodes[5].Badge!.Icon);
        Assert.DoesNotContain("⌛", result.Nodes[5].SubLabel);
        Assert.Contains("▲ 大容量", result.Nodes[3].SubLabel);
        Assert.Equal("1000 件以上", result.Nodes[3].SubLabel!.Split('・')[0]);
        Assert.Equal("1.0 GB", result.Nodes[3].Badge!.Label);
        Assert.Equal("warning", result.Nodes[3].Badge!.Icon);
        Assert.Contains("○ なし", result.Nodes[4].SubLabel);
        Assert.Equal("3.9 KB", result.Nodes[1].Badge!.Label);
    }

    [Fact]
    public void 詳細は種類別と拡張子別の内訳を出す_拡張子がなければContentType()
    {
        var sites = new List<SiteNode> { new(2, 0, "a", "Results") };
        var attachments = new List<SiteAttachmentRow>
        {
            Att(2, "Attachments", ".PDF", "application/pdf", 2, 3000),
            Att(2, "Attachments", ".pdf", "application/pdf", 1, 1000),
            Att(2, "Images", null, "image/png", 1, 500),
        };

        var result = VolumeLayer.Build(sites, [new SiteRecordStat { SiteId = 2, Count = 1, LastUpdated = Now.UtcDateTime }], attachments, Now, Now);

        var sections = result.Details[2];
        Assert.Contains(sections.Single(s => s.Title == "添付の種類").Items, i => i.Label == "添付ファイル" && i.Value == "3 件・3.9 KB");
        var byExt = sections.Single(s => s.Title.StartsWith("添付の拡張子別", StringComparison.Ordinal)).Items;
        Assert.Contains(byExt, i => i.Label == ".pdf" && i.Value == "3 件・3.9 KB");
        Assert.Contains(byExt, i => i.Label == "image/png");
    }

    [Fact]
    public async Task 添付の集計はキャッシュし_レコード数は毎回読む()
    {
        var time = new ManualTime(Now);
        var layer = new VolumeLayer(time);
        var reader = new VolumeFakeReader();
        var parameters = new Dictionary<string, string>();

        await layer.LoadAsync(new LayerContext(reader), parameters, CancellationToken.None);
        await layer.LoadAsync(new LayerContext(reader), parameters, CancellationToken.None);
        Assert.Equal(2, reader.RecordCalls);
        Assert.Equal(1, reader.AttachmentCalls);

        time.Advance(VolumeLayer.AttachmentCacheTtl + TimeSpan.FromSeconds(1));
        await layer.LoadAsync(new LayerContext(reader), parameters, CancellationToken.None);
        Assert.Equal(2, reader.AttachmentCalls);
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    public void SQLは_3方言とも読み取り専用の検査を通り_テナントで絞り_Binの実体を読まない(DatabaseProvider provider)
    {
        var sql = new PleasanterSql(new PleasanterOptions(provider, "x", "a", 7));
        string[] all = [sql.RecordStats(1000), sql.RecordAttachments, sql.SiteImageAttachments];
        foreach (var s in all)
        {
            ReadOnlyGuard.EnsureSelectOnly(s);
            Assert.Contains("TenantId", s, StringComparison.Ordinal);
            Assert.DoesNotContain("Bin]", s, StringComparison.Ordinal);
            Assert.DoesNotContain("Bin`", s, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Bin\"", s, StringComparison.Ordinal);
            Assert.DoesNotContain("Thumbnail", s, StringComparison.Ordinal);
        }

        Assert.Contains("'Attachments', 'Images'", sql.RecordAttachments, StringComparison.Ordinal);
    }

    [Fact]
    public void 最終更新の書き方は方言ごとに違う_MySQLは索引の逆順で1行()
    {
        var pg = new PleasanterSql(new PleasanterOptions(DatabaseProvider.PostgreSql, "x", "a", 1)).RecordStats(1000);
        var ms = new PleasanterSql(new PleasanterOptions(DatabaseProvider.SqlServer, "x", "a", 1)).RecordStats(1000);
        var my = new PleasanterSql(new PleasanterOptions(DatabaseProvider.MySql, "x", "a", 1)).RecordStats(1000);

        Assert.Contains("CROSS JOIN LATERAL", pg, StringComparison.Ordinal);
        Assert.Contains("LIMIT 1001", pg, StringComparison.Ordinal);
        Assert.Contains("CROSS APPLY", ms, StringComparison.Ordinal);
        Assert.Contains("TOP (1001)", ms, StringComparison.Ordinal);
        Assert.Contains("JOIN LATERAL", my, StringComparison.Ordinal);
        Assert.Contains("ON TRUE", my, StringComparison.Ordinal);
        Assert.Contains("ORDER BY i.`SiteId` DESC, i.`ReferenceType` DESC, i.`UpdatedTime` DESC LIMIT 1", my, StringComparison.Ordinal);
    }

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan span) => _now += span;
    }

    private sealed class VolumeFakeReader : IPleasanterReader, ISiteVolumeReader
    {
        public int RecordCalls { get; private set; }

        public int AttachmentCalls { get; private set; }

        public int? VolumeTenantId => 1;

        public Task<IReadOnlyList<SiteRecordStat>> GetRecordStatsAsync(int limit, CancellationToken cancellationToken)
        {
            RecordCalls++;
            return Task.FromResult<IReadOnlyList<SiteRecordStat>>([new SiteRecordStat { SiteId = 1, Count = 1, LastUpdated = Now.UtcDateTime }]);
        }

        public Task<IReadOnlyList<SiteAttachmentRow>> GetAttachmentRowsAsync(CancellationToken cancellationToken)
        {
            AttachmentCalls++;
            return Task.FromResult<IReadOnlyList<SiteAttachmentRow>>([]);
        }

        public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SiteNode>>([new(1, 0, "a", "Results")]);

        public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteInheritance>>([]);

        public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PermissionRow>>([]);

        public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DeptInfo>>([]);

        public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<GroupInfo>>([]);

        public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<UserInfo>>([]);

        public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<GroupMember>>([]);

        public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteSettingsRaw>>([]);

        public Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
    }
}
