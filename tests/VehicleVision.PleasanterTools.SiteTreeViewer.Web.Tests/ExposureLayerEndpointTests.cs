using System.Net;
using System.Text.Json;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>公開・全ユーザーのレイヤー（Issue #48）。認証の関門・テナントの範囲・レイヤーの一覧への登録。</summary>
[Collection(WebCollection.Name)]
public sealed class ExposureLayerEndpointTests
{
    private static HttpRequestMessage Get(string url, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url).With("Accept", "application/json");
        return cookie is null ? request : request.With("Cookie", cookie);
    }

    [Theory]
    [InlineData("/api/layers/exposure")]
    [InlineData("/js/lib/exposure.mjs")]
    public async Task The_layer_and_its_script_need_a_session(string path)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get(path))).StatusCode);
    }

    [Fact]
    public async Task The_layer_is_listed_after_the_standard_ones_and_its_script_is_served()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var list = await client.SendAsync(Get("/api/layers", cookie));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        var ids = json.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.Contains("exposure", ids);
        Assert.True(ids.IndexOf("exposure") > ids.IndexOf("inspection"));

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/js/lib/exposure.mjs", cookie))).StatusCode);
    }

    [Fact]
    public async Task Pleasanter_login_cannot_read_another_tenant_through_the_layer()
    {
        using var app = new AppFixture(new Dictionary<string, string> { ["SITETREEVIEWER_PLEASANTER_TENANT_IDS"] = "1,2" });
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var response = await client.SendAsync(Get("/api/layers/exposure?tenantId=2", cookie));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Failed to read", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
