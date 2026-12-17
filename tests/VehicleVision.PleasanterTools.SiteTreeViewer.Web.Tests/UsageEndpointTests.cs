using System.Net;
using System.Text.Json;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>利用者の使用状況（Issue #94）。認証の関門・テナントの範囲・認証が無効なときは出さない。</summary>
[Collection(WebCollection.Name)]
public sealed class UsageEndpointTests
{
    private static HttpRequestMessage Get(string url, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url).With("Accept", "application/json");
        return cookie is null ? request : request.With("Cookie", cookie);
    }

    private static async Task<string?[]> ViewIdsAsync(HttpClient client, string? cookie)
    {
        var response = await client.SendAsync(Get("/api/views", cookie));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToArray();
    }

    [Fact]
    public async Task The_endpoint_needs_a_session()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/usage/users"))).StatusCode);
    }

    [Fact]
    public async Task The_view_is_listed_when_auth_is_enabled()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        Assert.Contains("usage", await ViewIdsAsync(client, cookie));
    }

    [Fact]
    public async Task The_view_and_the_endpoint_are_absent_when_auth_is_disabled()
    {
        using var app = new AppFixture(authEnabled: false);
        using var client = app.NewClient();

        Assert.DoesNotContain("usage", await ViewIdsAsync(client, null));
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Get("/api/usage/users"))).StatusCode);
    }

    [Theory]
    [InlineData("recent=0")]
    [InlineData("long=3651")]
    [InlineData("recent=abc")]
    public async Task Out_of_range_days_are_rejected(string query)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Get("/api/usage/users?" + query, cookie))).StatusCode);
    }

    [Fact]
    public async Task Pleasanter_login_cannot_read_another_tenant()
    {
        using var app = new AppFixture(new Dictionary<string, string> { ["SITETREEVIEWER_PLEASANTER_TENANT_IDS"] = "1,2" });
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var response = await client.SendAsync(Get("/api/usage/users?tenantId=2", cookie));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
