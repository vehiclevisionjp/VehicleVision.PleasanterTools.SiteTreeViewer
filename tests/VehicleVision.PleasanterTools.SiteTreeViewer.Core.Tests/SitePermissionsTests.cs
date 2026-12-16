using System.Text.Json;
using VehicleVision.PleasanterTools.DotNetClient.Models;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>サイトの権限の変更（Issue #36）: 差分の計算と検証（空・管理側の権限・締め出し）、プレビュー、実行（全体の置き換え）。</summary>
public sealed class SitePermissionsTests
{
    private const int Operator = 1;

    private static PermissionPrincipal U(int id) => new(PermissionPrincipalKind.User, id);

    private static PermissionPrincipal G(int id) => new(PermissionPrincipalKind.Group, id);

    private static PermissionPrincipal D(int id) => new(PermissionPrincipalKind.Dept, id);

    private static PermissionEdit Edit(PermissionGrant[]? add = null, PermissionPrincipal[]? remove = null, PermissionGrant[]? change = null) =>
        new(add ?? [], remove ?? [], change ?? []);

    private static readonly UserInfo[] Users =
    [
        new(1, "operator", "操作者", 0, false),
        new(2, "alice", "アリス", 10, false),
        new(3, "bob", "ボブ", 0, false),
    ];

    private static OperatorAccess Access() =>
        OperatorAccess.Find("OPERATOR", Users, [new DeptInfo(10, "d10", "営業", false)], [new GroupInfo(5, "管理グループ", false)], [new GroupMember(5, 0, 1)])!;

    private static readonly PermissionGrant[] Current =
    [
        new(U(Operator), 511),
        new(U(2), 1),
    ];

    [Fact]
    public void 追加_削除_変更を反映した全体を作る_元の並びを保ち_追加は末尾()
    {
        var r = SitePermissionPlanner.Apply(Current, Edit(add: [new(G(5), 5)], change: [new(U(2), 5)]), Access());
        Assert.Empty(r.Blockers);
        Assert.Equal(["User,1,511", "User,2,5", "Group,5,5"], r.After.Select(g => g.ToWire()));
        Assert.Single(r.Added);
        Assert.Single(r.Changed);
        Assert.Equal(1, r.Changed[0].Before.Bits);

        var removed = SitePermissionPlanner.Apply(Current, Edit(remove: [U(2)]), Access());
        Assert.Empty(removed.Blockers);
        Assert.Equal(["User,1,511"], removed.After.Select(g => g.ToWire()));
        Assert.Single(removed.Removed);
    }

    [Fact]
    public void 結果が空になる操作は止める_空の配列は渡せない()
    {
        var r = SitePermissionPlanner.Apply(Current, Edit(remove: [U(Operator), U(2)]));
        Assert.Contains(r.Blockers, b => b.Contains("1 つも残らない", StringComparison.Ordinal));
        Assert.Empty(r.After);
        Assert.Throws<InvalidOperationException>(() => SitePermissionPlanner.ToWire(r.After));
    }

    [Fact]
    public void 管理側の権限を持つ行が残らなければ止める()
    {
        var r = SitePermissionPlanner.Apply(Current, Edit(change: [new(U(Operator), 31)]));
        Assert.Contains(r.Blockers, b => b.Contains("サイト管理と権限管理の両方", StringComparison.Ordinal));
        // 128 だけ・256 だけ・別々の行に分けても、拒否される（実機の挙動。1 行に両方が要る）
        Assert.Contains(SitePermissionPlanner.Apply(Current, Edit(change: [new(U(Operator), 256)])).Blockers, b => b.Contains("サイト管理と権限管理の両方", StringComparison.Ordinal));
        Assert.Contains(SitePermissionPlanner.Apply(Current, Edit(change: [new(U(Operator), 128), new(U(2), 256)])).Blockers, b => b.Contains("サイト管理と権限管理の両方", StringComparison.Ordinal));
        Assert.DoesNotContain(SitePermissionPlanner.Apply(Current, Edit(change: [new(U(Operator), 384)])).Blockers, b => b.Contains("サイト管理と権限管理の両方", StringComparison.Ordinal));
    }

    [Fact]
    public void 操作する利用者の締め出しを止める_本人の行_グループ経由_全ユーザー経由()
    {
        // 本人の行から管理を外す（別の人に管理が残っていても、本人は失う）
        var r = SitePermissionPlanner.Apply([.. Current, new(U(3), 511)], Edit(change: [new(U(Operator), 31)]), Access());
        Assert.Contains(r.Blockers, b => b.Contains("操作用の利用者", StringComparison.Ordinal));

        // グループ経由で管理を持つ場合は、グループの行を消すと失う
        var viaGroup = new PermissionGrant[] { new(G(5), 511), new(U(3), 511) };
        var lost = SitePermissionPlanner.Apply(viaGroup, Edit(remove: [G(5)]), Access());
        Assert.Contains(lost.Blockers, b => b.Contains("サイト管理とも", StringComparison.Ordinal) || b.Contains("サイト管理と権限管理", StringComparison.Ordinal));

        // 別の経路（本人の行）が残るなら、失わない
        var kept = SitePermissionPlanner.Apply([.. viaGroup, new(U(Operator), 511)], Edit(remove: [G(5)]), Access());
        Assert.Empty(kept.Blockers);

        // 操作者が特定できなければ、この検査は行わない
        Assert.DoesNotContain(SitePermissionPlanner.Apply(Current, Edit(change: [new(U(Operator), 256), new(U(2), 1)]), null).Blockers, b => b.Contains("操作用", StringComparison.Ordinal));
    }

    [Fact]
    public void 存在しない行の削除_変更_既にある相手の追加_不正なビットを止める()
    {
        Assert.Contains(SitePermissionPlanner.Apply(Current, Edit(remove: [G(9)])).Blockers, b => b.Contains("削除する権限の行がない", StringComparison.Ordinal));
        Assert.Contains(SitePermissionPlanner.Apply(Current, Edit(change: [new(G(9), 1)])).Blockers, b => b.Contains("変更する権限の行がない", StringComparison.Ordinal));
        Assert.Contains(SitePermissionPlanner.Apply(Current, Edit(add: [new(U(2), 1)])).Blockers, b => b.Contains("すでに", StringComparison.Ordinal));
        Assert.Contains(SitePermissionPlanner.Apply(Current, Edit(add: [new(G(9), 0)])).Blockers, b => b.Contains("不正", StringComparison.Ordinal));
        Assert.Contains(SitePermissionPlanner.Apply(Current, Edit(add: [new(G(9), 512)])).Blockers, b => b.Contains("不正", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => SitePermissionPlanner.Apply(Current, Edit(add: [new(G(9), 1)], remove: [G(9)])));
    }

    [Theory]
    [InlineData("User,5,511", true)]
    [InlineData("User,-1,1", true)]
    [InlineData("Group,3,31", true)]
    [InlineData("Dept,2,1", true)]
    [InlineData("User,5", false)]
    [InlineData("User,5,1,1", false)]
    [InlineData("Team,5,1", false)]
    [InlineData("User,0,1", false)]
    [InlineData("Group,-1,1", false)]
    [InlineData("User,5,0", false)]
    [InlineData("User,5,-1", false)]
    [InlineData("User,5,512", false)]
    [InlineData("User,a,1", false)]
    [InlineData("", false)]
    public void 権限の文字列の形式を厳しく見る(string line, bool valid)
    {
        var grant = PermissionGrant.FromWire(line);
        Assert.Equal(valid, grant is not null);
        if (valid)
        {
            Assert.Equal(line, grant!.ToWire());
        }
    }

    [Fact]
    public void DBの行から全体を作る_解釈できない行は数える_同じ相手はまとめる()
    {
        var all = SitePermissionPlanner.FromRows(
            [new(1, 0, 0, 5, 1), new(1, 0, 3, 0, 4), new(1, 2, 0, 0, 1), new(1, 0, 0, -1, 1), new(1, 0, 0, 0, 1), new(1, 0, 0, 5, 4)], out var unreadable);
        Assert.Equal(1, unreadable);
        Assert.Equal(["User,5,5", "Group,3,4", "Dept,2,1", "User,-1,1"], all.Select(g => g.ToWire()));
    }

    // ---- 操作 -----------------------------------------------------------

    private sealed class Reader(IReadOnlyList<PermissionRow> rows, IReadOnlyList<SiteInheritance>? inheritances = null) : IPleasanterReader
    {
        public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SiteNode>>([new(10, 0, "親", "Sites"), new(11, 10, "子", "Wikis"), new(12, 10, "独立", "Wikis")]);

        public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(inheritances ?? [new(10, 10), new(11, 10), new(12, 12)]);

        public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) => Task.FromResult(rows);

        public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DeptInfo>>([new(10, "d10", "営業", false)]);

        public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GroupInfo>>([new(5, "管理グループ", false)]);

        public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<UserInfo>>(Users);

        public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GroupMember>>([new(5, 0, 1)]);

        public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteSettingsRaw>>([]);

        public Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
    }

    private static readonly PermissionRow[] OwnRows = [new(10, 0, 0, 1, 511), new(10, 0, 0, 2, 1)];

    private static SitePermissionsOperation Op(string? login = "operator") =>
        new(new WriteOptions(true, login, "http://localhost:1", false));

    private static JsonElement Req(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static Task<WritePlan> Plan(string json, IReadOnlyList<PermissionRow>? rows = null, IReadOnlyList<SiteInheritance>? inh = null, string? login = "operator") =>
        Op(login).PlanAsync(new WritePlanContext(new Reader(rows ?? OwnRows, inh), 1), Req(json), CancellationToken.None);

    [Fact]
    public async Task プレビューは_全体をRequestJsonへ入れ_変更前後と影響を示す()
    {
        var plan = await Plan("""{"siteId":10,"add":[{"type":"user","id":3,"bits":1}],"change":[{"type":"user","id":2,"bits":5}]}""");
        Assert.True(plan.Executable);
        Assert.Equal(2, plan.Changes.Count);
        Assert.Contains(plan.Changes, c => c.Before is null && c.After!.Contains("[1]", StringComparison.Ordinal));
        Assert.Contains(plan.Changes, c => c.Before is not null && c.Before.Contains("[1]", StringComparison.Ordinal) && c.After!.Contains("[5]", StringComparison.Ordinal));
        Assert.Equal(["User,1,511", "User,2,5", "User,3,1"], Req(plan.RequestJson).GetProperty("permissions").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains(plan.Notices, n => n.Contains("ボブ", StringComparison.Ordinal) && n.Contains("読み取りができるようになる", StringComparison.Ordinal));
        Assert.Contains(plan.Notices, n => n.Contains("承継している 1 件", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 読み取りを失う利用者を注意に出す_同じ入力は同じ指紋_現在の一覧が変われば指紋が変わる()
    {
        const string body = """{"siteId":10,"remove":[{"type":"user","id":2}]}""";
        var a = await Plan(body);
        var b = await Plan(body);
        Assert.Equal(a.Digest(), b.Digest());
        Assert.Contains(a.Notices, n => n.Contains("読み取りができなくなる", StringComparison.Ordinal) && n.Contains("アリス", StringComparison.Ordinal));

        // 別経路で、ボブが追加された後は、同じ要求でも、全体が変わるので指紋が合わない（同時の変更の検出）
        var changed = await Plan(body, [.. OwnRows, new(10, 0, 0, 3, 1)]);
        Assert.NotEqual(a.Digest(), changed.Digest());
    }

    [Fact]
    public async Task 空にする_管理側を失う_締め出す_要求は実行前に止める()
    {
        Assert.Contains((await Plan("""{"siteId":10,"remove":[{"type":"user","id":1},{"type":"user","id":2}]}""")).Blockers, b => b.Contains("1 つも残らない", StringComparison.Ordinal));
        Assert.Contains((await Plan("""{"siteId":10,"change":[{"type":"user","id":1,"bits":31}]}""")).Blockers, b => b.Contains("サイト管理と権限管理の両方", StringComparison.Ordinal));
        var lockout = await Plan("""{"siteId":10,"add":[{"type":"user","id":3,"bits":511}],"change":[{"type":"user","id":1,"bits":31}]}""");
        Assert.Contains(lockout.Blockers, b => b.Contains("操作用の利用者", StringComparison.Ordinal));
        Assert.False(lockout.Executable);
        // 操作用の利用者が未設定なら、締め出しの検査はできない旨を注意に出す
        var unset = await Plan("""{"siteId":10,"add":[{"type":"user","id":3,"bits":511}],"change":[{"type":"user","id":1,"bits":31}]}""", login: null);
        Assert.Contains(unset.Notices, n => n.Contains("検査はできない", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 存在しないサイト_承継しているサイト_存在しない相手を止める()
    {
        Assert.Contains((await Plan("""{"siteId":999,"add":[{"type":"user","id":3,"bits":1}]}""")).Blockers, b => b.Contains("見つからない", StringComparison.Ordinal));
        var inherited = await Plan("""{"siteId":11,"add":[{"type":"user","id":3,"bits":1}]}""");
        Assert.Contains(inherited.Blockers, b => b.Contains("承継している", StringComparison.Ordinal));
        Assert.Contains((await Plan("""{"siteId":10,"add":[{"type":"group","id":77,"bits":1}]}""")).Blockers, b => b.Contains("グループ", StringComparison.Ordinal));
        Assert.Contains((await Plan("""{"siteId":10,"add":[{"type":"dept","id":77,"bits":1}]}""")).Blockers, b => b.Contains("組織", StringComparison.Ordinal));
        // 全ユーザー（-1）は在る扱い
        Assert.Empty((await Plan("""{"siteId":10,"add":[{"type":"user","id":-1,"bits":1}]}""")).Blockers);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"siteId":"x"}""")]
    [InlineData("""{"siteId":10,"add":{}}""")]
    [InlineData("""{"siteId":10,"add":[{"type":"team","id":1,"bits":1}]}""")]
    [InlineData("""{"siteId":10,"add":[{"type":"user","id":1,"bits":0}]}""")]
    [InlineData("""{"siteId":10,"add":[{"type":"user","id":1}]}""")]
    [InlineData("""{"siteId":10,"remove":[{"type":"user"}]}""")]
    [InlineData("""{"siteId":10,"add":[{"type":"user","id":3,"bits":1}],"remove":[{"type":"user","id":3}]}""")]
    public async Task 形式が不正な要求は_ArgumentExceptionになる(string json) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Plan(json));

    private sealed class Recording : IPleasanterWriteClient
    {
        public List<(long Site, IReadOnlyList<string>? Permissions)> Updates { get; } = [];

        public WriteResult Result { get; set; } = WriteResult.Success;

        public Task<WriteResult> MoveSiteAsync(WriteCredential credential, long siteId, long parentId, CancellationToken cancellationToken) => Task.FromResult(Result);

        public Task<WriteResult> UpdateSiteAsync(WriteCredential credential, long siteId, SiteApiModel patch, CancellationToken cancellationToken)
        {
            Updates.Add((siteId, patch.Permissions));
            return Task.FromResult(Result);
        }

        public Task<WriteResult> CheckAsync(WriteCredential credential, CancellationToken cancellationToken) => Task.FromResult(Result);
    }

    [Fact]
    public async Task 実行は_全体を渡す_空は決して渡さない_500のNoneは読み替える()
    {
        var plan = await Plan("""{"siteId":10,"add":[{"type":"user","id":3,"bits":1}]}""");
        var client = new Recording();
        var credential = WriteCredential.ForCookie("a=b");
        var context = new WriteExecuteContext(new Reader(OwnRows), client, credential, 1);
        Assert.True((await Op().ExecuteAsync(context, plan, CancellationToken.None)).Succeeded);
        Assert.Equal(10, client.Updates[0].Site);
        Assert.Equal(["User,1,511", "User,2,1", "User,3,1"], client.Updates[0].Permissions);

        // 空の全体の計画を、実行へ渡されても、Pleasanter を呼ばない
        var empty = plan with { RequestJson = """{"siteId":10,"permissions":[]}""" };
        var refused = await Op().ExecuteAsync(context, empty, CancellationToken.None);
        Assert.False(refused.Succeeded);
        var bad = plan with { RequestJson = """{"siteId":10,"permissions":["User,1"]}""" };
        Assert.False((await Op().ExecuteAsync(context, bad, CancellationToken.None)).Succeeded);
        Assert.Single(client.Updates);

        client.Result = new WriteResult(WriteFailure.Rejected, 500, "x", "None");
        var rejected = await Op().ExecuteAsync(context, plan, CancellationToken.None);
        Assert.Contains("管理", rejected.Message, StringComparison.Ordinal);
    }
}
