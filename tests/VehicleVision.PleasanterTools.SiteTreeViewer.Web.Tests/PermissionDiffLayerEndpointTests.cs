using System.Net;
using System.Text.Json;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>権限の差分のレイヤー（Issue #50）。認証の関門・テナントの範囲・引数の検査・レイヤーの一覧への登録。</summary>
[Collection(WebCollection.Name)]
public sealed class PermissionDiffLayerEndpointTests
{
    private static HttpRequestMessage Get(string url, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url).With("Accept", "application/json");
        return cookie is null ? request : request.With("Cookie", cookie);
    }

    [Theory]
    [InlineData("/api/layers/permissiondiff")]
    [InlineData("/js/lib/permission-diff-layer.mjs")]
    [InlineData("/js/lib/layer-params.mjs")]
    public async Task The_layer_and_its_scripts_need_a_session(string path)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get(path))).StatusCode);
    }

    [Fact]
    public async Task The_layer_is_listed_with_an_optional_site_parameter()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var list = await client.SendAsync(Get("/api/layers", cookie));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        var layer = json.RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetString() == "permissiondiff");
        var parameter = layer.GetProperty("parameters").EnumerateArray().Single();
        Assert.Equal("site", parameter.GetProperty("kind").GetString());
        Assert.False(parameter.GetProperty("required").GetBoolean());
        // 既存の利用者のアクセスは、必須のまま
        var access = json.RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetString() == "access");
        Assert.True(access.GetProperty("parameters").EnumerateArray().Single().GetProperty("required").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/js/lib/permission-diff-layer.mjs", cookie))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/js/lib/layer-params.mjs", cookie))).StatusCode);
    }

    [Fact]
    public async Task An_invalid_site_id_is_a_bad_request_without_reading_the_database()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var response = await client.SendAsync(Get("/api/layers/permissiondiff?against=abc", cookie));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("Failed to read", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pleasanter_login_cannot_read_another_tenant_through_the_layer()
    {
        using var app = new AppFixture(new Dictionary<string, string> { ["SITETREEVIEWER_PLEASANTER_TENANT_IDS"] = "1,2" });
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var response = await client.SendAsync(Get("/api/layers/permissiondiff?tenantId=2", cookie));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
