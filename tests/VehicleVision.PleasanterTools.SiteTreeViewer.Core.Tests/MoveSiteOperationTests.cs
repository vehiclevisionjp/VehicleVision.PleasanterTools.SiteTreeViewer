using System.Text.Json;
using VehicleVision.PleasanterTools.DotNetClient.Models;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>サイトの移動（Issue #34）のプレビューと実行。</summary>
public sealed class MoveSiteOperationTests
{
    // トップ ─ 1 フォルダ A ─ 2 フォルダ B ─ 4 記録 D
    //        │            └ 3 記録 C
    //        └ 5 フォルダ E（個別の権限）
    private static readonly SiteNode[] Sites =
    [
        new(1, 0, "A", "Sites"),
        new(2, 1, "B", "Sites"),
        new(3, 1, "C", "Results"),
        new(4, 2, "D", "Results"),
        new(5, 0, "E", "Sites"),
    ];

    private static readonly SiteInheritance[] Inheritances = [new(1, 1), new(2, 1), new(3, 5), new(4, 4), new(5, 5)];

    private sealed class StubReader(IReadOnlyList<SiteNode> sites, IReadOnlyList<SiteInheritance> inheritances) : IPleasanterReader
    {
        public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) => Task.FromResult(sites);

        public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) => Task.FromResult(inheritances);

        public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RecordingClient(WriteResult result) : IPleasanterWriteClient
    {
        public List<string> Calls { get; } = [];

        public Task<WriteResult> MoveSiteAsync(WriteCredential credential, long siteId, long parentId, CancellationToken cancellationToken)
        {
            Calls.Add($"move {siteId} {parentId}");
            return Task.FromResult(result);
        }

        public Task<WriteResult> UpdateSiteAsync(WriteCredential credential, long siteId, SiteApiModel patch, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WriteResult> CheckAsync(WriteCredential credential, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static Task<WritePlan> Plan(string json, SiteNode[]? sites = null)
    {
        using var doc = JsonDocument.Parse(json);
        return new MoveSiteOperation().PlanAsync(new WritePlanContext(new StubReader(sites ?? Sites, Inheritances), null), doc.RootElement.Clone(), CancellationToken.None);
    }

    [Fact]
    public async Task 別の親へ_移動できる_前後の位置と_権限が変わらない旨を示す()
    {
        var plan = await Plan("""{"siteId":3,"parentId":5}""");
        Assert.True(plan.Executable);
        Assert.Equal([3L], plan.SiteIds);
        var parent = Assert.Single(plan.Changes, c => c.Field == "親");
        Assert.Equal("「A」（ID 1）", parent.Before);
        Assert.Equal("「E」（ID 5）", parent.After);
        var path = Assert.Single(plan.Changes, c => c.Field == "ツリー上の位置");
        Assert.Equal("サイトトップ / A / C", path.Before);
        Assert.Equal("サイトトップ / E / C", path.After);
        Assert.Contains(plan.Notices, n => n.StartsWith("移動しても、権限・承継は変わらない", StringComparison.Ordinal));
        // C は E の権限を承継している（移動するサイトの外のサイト）。移動先 E ではなく承継元が効くことを示す
        Assert.Contains(plan.Notices, n => n.Contains("承継している", StringComparison.Ordinal) && n.Contains("「E」（ID 5）", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 個別の権限のサイトは_権限の行が変わらない旨を示す()
    {
        var plan = await Plan("""{"siteId":1,"parentId":5}""");
        Assert.Contains(plan.Notices, n => n.Contains("個別の権限を持つ", StringComparison.Ordinal));
        Assert.Contains(plan.Notices, n => n.Contains("配下のサイト 3 件", StringComparison.Ordinal) && n.Contains("うち 1 件は", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 移動前の親を承継している場合は_その旨を示す()
    {
        var plan = await Plan("""{"siteId":2,"parentId":5}""");
        Assert.Contains(plan.Notices, n => n.Contains("移動前の親である", StringComparison.Ordinal) && n.Contains("新しい親「E」", StringComparison.Ordinal));
    }

    [Fact]
    public async Task トップへ移動できる()
    {
        var plan = await Plan("""{"siteId":2,"parentId":0}""");
        Assert.True(plan.Executable);
        Assert.Equal("サイトトップ（ID 0）", plan.Changes[0].After);
        Assert.Equal("サイトトップ / B", plan.Changes[1].After);
    }

    [Theory]
    [InlineData("""{"siteId":1,"parentId":1}""", "自身")]
    [InlineData("""{"siteId":1,"parentId":4}""", "子孫")]
    [InlineData("""{"siteId":5,"parentId":3}""", "フォルダ")]
    [InlineData("""{"siteId":3,"parentId":1}""", "同じ")]
    [InlineData("""{"siteId":3,"parentId":0}""", "")]
    public async Task 不正な移動先は_実行できない(string json, string word)
    {
        var plan = await Plan(json);
        if (word.Length == 0)
        {
            Assert.True(plan.Executable);
            return;
        }

        Assert.False(plan.Executable);
        Assert.Contains(plan.Blockers, b => b.Contains(word, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"siteId":99,"parentId":1}""")]
    [InlineData("""{"siteId":1,"parentId":99}""")]
    public async Task 存在しない対象と移動先は_実行できない(string json)
    {
        var plan = await Plan(json);
        Assert.False(plan.Executable);
        Assert.Contains("見つからない", Assert.Single(plan.Blockers), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 循環のある移動先でも_プレビューは有限で_位置は示さない()
    {
        SiteNode[] loop = [new(1, 2, "X", "Sites"), new(2, 1, "Y", "Sites"), new(3, 0, "Z", "Sites")];
        var plan = await Plan("""{"siteId":1,"parentId":2}""", loop);
        Assert.False(plan.Executable);
        Assert.DoesNotContain(plan.Changes, c => c.Field == "ツリー上の位置");
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"siteId":"1","parentId":0}""")]
    [InlineData("""{"siteId":0,"parentId":0}""")]
    [InlineData("""{"siteId":1,"parentId":-1}""")]
    [InlineData("""[1,2]""")]
    public async Task 要求が不正なら_引数の例外(string json) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Plan(json));

    [Fact]
    public async Task プレビューは_決定的で_指紋が安定する()
    {
        var a = await Plan("""{ "siteId": 3, "parentId": 5 }""");
        var b = await Plan("""{"parentId":5,"siteId":3}""");
        Assert.Equal(a.Digest(), b.Digest());
        Assert.NotEqual(a.Digest(), (await Plan("""{"siteId":3,"parentId":0}""")).Digest());
    }

    [Fact]
    public async Task 実行は_クライアントの移動を呼び_結果をそのまま返す()
    {
        var plan = await Plan("""{"siteId":3,"parentId":5}""");
        var client = new RecordingClient(WriteResult.Success);
        var result = await new MoveSiteOperation().ExecuteAsync(
            new WriteExecuteContext(new StubReader(Sites, Inheritances), client, WriteCredential.ForCookie(".AspNetCore.Cookies=x"), null), plan, CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Equal(["move 3 5"], client.Calls);
    }

    [Fact]
    public async Task 権限が足りない場合は_3_か所の権限を示す文言にする()
    {
        var plan = await Plan("""{"siteId":3,"parentId":0}""");
        var forbidden = new WriteResult(WriteFailure.Forbidden, 403, "土台の文言", "You do not have permission to perform this operation.");
        var result = await new MoveSiteOperation().ExecuteAsync(
            new WriteExecuteContext(new StubReader(Sites, Inheritances), new RecordingClient(forbidden), WriteCredential.ForCookie(".AspNetCore.Cookies=x"), null), plan, CancellationToken.None);
        Assert.Equal(WriteFailure.Forbidden, result.Failure);
        Assert.Contains("3 か所", result.Message, StringComparison.Ordinal);
        Assert.Contains("トップへの移動", result.Message, StringComparison.Ordinal);
        Assert.Equal("You do not have permission to perform this operation.", result.ServerMessage);
    }

    [Theory]
    [InlineData(5, 1, true)]
    [InlineData(3, 5, false)]
    public async Task サイトトップ直下からの移動の拒否は_サーバー設定の制限も示す(long siteId, long parentId, bool mentioned)
    {
        var plan = await Plan($$"""{"siteId":{{siteId}},"parentId":{{parentId}}}""");
        var forbidden = new WriteResult(WriteFailure.Forbidden, 403, "土台の文言", "You do not have permission to perform this operation.");
        var result = await new MoveSiteOperation().ExecuteAsync(
            new WriteExecuteContext(new StubReader(Sites, Inheritances), new RecordingClient(forbidden), WriteCredential.ForCookie(".AspNetCore.Cookies=x"), null), plan, CancellationToken.None);
        Assert.Equal(mentioned, result.Message.Contains("DisableMovingFromTopSite", StringComparison.Ordinal));
        Assert.Contains("3 か所", result.Message, StringComparison.Ordinal);
    }
}
