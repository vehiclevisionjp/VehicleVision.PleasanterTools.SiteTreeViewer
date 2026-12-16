using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>権限の承継の切断・復活（Issue #35）の経路。無効なら開かず、有効でもログインが要る。</summary>
[Collection(WebCollection.Name)]
public sealed class InheritPermissionEndpointsTests
{
    private static HttpRequestMessage Get(string url, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        return request;
    }

    [Fact]
    public async Task 無効のあいだは_承継の現状の経路も開かない()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Get("/api/write/inherit-permission/current?siteId=1", cookie))).StatusCode);
        Assert.Null(app.Factory.Services.GetService<WriteOperationRegistry>());
    }

    [Fact]
    public async Task 有効なら_操作は登録簿に載り_ログインしていなければ401()
    {
        using var app = new AppFixture(new Dictionary<string, string>
        {
            ["SITETREEVIEWER_WRITE_ENABLED"] = "true",
            ["SITETREEVIEWER_WRITE_PLEASANTER_BASEURL"] = "http://localhost:1",
        });
        Assert.Contains(app.Factory.Services.GetRequiredService<WriteOperationRegistry>().All, o => o is InheritPermissionOperation { Key: "inherit-permission" });
        using var client = app.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/write/inherit-permission/current?siteId=1", "a=b"))).StatusCode);
    }
}
