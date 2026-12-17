using System.Text.Json;
using VehicleVision.PleasanterTools.DotNetClient.Models;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>権限の承継の切断と復活（Issue #35）: プレビュー（複製・影響・締め出し・循環）と実行（1 回の更新で、承継元と権限の全体）。</summary>
public sealed class InheritPermissionTests
{
    private static readonly UserInfo[] Users =
    [
        new(1, "operator", "操作者", 0, false),
        new(2, "alice", "アリス", 0, false),
        new(3, "bob", "ボブ", 0, false),
    ];

    // 10: 独自（操作者 511・アリス 1）  11: 10 の子で承継  13: 11 の子で 10 を承継  12: 独自（操作者 511・ボブ 1）
    // 14: 独自（アリスだけ管理。操作者は権限なし）  15: 14 の子で 14 を承継  16: 10 の子で 12 を承継（承継元が親でない）
    private static readonly SiteNode[] Sites =
    [
        new(10, 0, "親", "Sites"), new(11, 10, "子", "Wikis"), new(12, 0, "独立", "Sites"),
        new(13, 11, "孫", "Wikis"), new(14, 0, "別の管理", "Sites"), new(15, 14, "別の子", "Wikis"), new(16, 10, "他を承継", "Wikis"),
    ];

    private static readonly SiteInheritance[] Inheritances =
        [new(10, 10), new(11, 10), new(12, 12), new(13, 10), new(14, 14), new(15, 14), new(16, 12)];

    private static readonly PermissionRow[] Rows =
    [
        new(10, 0, 0, 1, 511), new(10, 0, 0, 2, 1),
        new(11, 0, 0, 3, 511), // 11 の自分の行（使われない）
        new(12, 0, 0, 1, 511), new(12, 0, 0, 3, 1),
        new(14, 0, 0, 2, 511),
    ];

    private sealed class Reader(IReadOnlyList<PermissionRow>? rows = null, IReadOnlyList<SiteInheritance>? inheritances = null) : IPleasanterReader
    {
        public Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteNode>>(Sites);

        public Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteInheritance>>(inheritances ?? Inheritances);

        public Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PermissionRow>>(rows ?? Rows);

        public Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DeptInfo>>([]);

        public Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<GroupInfo>>([]);

        public Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<UserInfo>>(Users);

        public Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<GroupMember>>([]);

        public Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SiteSettingsRaw>>([]);

        public Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
    }

    private sealed class Recording : IPleasanterWriteClient
    {
        public List<(long Site, long? Inherit, IReadOnlyList<string>? Permissions)> Updates { get; } = [];

        public WriteResult Result { get; set; } = WriteResult.Success;

        public Task<WriteResult> MoveSiteAsync(WriteCredential credential, long siteId, long parentId, CancellationToken cancellationToken) => Task.FromResult(Result);

        public Task<WriteResult> UpdateSiteAsync(WriteCredential credential, long siteId, SiteApiModel patch, CancellationToken cancellationToken)
        {
            Updates.Add((siteId, patch.InheritPermission, patch.Permissions));
            return Task.FromResult(Result);
        }

        public Task<WriteResult> CheckAsync(WriteCredential credential, CancellationToken cancellationToken) => Task.FromResult(Result);
    }

    private static InheritPermissionOperation Op(string? login = "operator") =>
        new(new WriteOptions(true, login, "http://localhost:1", false));

    private static JsonElement Req(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static Task<WritePlan> Plan(string json, string? login = "operator", IPleasanterReader? reader = null) =>
        Op(login).PlanAsync(new WritePlanContext(reader ?? new Reader(), 1, login), Req(json), CancellationToken.None);

    private static bool Has(IEnumerable<string> lines, string part) => lines.Any(l => l.Contains(part, StringComparison.Ordinal));

    [Fact]
    public async Task 切断_承継元の権限を複製し_読み取りの可否は変わらない旨と_子孫の扱いを示す()
    {
        var plan = await Plan("""{"siteId":11,"action":"disconnect"}""");
        Assert.True(plan.Executable);
        Assert.Equal("承継元", plan.Changes[0].Field);
        Assert.Contains("ID 10", plan.Changes[0].Before, StringComparison.Ordinal);
        Assert.Equal(["User,1,511", "User,2,1"], Req(plan.RequestJson).GetProperty("permissions").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(3, plan.Changes.Count);
        Assert.True(Has(plan.Notices, "変更は、このサイトに反映されなくなる"));
        Assert.True(Has(plan.Notices, "引き続き"), "子孫は承継元が変わらない");
        Assert.True(Has(plan.Notices, "読み取りの可否は変わらない"));
        Assert.True(Has(plan.Notices, "1 件残っている"), "サイト自身の使われない行が置き換えで消える");
    }

    [Fact]
    public async Task 切断_操作用の利用者だけにする_他の利用者の読み取りの喪失を示す()
    {
        var plan = await Plan("""{"siteId":11,"action":"disconnect","mode":"operator-only"}""");
        Assert.True(plan.Executable);
        Assert.Equal(["User,1,511"], Req(plan.RequestJson).GetProperty("permissions").EnumerateArray().Select(e => e.GetString()));
        Assert.True(Has(plan.Notices, "読み取りができなくなる利用者: 1 人"));
        var unknown = await Plan("""{"siteId":11,"action":"disconnect","mode":"operator-only"}""", login: null);
        Assert.False(unknown.Executable);
    }

    [Fact]
    public async Task 切断_承継していない_存在しない_承継元が無いを止める()
    {
        Assert.False((await Plan("""{"siteId":10,"action":"disconnect"}""")).Executable);
        Assert.Contains("見つからない", (await Plan("""{"siteId":999,"action":"disconnect"}""")).Blockers[0], StringComparison.Ordinal);

        var viaReader = new Reader(inheritances: [.. Inheritances.Where(i => i.SiteId != 11), new(11, 99)]);
        var missingHolder = await Plan("""{"siteId":11,"action":"disconnect"}""", reader: viaReader);
        Assert.False(missingHolder.Executable);
    }

    [Fact]
    public async Task 復活_承継元の前後_自身の行は使われなくなる旨_読み取りの変化を示す()
    {
        var plan = await Plan("""{"siteId":12,"action":"reconnect","holderId":10}""");
        Assert.True(plan.Executable);
        Assert.Single(plan.Changes);
        Assert.Contains("独自", plan.Changes[0].Before, StringComparison.Ordinal);
        Assert.Contains("ID 10", plan.Changes[0].After, StringComparison.Ordinal);
        Assert.True(Has(plan.Notices, "使われなくなる（DB には残る"));
        Assert.True(Has(plan.Notices, "読み取りができるようになる利用者: 1 人"));
        Assert.True(Has(plan.Notices, "読み取りができなくなる利用者: 1 人"));
        Assert.True(Has(plan.Notices, "承継元にしているサイトが 1 件"), "16 が 12 を承継している");
    }

    [Fact]
    public async Task 復活と切断のプレビューに_権限の行の違いを出す()
    {
        // 復活: 12 の実効の行（操作者 511・ボブ 1）と、10 の行（操作者 511・アリス 1）
        var reconnect = await Plan("""{"siteId":12,"action":"reconnect","holderId":10}""");
        Assert.Contains(reconnect.Notices, n => n.Contains("現在の実効の権限と新しい承継元の権限の違い") && n.Contains("現在の実効の権限だけ 1 件"));
        Assert.Contains(reconnect.Notices, n => n.Contains("ボブ") && n.Contains("現在の実効の権限だけ"));
        Assert.Contains(reconnect.Notices, n => n.Contains("アリス") && n.Contains("新しい承継元の権限だけ"));

        // 切断: 11 は承継しているが、自分の行（ボブ 511）が残っている。複製される行（10 の行）との違いを出す
        var disconnect = await Plan("""{"siteId":11,"action":"disconnect","mode":"copy"}""");
        Assert.Contains(disconnect.Notices, n => n.Contains("使われていない自身の行と複製される行の違い"));
        Assert.Contains(disconnect.Notices, n => n.Contains("ボブ") && n.Contains("使われていない自身の行だけ"));
    }

    [Fact]
    public async Task 復活_締め出し_承継元の承継_自分自身_変更なし_存在しない_権限の行が無いを止める()
    {
        var lockout = await Plan("""{"siteId":10,"action":"reconnect","holderId":14}""");
        Assert.False(lockout.Executable);
        Assert.True(Has(lockout.Blockers, "操作用の利用者"));

        Assert.True(Has((await Plan("""{"siteId":10,"action":"reconnect","holderId":11}""")).Blockers, "連鎖しない"));
        Assert.True(Has((await Plan("""{"siteId":10,"action":"reconnect","holderId":10}""")).Blockers, "自分自身"));
        Assert.True(Has((await Plan("""{"siteId":11,"action":"reconnect","holderId":10}""")).Blockers, "変更がない"));
        Assert.True(Has((await Plan("""{"siteId":10,"action":"reconnect","holderId":999}""")).Blockers, "見つからない"));

        var noRows = new Reader(rows: [.. Rows.Where(r => r.ReferenceId != 12)]);
        Assert.True(Has((await Plan("""{"siteId":10,"action":"reconnect","holderId":12}""", reader: noRows)).Blockers, "1 つも無い"));
    }

    [Fact]
    public async Task 復活_操作用の利用者が不明なら検査できない旨を注意に出す_付け替えも可()
    {
        var plan = await Plan("""{"siteId":13,"action":"reconnect","holderId":12}""", login: null);
        Assert.True(plan.Executable);
        Assert.True(Has(plan.Notices, "検査はできない"));
        Assert.Contains("ID 10", plan.Changes[0].Before, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"siteId":1}""")]
    [InlineData("""{"siteId":1,"action":"x"}""")]
    [InlineData("""{"siteId":1,"action":"disconnect","mode":"empty"}""")]
    [InlineData("""{"siteId":1,"action":"reconnect"}""")]
    [InlineData("""{"siteId":1,"action":"reconnect","holderId":0}""")]
    public async Task 形式が不正な要求は_ArgumentExceptionになる(string json) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Plan(json));

    [Fact]
    public async Task 同じ入力は同じ指紋_承継元の権限が変われば指紋が変わる()
    {
        const string body = """{"siteId":12,"action":"reconnect","holderId":10}""";
        var a = await Plan(body);
        Assert.Equal(a.Digest(), (await Plan(body)).Digest());
        var changed = await Plan(body, reader: new Reader(rows: [.. Rows, new(10, 0, 0, 3, 1)]));
        Assert.NotEqual(a.Digest(), changed.Digest());
        const string cut = """{"siteId":11,"action":"disconnect"}""";
        Assert.NotEqual((await Plan(cut)).Digest(), (await Plan(cut, reader: new Reader(rows: [.. Rows, new(10, 0, 0, 3, 1)]))).Digest());
    }

    [Fact]
    public async Task 切断の実行は_1回の更新で_承継元と全体を渡す_空は渡さない()
    {
        var plan = await Plan("""{"siteId":11,"action":"disconnect"}""");
        var client = new Recording();
        var context = new WriteExecuteContext(new Reader(), client, WriteCredential.ForCookie("a=b"), 1);
        Assert.True((await Op().ExecuteAsync(context, plan, CancellationToken.None)).Succeeded);
        Assert.Equal(11, client.Updates[0].Site);
        Assert.Equal(11, client.Updates[0].Inherit);
        Assert.Equal(["User,1,511", "User,2,1"], client.Updates[0].Permissions);
        Assert.Single(client.Updates);

        foreach (var json in new[] { """{"siteId":11,"action":"disconnect","permissions":[]}""", """{"siteId":11,"action":"disconnect","permissions":["User,1,1"]}""", """{"siteId":11,"action":"disconnect","permissions":["User,1"]}""" })
        {
            Assert.False((await Op().ExecuteAsync(context, plan with { RequestJson = json }, CancellationToken.None)).Succeeded);
        }

        Assert.Single(client.Updates);
        client.Result = new WriteResult(WriteFailure.Rejected, 500, "x", "None");
        Assert.Contains("拒否", (await Op().ExecuteAsync(context, plan, CancellationToken.None)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 復活の実行は_承継元だけを渡し_権限は渡さない()
    {
        var plan = await Plan("""{"siteId":12,"action":"reconnect","holderId":10}""");
        var client = new Recording();
        var context = new WriteExecuteContext(new Reader(), client, WriteCredential.ForCookie("a=b"), 1);
        Assert.True((await Op().ExecuteAsync(context, plan, CancellationToken.None)).Succeeded);
        Assert.Equal(12, client.Updates[0].Site);
        Assert.Equal(10, client.Updates[0].Inherit);
        Assert.Null(client.Updates[0].Permissions);

        Assert.False((await Op().ExecuteAsync(context, plan with { RequestJson = """{"siteId":12,"action":"reconnect","holderId":12}""" }, CancellationToken.None)).Succeeded);
        client.Result = new WriteResult(WriteFailure.Forbidden, 403, "x");
        Assert.Contains("権限の管理", (await Op().ExecuteAsync(context, plan, CancellationToken.None)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 画面用の現状は_候補は独自の権限のサイト_自分を除く()
    {
        var view = await InheritPermissionOperation.ViewAsync(new Reader(), 11, CancellationToken.None);
        Assert.NotNull(view);
        Assert.True(view.Inherits);
        Assert.Equal(10, view.HolderId);
        Assert.Equal([10L, 12L, 14L], view.Candidates.Select(c => c.Id));
        Assert.Equal([13L], view.SameHolderDescendants.Select(c => c.Id));
        Assert.Null(await InheritPermissionOperation.ViewAsync(new Reader(), 999, CancellationToken.None));
    }
}
