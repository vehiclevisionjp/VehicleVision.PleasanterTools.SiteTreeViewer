using System.Net;
using System.Text.Json;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>組織・グループのビュー（Issue #96）。認証の関門・テナントの範囲・ビューの一覧への登録。</summary>
[Collection(WebCollection.Name)]
public sealed class OrgEndpointTests
{
    private static HttpRequestMessage Get(string url, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url).With("Accept", "application/json");
        return cookie is null ? request : request.With("Cookie", cookie);
    }

    [Theory]
    [InlineData("/api/org/depts")]
    [InlineData("/api/org/dept-users?id=0")]
    [InlineData("/api/org/groups")]
    [InlineData("/api/org/group?id=1")]
    [InlineData("/api/org/detail?type=user&id=1")]
    [InlineData("/js/lib/org.mjs")]
    [InlineData("/js/org-ui.js")]
    public async Task The_endpoints_and_scripts_need_a_session(string path)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get(path))).StatusCode);
    }

    [Fact]
    public async Task The_view_is_listed_and_its_scripts_are_served()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var list = await client.SendAsync(Get("/api/views", cookie));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Contains("org", json.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()));

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/js/lib/org.mjs", cookie))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/js/org-ui.js", cookie))).StatusCode);
    }

    [Theory]
    [InlineData("/api/org/depts?tenantId=2")]
    [InlineData("/api/org/groups?tenantId=2")]
    [InlineData("/api/org/detail?type=user&id=1&tenantId=2")]
    public async Task Pleasanter_login_cannot_read_another_tenant(string path)
    {
        using var app = new AppFixture(new Dictionary<string, string> { ["SITETREEVIEWER_PLEASANTER_TENANT_IDS"] = "1,2" });
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var response = await client.SendAsync(Get(path, cookie));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Failed to read", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
