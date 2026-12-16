using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>サイトの移動（Issue #34）が、書き込みの共通の経路に載る。無効なら載らない（経路ごと 404）。</summary>
[Collection(WebCollection.Name)]
public sealed class MoveSiteEndpointTests
{
    private const string PleasanterCookie = ".AspNetCore.Cookies=pleasanter-cookie-value";

    private static readonly Dictionary<string, string> Enabled = new()
    {
        ["SITETREEVIEWER_WRITE_ENABLED"] = "true",
        ["SITETREEVIEWER_WRITE_PLEASANTER_BASEURL"] = "http://localhost:1",
    };

    private static HttpRequestMessage Request(HttpMethod method, string url, string cookie, string? json = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        return request;
    }

    [Fact]
    public async Task 有効なら_状態に_移動の操作が載り_不正な要求は_400で文言を返す()
    {
        using var app = new AppFixture(Enabled);
        using var client = app.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost") });
        var cookie = await app.SignInAsync(client) + "; " + PleasanterCookie;

        using var status = JsonDocument.Parse(await (await client.SendAsync(Request(HttpMethod.Get, "/api/write/status", cookie))).Content.ReadAsStringAsync());
        Assert.Contains(status.RootElement.GetProperty("operations").EnumerateArray(), o => o.GetProperty("key").GetString() == "move-site");

        var bad = await client.SendAsync(Request(HttpMethod.Post, "/api/write/move-site/preview", cookie, "{\"request\":{\"siteId\":\"x\"}}"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("移動するサイト", await bad.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 無効なら_移動の経路は開かない()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);
        var response = await client.SendAsync(Request(HttpMethod.Post, "/api/write/move-site/preview", cookie, "{\"request\":{\"siteId\":1,\"parentId\":0}}"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
