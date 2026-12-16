using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.DotNetClient.Models;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Writing;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>書き込みの共通の経路（Issue #33）。無効なら開かず、有効なら、門・確認・監査ログを通る。</summary>
[Collection(WebCollection.Name)]
public sealed class WriteEndpointsTests
{
    private const string Secret = "SECRET-KEY-VALUE-123";
    private const string PleasanterCookie = ".AspNetCore.Cookies=pleasanter-cookie-value";

    private static readonly Dictionary<string, string> Enabled = new()
    {
        ["SITETREEVIEWER_WRITE_ENABLED"] = "true",
        ["SITETREEVIEWER_WRITE_PLEASANTER_BASEURL"] = "http://localhost:1",
    };

    private sealed class RecordingAudit : IAuditLogStore
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken = default)
        {
            lock (Entries)
            {
                Entries.Add(entry);
            }

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AuditEntry>> ListAsync(AuditLogQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(Entries.ToList());

        public Task<int> DeleteOlderThanAsync(DateTimeOffset threshold, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class RecordingClient : IPleasanterWriteClient
    {
        public List<string> Calls { get; } = [];

        public WriteResult Result { get; set; } = WriteResult.Success;

        public Task<WriteResult> MoveSiteAsync(WriteCredential credential, long siteId, long parentId, CancellationToken cancellationToken)
        {
            Calls.Add($"move {siteId} {parentId} {credential.Kind}");
            return Task.FromResult(Result);
        }

        public Task<WriteResult> UpdateSiteAsync(WriteCredential credential, long siteId, SiteApiModel patch, CancellationToken cancellationToken) =>
            Task.FromResult(Result);

        public Task<WriteResult> CheckAsync(WriteCredential credential, CancellationToken cancellationToken) => Task.FromResult(Result);
    }

    private sealed class MoveOp : IWriteOperation
    {
        public string Key => "test-move";

        public string DisplayName => "テスト用の移動";

        public Task<WritePlan> PlanAsync(WritePlanContext context, JsonElement request, CancellationToken cancellationToken)
        {
            var site = request.GetProperty("siteId").GetInt64();
            var parent = request.GetProperty("parentId").GetInt64();
            return Task.FromResult(new WritePlan(
                Key, "サイトを移動する", [site], [new WriteChange("サイト", site, "親", "1", parent.ToString())], ["権限は変わらない。"], [], request.GetRawText()));
        }

        public Task<WriteResult> ExecuteAsync(WriteExecuteContext context, WritePlan plan, CancellationToken cancellationToken) =>
            context.Client.MoveSiteAsync(context.Credential, plan.SiteIds[0], 9, cancellationToken);
    }

    private static (WebApplicationFactory<Program> Factory, RecordingAudit Audit, RecordingClient Client) Build(AppFixture app)
    {
        var audit = new RecordingAudit();
        var client = new RecordingClient();
        var factory = app.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAuditLogStore>(audit);
            services.AddSingleton<IPleasanterWriteClient>(client);
            services.AddWriteOperation<MoveOp>();
            services.AddScoped<IOperatorKeyReader>(_ => new ThrowingKeys());
        }));
        return (factory, audit, client);
    }

    private sealed class ThrowingKeys : IOperatorKeyReader
    {
        public Task<OperatorApiKey?> FindApiKeyAsync(string loginId, CancellationToken cancellationToken) =>
            Task.FromResult<OperatorApiKey?>(new OperatorApiKey(Secret));
    }

    private static HttpRequestMessage Post(string url, string json, string cookie, string? origin = null, string mediaType = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, mediaType) };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        return request;
    }

    private static HttpRequestMessage Get(string url, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        return request;
    }

    [Theory]
    [InlineData("GET", "/api/write/status")]
    [InlineData("POST", "/api/write/test-move/preview")]
    [InlineData("POST", "/api/write/test-move/execute")]
    public async Task 無効のあいだは_書き込みの経路が開かない_既存の経路は変わらない(string method, string path)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var request = method == "GET" ? Get(path, cookie) : Post(path, "{}", cookie);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);

        // 書き込みの部品は、DI に載らない
        Assert.Null(app.Factory.Services.GetService<WriteRunner>());
        Assert.Null(app.Factory.Services.GetService<IPleasanterWriteClient>());
        Assert.False(app.Factory.Services.GetRequiredService<WriteOptions>().Enabled);
    }

    [Fact]
    public async Task 有効でも_ログインしていなければ_401()
    {
        using var app = new AppFixture(Enabled);
        var (factory, _, _) = Build(app);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/write/status", "a=b"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Post("/api/write/test-move/preview", "{}", "a=b"))).StatusCode);
    }

    [Fact]
    public async Task 状態は_Pleasanterの認証クッキーが無ければ_書けない旨を返し_あれば使える()
    {
        using var app = new AppFixture(Enabled);
        var (factory, _, _) = Build(app);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost") });
        var session = await app.SignInAsync(client);

        using var without = JsonDocument.Parse(await (await client.SendAsync(Get("/api/write/status", session))).Content.ReadAsStringAsync());
        Assert.False(without.RootElement.GetProperty("available").GetBoolean());
        Assert.Equal("NoCookie", without.RootElement.GetProperty("reason").GetString());

        using var with = JsonDocument.Parse(await (await client.SendAsync(Get("/api/write/status", session + "; " + PleasanterCookie))).Content.ReadAsStringAsync());
        Assert.True(with.RootElement.GetProperty("available").GetBoolean());
        Assert.Equal("pleasanter-cookie", with.RootElement.GetProperty("credential").GetString());
        Assert.Contains(with.RootElement.GetProperty("operations").EnumerateArray(), o => o.GetProperty("key").GetString() == "test-move");

        // 転送の規則は方式 1 の確認と同じ（Pleasanter_SessionGuid だけでは、認証クッキーが無いので書けない）
        using var guidOnly = JsonDocument.Parse(await (await client.SendAsync(Get("/api/write/status", session + "; Pleasanter_SessionGuid=x"))).Content.ReadAsStringAsync());
        Assert.Equal("NoCookie", guidOnly.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task プレビューから確認を経て実行し_監査ログに残る_秘密は残らない()
    {
        using var app = new AppFixture(Enabled);
        var (factory, audit, write) = Build(app);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost") });
        var cookie = await app.SignInAsync(client) + "; " + PleasanterCookie;
        const string Body = "{\"request\":{\"siteId\":5,\"parentId\":9}}";

        var previewResponse = await client.SendAsync(Post("/api/write/test-move/preview", Body, cookie));
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        using var preview = JsonDocument.Parse(await previewResponse.Content.ReadAsStringAsync());
        var digest = preview.RootElement.GetProperty("digest").GetString()!;
        Assert.True(preview.RootElement.GetProperty("executable").GetBoolean());
        Assert.Empty(write.Calls);

        // 確認なし・誤った指紋は、実行しない
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(Post("/api/write/test-move/execute", Body, cookie))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.SendAsync(Post("/api/write/test-move/execute", "{\"request\":{\"siteId\":5,\"parentId\":9},\"digest\":\"" + new string('0', 64) + "\"}", cookie))).StatusCode);
        Assert.Empty(write.Calls);

        var executed = await client.SendAsync(Post("/api/write/test-move/execute", "{\"request\":{\"siteId\":5,\"parentId\":9},\"digest\":\"" + digest + "\"}", cookie));
        Assert.Equal(HttpStatusCode.OK, executed.StatusCode);
        Assert.Equal(["move 5 9 pleasanter-cookie"], write.Calls);

        var executedEntry = Assert.Single(audit.Entries, e => e.Action == "write.executed");
        Assert.True(executedEntry.Succeeded);
        Assert.Equal("site", executedEntry.TargetType);
        Assert.Equal("5", executedEntry.TargetId);
        Assert.Equal(2, audit.Entries.Count(e => e.Action == "write.rejected"));
        Assert.Contains("\"operation\":\"test-move\"", executedEntry.DetailJson, StringComparison.Ordinal);
        Assert.Contains("\"before\"", executedEntry.DetailJson?.ToLowerInvariant() ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("pleasanter-cookie", executedEntry.DetailJson, StringComparison.Ordinal); // 資格情報の「出どころの名前」だけ
        foreach (var entry in audit.Entries)
        {
            Assert.DoesNotContain("pleasanter-cookie-value", entry.DetailJson ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, entry.DetailJson ?? string.Empty, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Pleasanterに拒否されたら_502と利用者向けの文言_監査ログは失敗()
    {
        using var app = new AppFixture(Enabled);
        var (factory, audit, write) = Build(app);
        write.Result = new WriteResult(WriteFailure.Forbidden, 403, WriteMessages.ForFailure(WriteFailure.Forbidden, 403, null), "You do not have permission");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost") });
        var cookie = await app.SignInAsync(client) + "; " + PleasanterCookie;
        const string Request = "{\"siteId\":5,\"parentId\":9}";
        using var preview = JsonDocument.Parse(await (await client.SendAsync(Post("/api/write/test-move/preview", "{\"request\":" + Request + "}", cookie))).Content.ReadAsStringAsync());

        var response = await client.SendAsync(Post(
            "/api/write/test-move/execute", "{\"request\":" + Request + ",\"digest\":\"" + preview.RootElement.GetProperty("digest").GetString() + "\"}", cookie));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("権限が足りない", text, StringComparison.Ordinal);
        Assert.DoesNotContain("You do not have permission", text, StringComparison.Ordinal);
        var entry = Assert.Single(audit.Entries, e => e.Action == "write.executed");
        Assert.False(entry.Succeeded);
        Assert.Equal(403, entry.StatusCode);
    }

    [Fact]
    public async Task 別オリジンからの実行_JSON以外の本文は_断る()
    {
        using var app = new AppFixture(Enabled);
        var (factory, _, write) = Build(app);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost") });
        var cookie = await app.SignInAsync(client) + "; " + PleasanterCookie;
        const string Body = "{\"request\":{\"siteId\":5,\"parentId\":9},\"digest\":\"x\"}";

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Post("/api/write/test-move/execute", Body, cookie, origin: "http://evil.example"))).StatusCode);
        var form = await client.SendAsync(Post("/api/write/test-move/execute", "siteId=5", cookie, mediaType: "application/x-www-form-urlencoded"));
        // JSON だけを受ける経路なので、form の本文は、経路に合わない（404）か、415 で断られる
        Assert.True(form.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnsupportedMediaType, form.StatusCode.ToString());
        Assert.Empty(write.Calls);
    }

    [Fact]
    public void 有効で_認証が無効なら_起動しない()
    {
        using var app = new AppFixture(Enabled, authEnabled: false);
        Assert.ThrowsAny<Exception>(() => app.Factory.CreateClient());
    }
}
