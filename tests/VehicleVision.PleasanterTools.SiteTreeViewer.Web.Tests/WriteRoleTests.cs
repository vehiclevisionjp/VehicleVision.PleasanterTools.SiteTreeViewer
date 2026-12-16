using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.DotNetClient.Models;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>
/// 書き込みの経路（<c>/api/write/*</c>）は、管理者の役割（Administrator）だけに許す（Issue #42）。
/// SAML の自動登録で作られる閲覧者（Viewer）は、ログインできても、書き込みの経路はすべて 403 になる。
/// </summary>
[Collection(WebCollection.Name)]
public sealed class WriteRoleTests : IDisposable
{
    private readonly SamlIdp _idp = new();

    public void Dispose() => _idp.Dispose();

    private sealed class CountingClient : IPleasanterWriteClient
    {
        public int Calls { get; private set; }

        public Task<WriteResult> MoveSiteAsync(WriteCredential credential, long siteId, long parentId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(WriteResult.Success);
        }

        public Task<WriteResult> UpdateSiteAsync(WriteCredential credential, long siteId, SiteApiModel patch, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(WriteResult.Success);
        }

        public Task<WriteResult> CheckAsync(WriteCredential credential, CancellationToken cancellationToken) => Task.FromResult(WriteResult.Success);
    }

    private sealed class FixedKeys : IOperatorKeyReader
    {
        public Task<OperatorApiKey?> FindApiKeyAsync(string loginId, CancellationToken cancellationToken) =>
            Task.FromResult<OperatorApiKey?>(new OperatorApiKey("KEY-NOT-USED"));
    }

    private Dictionary<string, string> Settings() => new()
    {
        ["SITETREEVIEWER_PUBLIC_BASEURL"] = "http://localhost",
        ["SITETREEVIEWER_SAML_ENABLED"] = "true",
        ["SITETREEVIEWER_SAML_ENTITYID"] = SamlIdp.SpEntityId,
        ["SITETREEVIEWER_SAML_IDPENTITYID"] = SamlIdp.EntityId,
        ["SITETREEVIEWER_SAML_SINGLESIGNONURL"] = SamlIdp.SingleSignOnUrl,
        ["SITETREEVIEWER_SAML_SINGLELOGOUTURL"] = SamlIdp.SingleLogoutUrl,
        ["SITETREEVIEWER_SAML_IDPCERTIFICATE"] = _idp.CertificatePem,
        ["SITETREEVIEWER_SAML_UNKNOWNUSER"] = "Register",
        ["SITETREEVIEWER_SAML_ALLOWEDCLAIM"] = "groups",
        ["SITETREEVIEWER_SAML_ALLOWEDVALUES"] = "viewers",
        ["SITETREEVIEWER_SAML_REGISTERROLE"] = "Viewer",
        ["SITETREEVIEWER_WRITE_ENABLED"] = "true",
        ["SITETREEVIEWER_WRITE_OPERATOR_LOGINID"] = "stv-operator",
        ["SITETREEVIEWER_WRITE_PLEASANTER_BASEURL"] = "http://localhost:1",
    };

    private static HttpClient NewClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost") });

    private async Task<string> SamlSignInAsync(HttpClient client, string nameId)
    {
        var start = await client.GetAsync("/auth/saml/start");
        var relay = start.Headers.GetValues("Set-Cookie").First(v => v.StartsWith("sitetreeviewer_saml=", StringComparison.Ordinal)).Split(';')[0];
        var id = SamlIdp.RequestIdOf(start.Headers.Location!.OriginalString);
        var form = new Dictionary<string, string> { ["SAMLResponse"] = _idp.Response(id, nameId, extraClaims: [new Claim("groups", "viewers")]) };
        var acs = new HttpRequestMessage(HttpMethod.Post, "/auth/saml/acs") { Content = new FormUrlEncodedContent(form) }.With("Cookie", relay);
        var response = await client.SendAsync(acs);
        Assert.Equal("/", response.Headers.Location!.OriginalString);
        return AppFixture.SessionCookie(response)?.Split(';')[0] ?? throw new InvalidOperationException("no session cookie");
    }

    private static HttpRequestMessage Json(HttpMethod method, string url, string cookie, string? body = null)
    {
        var request = new HttpRequestMessage(method, url).With("Cookie", cookie).With("Accept", "application/json");
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return request;
    }

    [Fact]
    public async Task 閲覧者は_書き込みのどの経路も403_管理者は同じ経路で403にならない()
    {
        using var app = new AppFixture(Settings());
        var write = new CountingClient();
        var factory = app.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IPleasanterWriteClient>(write);
            services.AddScoped<IOperatorKeyReader>(_ => new FixedKeys());
        }));
        using var client = NewClient(factory);
        var admin = await app.SignInAsync(client);
        var viewer = await SamlSignInAsync(client, "newbie");

        // 閲覧者のセッションは有効（読み取りの API は使える）。書き込みだけが断られる
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Json(HttpMethod.Get, "/auth/me", viewer))).StatusCode);

        const string Body = "{\"request\":{\"siteId\":5,\"parentId\":0},\"digest\":\"x\"}";
        var routes = new (HttpMethod Method, string Url, string? Body)[]
        {
            (HttpMethod.Get, "/api/write/status", null),
            (HttpMethod.Get, "/api/write/site-permissions/current?siteId=1", null),
            (HttpMethod.Get, "/api/write/inherit-permission/current?siteId=1", null),
            (HttpMethod.Post, "/api/write/move-site/preview", Body),
            (HttpMethod.Post, "/api/write/move-site/execute", Body),
            (HttpMethod.Post, "/api/write/site-permissions/preview", Body),
            (HttpMethod.Post, "/api/write/site-permissions/execute", Body),
            (HttpMethod.Post, "/api/write/inherit-permission/preview", Body),
            (HttpMethod.Post, "/api/write/inherit-permission/execute", Body),
        };
        foreach (var route in routes)
        {
            var denied = await client.SendAsync(Json(route.Method, route.Url, viewer, route.Body));
            Assert.True(denied.StatusCode == HttpStatusCode.Forbidden, $"{route.Method} {route.Url} -> {denied.StatusCode}");
            Assert.Contains("管理者の役割", await denied.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            // 管理者は、同じ経路で 403 にならない（資格情報や DB の都合で別の応答になるのは、ここでは問わない）
            var allowed = await client.SendAsync(Json(route.Method, route.Url, admin, route.Body));
            Assert.NotEqual(HttpStatusCode.Forbidden, allowed.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        Assert.Equal(0, write.Calls);
    }

    [Fact]
    public async Task 閲覧者の断りは_PleasanterのCookieの有無にかかわらず_書き込みを実行しない()
    {
        using var app = new AppFixture(Settings());
        var write = new CountingClient();
        var factory = app.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<IPleasanterWriteClient>(write)));
        using var client = NewClient(factory);
        _ = await app.SignInAsync(client);
        var viewer = await SamlSignInAsync(client, "newbie") + "; .AspNetCore.Cookies=pleasanter-cookie-value";

        var response = await client.SendAsync(Json(HttpMethod.Post, "/api/write/move-site/execute", viewer, "{\"request\":{\"siteId\":5,\"parentId\":0},\"digest\":\"x\"}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, write.Calls);
        Assert.DoesNotMatch(new Regex("pleasanter-cookie-value"), await response.Content.ReadAsStringAsync());
    }
}
