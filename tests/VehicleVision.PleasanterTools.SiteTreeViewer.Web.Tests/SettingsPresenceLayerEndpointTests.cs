using System.Net;
using System.Text.Json;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>設定の有無のレイヤー（Issue #57）。認証の関門・テナントの範囲・レイヤーの一覧への登録。</summary>
[Collection(WebCollection.Name)]
public sealed class SettingsPresenceLayerEndpointTests
{
    private static HttpRequestMessage Get(string url, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url).With("Accept", "application/json");
        return cookie is null ? request : request.With("Cookie", cookie);
    }

    [Theory]
    [InlineData("/api/layers/settings")]
    [InlineData("/js/lib/settingspresence.mjs")]
    public async Task The_layer_and_its_script_need_a_session(string path)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get(path))).StatusCode);
    }

    [Fact]
    public async Task The_layer_is_listed_and_its_script_is_served()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var list = await client.SendAsync(Get("/api/layers", cookie));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Contains("settings", json.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()));

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/js/lib/settingspresence.mjs", cookie))).StatusCode);
    }

    [Fact]
    public async Task Pleasanter_login_cannot_read_another_tenant_through_the_layer()
    {
        using var app = new AppFixture(new Dictionary<string, string> { ["SITETREEVIEWER_PLEASANTER_TENANT_IDS"] = "1,2" });
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var response = await client.SendAsync(Get("/api/layers/settings?tenantId=2", cookie));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Failed to read", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
