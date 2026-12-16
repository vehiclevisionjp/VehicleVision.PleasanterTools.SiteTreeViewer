using System.Text.Json;
using VehicleVision.PleasanterTools.DotNetClient;
using VehicleVision.PleasanterTools.DotNetClient.Models;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

/// <summary>書き込みの土台（Issue #33）: 設定の検査・資格情報の決定・エラーの読み替え・プレビューと確認の流れ。</summary>
public sealed class WriteFoundationTests
{
    private const string Secret = "SECRET-KEY-VALUE-123";

    private static Dictionary<string, string?> Env(params (string, string)[] pairs) =>
        pairs.ToDictionary(p => p.Item1, p => (string?)p.Item2);

    private static WriteOptions Parse(params (string, string)[] pairs)
    {
        var map = Env(pairs);
        return WriteOptions.FromSettings(name => map.GetValueOrDefault(name));
    }

    private static readonly WriteEnvironment OnlyPleasanter = new(true, true, false, "https://pleasanter.example");
    private static readonly WriteEnvironment WithPassword = new(true, true, true, "https://pleasanter.example");

    [Fact]
    public void 既定は無効で_検査は何も言わない()
    {
        var options = Parse();
        Assert.False(options.Enabled);
        Assert.Empty(options.Validate(new WriteEnvironment(false, false, false, null)));
        Assert.Empty(WriteOptions.Disabled.Validate(WithPassword));
    }

    [Fact]
    public void 値が真偽でなければ_設定を読めない() =>
        Assert.Throws<InvalidOperationException>(() => Parse((WriteOptions.EnabledSetting, "yes")));

    [Fact]
    public void 有効で_認証が無効なら_起動しない()
    {
        var errors = Parse((WriteOptions.EnabledSetting, "true"), (WriteOptions.BaseUrlSetting, "https://p.example"))
            .Validate(new WriteEnvironment(false, false, false, null));
        Assert.Contains(errors, e => e.Contains("authentication", StringComparison.Ordinal));
    }

    [Fact]
    public void 方式1だけなら_操作用の利用者は要らない()
    {
        var errors = Parse((WriteOptions.EnabledSetting, "true")).Validate(OnlyPleasanter);
        Assert.Empty(errors);
    }

    [Fact]
    public void 方式1以外が有効で_操作用の利用者が未設定なら_起動しない()
    {
        var errors = Parse((WriteOptions.EnabledSetting, "true")).Validate(WithPassword);
        Assert.Contains(errors, e => e.Contains(WriteOptions.OperatorLoginIdSetting, StringComparison.Ordinal));
        Assert.Empty(Parse((WriteOptions.EnabledSetting, "true"), (WriteOptions.OperatorLoginIdSetting, "stv-operator")).Validate(WithPassword));
    }

    [Fact]
    public void PleasanterのURLが無い_または使えないなら_起動しない()
    {
        var none = new WriteEnvironment(true, true, false, null);
        Assert.NotEmpty(Parse((WriteOptions.EnabledSetting, "true")).Validate(none));
        Assert.NotEmpty(Parse((WriteOptions.EnabledSetting, "true"), (WriteOptions.BaseUrlSetting, "http://pleasanter.example")).Validate(none));
        Assert.Empty(Parse((WriteOptions.EnabledSetting, "true"), (WriteOptions.BaseUrlSetting, "http://localhost:8080")).Validate(none));
        Assert.Empty(Parse(
            (WriteOptions.EnabledSetting, "true"), (WriteOptions.BaseUrlSetting, "http://pleasanter.test:8080"), (WriteOptions.AllowInsecureHttpSetting, "true")).Validate(none));
        Assert.NotEmpty(Parse((WriteOptions.EnabledSetting, "true"), (WriteOptions.BaseUrlSetting, "https://u:p@pleasanter.example")).Validate(none));
    }

    [Fact]
    public void URLの指定が無ければ_方式1の内部URLを使う()
    {
        var options = Parse((WriteOptions.EnabledSetting, "true"));
        Assert.Equal("https://pleasanter.example", options.EffectiveBaseUrl(OnlyPleasanter));
        Assert.Equal("https://other.example", Parse((WriteOptions.BaseUrlSetting, "https://other.example")).EffectiveBaseUrl(OnlyPleasanter));
    }

    private sealed class FakeKeys(string? key, bool throws = false) : IOperatorKeyReader
    {
        public List<string> Asked { get; } = [];

        public Task<OperatorApiKey?> FindApiKeyAsync(string loginId, CancellationToken cancellationToken)
        {
            Asked.Add(loginId);
            return throws
                ? throw new InvalidOperationException("driver says: password authentication failed for " + Secret)
                : Task.FromResult(key is null ? null : new OperatorApiKey(key));
        }
    }

    [Fact]
    public async Task 無効なら_資格情報は決まらず_キーも読まない()
    {
        var keys = new FakeKeys(Secret);
        var result = await WriteCredentialResolver.ResolveAsync(WriteOptions.Disabled, false, null, keys, default);
        Assert.False(result.Available);
        Assert.Equal(WriteUnavailableReason.Disabled, result.Reason);
        Assert.Empty(keys.Asked);
    }

    [Fact]
    public async Task 方式1は_本人のクッキーで書き_キーは読まない()
    {
        var keys = new FakeKeys(Secret);
        var options = Parse((WriteOptions.EnabledSetting, "true"), (WriteOptions.OperatorLoginIdSetting, "op"));
        var result = await WriteCredentialResolver.ResolveAsync(options, true, ".AspNetCore.Cookies=abc", keys, default);
        Assert.Equal(WriteCredentialKinds.PleasanterCookie, result.Credential!.Kind);
        Assert.Empty(keys.Asked);
        Assert.Equal(WriteUnavailableReason.NoCookie, (await WriteCredentialResolver.ResolveAsync(options, true, "", keys, default)).Reason);
    }

    [Fact]
    public async Task 方式1以外は_操作用の利用者のキーを読む_その1人だけ()
    {
        var keys = new FakeKeys(Secret);
        var options = Parse((WriteOptions.EnabledSetting, "true"), (WriteOptions.OperatorLoginIdSetting, "stv-operator"));
        var result = await WriteCredentialResolver.ResolveAsync(options, false, "ignored", keys, default);
        Assert.Equal(WriteCredentialKinds.OperatorApiKey, result.Credential!.Kind);
        Assert.Equal("stv-operator", result.Credential.OperatorLoginId);
        Assert.Equal(["stv-operator"], keys.Asked);
    }

    [Fact]
    public async Task 操作用の利用者が未設定_キーが無い_読めないときは_書き込めない_理由に秘密が出ない()
    {
        var enabled = Parse((WriteOptions.EnabledSetting, "true"));
        Assert.Equal(WriteUnavailableReason.NoOperator, (await WriteCredentialResolver.ResolveAsync(enabled, false, null, new FakeKeys(Secret), default)).Reason);

        var withOperator = Parse((WriteOptions.EnabledSetting, "true"), (WriteOptions.OperatorLoginIdSetting, "op"));
        Assert.Equal(WriteUnavailableReason.NoApiKey, (await WriteCredentialResolver.ResolveAsync(withOperator, false, null, new FakeKeys(null), default)).Reason);

        var failed = await WriteCredentialResolver.ResolveAsync(withOperator, false, null, new FakeKeys(Secret, throws: true), default);
        Assert.Equal(WriteUnavailableReason.ReadFailed, failed.Reason);
        Assert.Null(failed.Credential);
        foreach (var reason in Enum.GetValues<WriteUnavailableReason>())
        {
            Assert.DoesNotContain(Secret, WriteMessages.ForUnavailable(reason), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(401, WriteFailure.Unauthorized)]
    [InlineData(403, WriteFailure.Forbidden)]
    [InlineData(404, WriteFailure.NotFound)]
    [InlineData(400, WriteFailure.InvalidRequest)]
    [InlineData(429, WriteFailure.Transient)]
    [InlineData(500, WriteFailure.Rejected)]
    [InlineData(418, WriteFailure.Unknown)]
    public void Pleasanterの応答は_分類され_利用者向けの文言になる(int status, WriteFailure expected)
    {
        var credential = WriteCredential.ForOperator(new OperatorApiKey(Secret), "op");
        var kind = status == 401 ? PleasanterErrorKind.Unauthorized : PleasanterErrorKind.Permanent;
        var result = DotNetWriteClient.Map(new PleasanterResponse(kind, status, 0, "raw " + Secret + " text", null), credential);
        Assert.Equal(expected, result.Failure);
        Assert.False(result.Succeeded);
        Assert.DoesNotContain(Secret, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("raw", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, result.ServerMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void 要求が受け付けられない_400の文言は_原因のTokenと_対処のAPIキー_TokenCheckの設定を示す()
    {
        var text = WriteMessages.ForFailure(WriteFailure.InvalidRequest, 400, null);
        Assert.Contains("TokenCheck", text, StringComparison.Ordinal);
        Assert.Contains("Token", text, StringComparison.Ordinal);
        Assert.Contains("API キー", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 本文のStatusCodeだけでも_分類する()
    {
        var credential = WriteCredential.ForOperator(new OperatorApiKey(Secret), "op");
        var body = System.Text.Json.Nodes.JsonNode.Parse("{\"Id\":1,\"StatusCode\":403,\"Message\":\"x\"}");
        var result = DotNetWriteClient.Map(new PleasanterResponse(PleasanterErrorKind.Permanent, null, 1, "x", body), credential);
        Assert.Equal(WriteFailure.Forbidden, result.Failure);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("None")]
    public void 内部エラーでMessageがNoneか空なら_原因が分からない旨に読み替える(string? message)
    {
        var credential = WriteCredential.ForOperator(new OperatorApiKey(Secret), "op");
        var result = DotNetWriteClient.Map(new PleasanterResponse(PleasanterErrorKind.Permanent, 500, null, message), credential);
        Assert.Equal(WriteFailure.Rejected, result.Failure);
        Assert.Contains("原因の説明は返されなかった", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("None", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 成功の応答は_成功()
    {
        var credential = WriteCredential.ForCookie("a=b");
        Assert.True(DotNetWriteClient.Map(new PleasanterResponse(PleasanterErrorKind.None, 200, 1, "Success"), credential).Succeeded);
    }

    [Fact]
    public void サーバーの文言にキーやクッキーが含まれていれば_伏せる()
    {
        var credential = WriteCredential.ForCookie(".AspNetCore.Cookies=" + Secret);
        var text = DotNetWriteClient.Sanitize("echo " + ".AspNetCore.Cookies=" + Secret + " end", credential);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.True(DotNetWriteClient.Sanitize(new string('x', 1000), credential)!.Length <= 200);
    }

    // ---- 共通の流れ ----

    private sealed class FakeClient : IPleasanterWriteClient
    {
        public List<string> Calls { get; } = [];

        public Task<WriteResult> MoveSiteAsync(WriteCredential credential, long siteId, long parentId, CancellationToken cancellationToken)
        {
            Calls.Add($"move {siteId} {parentId}");
            return Task.FromResult(WriteResult.Success);
        }

        public Task<WriteResult> UpdateSiteAsync(WriteCredential credential, long siteId, SiteApiModel patch, CancellationToken cancellationToken)
        {
            Calls.Add($"update {siteId}");
            return Task.FromResult(WriteResult.Success);
        }

        public Task<WriteResult> CheckAsync(WriteCredential credential, CancellationToken cancellationToken) => Task.FromResult(WriteResult.Success);
    }

    /// <summary>テスト用の操作。サイトの親の変更を、プレビューして実行する。</summary>
    private sealed class FakeMove(Func<long> currentParent) : IWriteOperation
    {
        public string Key => "fake-move";

        public string DisplayName => "テスト用の移動";

        public Task<WritePlan> PlanAsync(WritePlanContext context, JsonElement request, CancellationToken cancellationToken)
        {
            var site = request.TryGetProperty("siteId", out var s) && s.TryGetInt64(out var id) ? id : throw new ArgumentException("siteId が要る。\n詳細");
            var parent = request.GetProperty("parentId").GetInt64();
            var changes = new List<WriteChange> { new("サイト " + site, site, "親", currentParent().ToString(), parent.ToString()) };
            var blockers = parent == site ? new List<string> { "自分自身へは移動できない。" } : [];
            return Task.FromResult(new WritePlan(Key, "サイトを移動する", [site], changes, ["権限は変わらない。"], blockers, request.GetRawText()));
        }

        public Task<WriteResult> ExecuteAsync(WriteExecuteContext context, WritePlan plan, CancellationToken cancellationToken) =>
            context.Client.MoveSiteAsync(context.Credential, plan.SiteIds[0], long.Parse(plan.Changes[0].After!, System.Globalization.CultureInfo.InvariantCulture), cancellationToken);
    }

    /// <summary>プレビューと実行の再計画に渡った、操作する利用者のログイン ID を控える操作。</summary>
    private sealed class CaptureOperator : IWriteOperation
    {
        public List<string?> Seen { get; } = [];

        public string Key => "capture-operator";

        public string DisplayName => "テスト用";

        public Task<WritePlan> PlanAsync(WritePlanContext context, JsonElement request, CancellationToken cancellationToken)
        {
            Seen.Add(context.OperatorLoginId);
            return Task.FromResult(new WritePlan(Key, "確認", [1], [new WriteChange("サイト 1", 1, "親", "0", "2")], [], [], request.GetRawText()));
        }

        public Task<WriteResult> ExecuteAsync(WriteExecuteContext context, WritePlan plan, CancellationToken cancellationToken)
        {
            Seen.Add("execute:" + context.OperatorLoginId);
            return Task.FromResult(WriteResult.Success);
        }
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void 登録簿は_キーの形と重複を検査する()
    {
        Assert.Throws<InvalidOperationException>(() => new WriteOperationRegistry([new FakeMove(() => 1), new FakeMove(() => 1)]));
        var registry = new WriteOperationRegistry([new FakeMove(() => 1)]);
        Assert.NotNull(registry.Find("fake-move"));
        Assert.Null(registry.Find("other"));
    }

    [Fact]
    public async Task プレビューは_書かず_指紋を返す_状態が変われば指紋も変わる()
    {
        var parent = 1L;
        var client = new FakeClient();
        var runner = new WriteRunner(new WriteOperationRegistry([new FakeMove(() => parent)]));
        var context = new WritePlanContext(new FakeReader(), 1);
        var request = Json("{\"siteId\":5,\"parentId\":9}");

        var first = await runner.PreviewAsync("fake-move", request, context, default);
        Assert.Equal(WriteRunStatus.Ok, first.Status);
        Assert.Equal(64, first.Digest!.Length);
        Assert.Empty(client.Calls);
        Assert.Equal(first.Digest, (await runner.PreviewAsync("fake-move", request, context, default)).Digest);

        parent = 2;
        Assert.NotEqual(first.Digest, (await runner.PreviewAsync("fake-move", request, context, default)).Digest);
        Assert.Equal(WriteRunStatus.UnknownOperation, (await runner.PreviewAsync("nope", request, context, default)).Status);
        var bad = await runner.PreviewAsync("fake-move", Json("{}"), context, default);
        Assert.Equal(WriteRunStatus.BadRequest, bad.Status);
        Assert.Equal("siteId が要る。", bad.Error);
    }

    [Fact]
    public async Task 実行は_確認の指紋が合うときだけ()
    {
        var parent = 1L;
        var client = new FakeClient();
        var runner = new WriteRunner(new WriteOperationRegistry([new FakeMove(() => parent)]));
        var request = Json("{\"siteId\":5,\"parentId\":9}");
        var context = new WriteExecuteContext(new FakeReader(), client, WriteCredential.ForOperator(new OperatorApiKey(Secret), "op"), 1);
        var preview = await runner.PreviewAsync("fake-move", request, new WritePlanContext(context.Reader, 1), default);

        // 確認なし・誤り・状態の変化は、Pleasanter を呼ばない
        Assert.Equal(WriteRunStatus.ConfirmationMismatch, (await runner.ExecuteAsync("fake-move", request, null, context, default)).Status);
        Assert.Equal(WriteRunStatus.ConfirmationMismatch, (await runner.ExecuteAsync("fake-move", request, new string('0', 64), context, default)).Status);
        parent = 3;
        Assert.Equal(WriteRunStatus.ConfirmationMismatch, (await runner.ExecuteAsync("fake-move", request, preview.Digest, context, default)).Status);
        Assert.Empty(client.Calls);

        parent = 1;
        var done = await runner.ExecuteAsync("fake-move", request, preview.Digest, context, default);
        Assert.Equal(WriteRunStatus.Ok, done.Status);
        Assert.True(done.Result!.Succeeded);
        Assert.Equal(["move 5 9"], client.Calls);
    }

    [Fact]
    public async Task 止める理由があれば_指紋が合っても実行しない()
    {
        var client = new FakeClient();
        var runner = new WriteRunner(new WriteOperationRegistry([new FakeMove(() => 1)]));
        var request = Json("{\"siteId\":5,\"parentId\":5}");
        var context = new WriteExecuteContext(new FakeReader(), client, WriteCredential.ForCookie("a=b"), 1);
        var preview = await runner.PreviewAsync("fake-move", request, new WritePlanContext(context.Reader, 1), default);
        Assert.False(preview.Plan!.Executable);

        var outcome = await runner.ExecuteAsync("fake-move", request, preview.Digest, context, default);
        Assert.Equal(WriteRunStatus.Blocked, outcome.Status);
        Assert.Empty(client.Calls);
    }

    [Fact]
    public async Task 操作する利用者のログイン_ID_は_プレビューと実行の再計画へ渡る()
    {
        var capture = new CaptureOperator();
        var runner = new WriteRunner(new WriteOperationRegistry([capture]));
        var request = Json("{}");
        var preview = await runner.PreviewAsync("capture-operator", request, new WritePlanContext(new FakeReader(), 1, "alice"), default);
        var context = new WriteExecuteContext(new FakeReader(), new FakeClient(), WriteCredential.ForCookie("a=b"), 1, "alice");
        var done = await runner.ExecuteAsync("capture-operator", request, preview.Digest, context, default);

        Assert.Equal(WriteRunStatus.Ok, done.Status);
        Assert.Equal(["alice", "alice", "execute:alice"], capture.Seen);
        // 省略した場合は null（既存の呼び出しは変わらない）
        Assert.Null(new WritePlanContext(new FakeReader(), 1).OperatorLoginId);
    }
}
