using System.Net;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>複数テナントの切り替え（Issue #9）。見てよいテナントの外は、DB を読む前に断る。</summary>
[Collection(WebCollection.Name)]
public sealed class TenantScopeTests
{
    private static HttpRequestMessage Get(string url, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url).With("Accept", "application/json");
        return cookie is null ? request : request.With("Cookie", cookie);
    }

    [Theory]
    [InlineData("/api/tenants")]
    [InlineData("/api/links")]
    [InlineData("/api/access/principals")]
    [InlineData("/api/access/scope")]
    [InlineData("/api/access/reverse?type=user&id=1")]
    [InlineData("/js/access-ui.js")]
    [InlineData("/js/lib/access.mjs")]
    public async Task The_new_api_and_files_need_a_session(string path)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get(path))).StatusCode);
    }

    [Theory]
    [InlineData("/api/tree?tenantId=2")]
    [InlineData("/api/users?tenantId=2")]
    [InlineData("/api/layers/access?tenantId=2&userId=1")]
    [InlineData("/api/layers/inspection?tenantId=2")]
    [InlineData("/api/layers/inheritimpact?tenantId=2")]
    [InlineData("/api/layers/invalidprincipal?tenantId=2")]
    [InlineData("/api/layers/recordperm?tenantId=2")]
    [InlineData("/api/inspection?tenantId=2")]
    [InlineData("/api/links?tenantId=2")]
    [InlineData("/api/export/sites?tenantId=2")]
    [InlineData("/api/access/principals?tenantId=2")]
    [InlineData("/api/access/reverse?tenantId=2&type=user&id=1")]
    [InlineData("/api/tenants?tenantId=2")]
    public async Task Pleasanter_login_sees_only_the_configured_tenant_even_if_several_are_listed(string path)
    {
        using var app = new AppFixture(new Dictionary<string, string> { ["SITETREEVIEWER_PLEASANTER_TENANT_IDS"] = "1,2" });
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var response = await client.SendAsync(Get(path, cookie));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Failed to read", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tenant_id_that_is_not_a_number_is_a_bad_request()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Get("/api/views?tenantId=abc", cookie))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views?tenantId=1", cookie))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/access/scope?tenantId=1", cookie))).StatusCode);
    }
}
