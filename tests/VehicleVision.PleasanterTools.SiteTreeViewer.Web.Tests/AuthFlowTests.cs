using Microsoft.Extensions.Configuration;
using System.Net;
using System.Text;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

[Collection(WebCollection.Name)]
public sealed class AuthFlowTests
{
    private static HttpRequestMessage Get(string url, string? cookie = null, string accept = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url).With("Accept", accept);
        return cookie is null ? request : request.With("Cookie", cookie);
    }

    private static HttpRequestMessage PostJson(string url, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        return cookie is null ? request : request.With("Cookie", cookie);
    }

    [Theory]
    [InlineData("/api/views")]
    [InlineData("/api/tree")]
    [InlineData("/api/users")]
    [InlineData("/api/layers")]
    [InlineData("/api/layers/inheritance")]
    [InlineData("/api/links")]
    [InlineData("/api/export/sites")]
    [InlineData("/js/export-ui.js")]
    [InlineData("/js/snapshot-ui.js")]
    [InlineData("/js/lib/snapshot.mjs")]
    [InlineData("/js/lib/export-inspection.mjs")]
    [InlineData("/api/inspection")]
    [InlineData("/api/layers/inspection")]
    [InlineData("/api/layers/inheritimpact")]
    [InlineData("/api/layers/invalidprincipal")]
    [InlineData("/js/lib/invalid.mjs")]
    [InlineData("/js/app.js")]
    [InlineData("/css/sitetree.css")]
    [InlineData("/vendor/uikit.min.js")]
    [InlineData("/index.html")]
    [InlineData("/does-not-exist")]
    public async Task Unauthenticated_requests_are_refused_for_everything_except_the_login_page(string path)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        var response = await client.SendAsync(Get(path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_browser_navigation_is_sent_to_the_login_page_with_a_return_path()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        var response = await client.SendAsync(Get("/?x=1", accept: "text/html"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login/?next=%2F%3Fx%3D1", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task The_login_page_and_health_probe_are_public()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/login/", accept: "text/html"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/login/login.js"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/healthz"))).StatusCode);
        var methods = await (await client.SendAsync(Get("/auth/methods"))).Content.ReadAsStringAsync();
        Assert.Contains("\"id\":\"pleasanter\"", methods, StringComparison.Ordinal);
        Assert.DoesNotContain("pleasanter.invalid", methods, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("favicon.svg", "image/svg+xml")]
    [InlineData("biikurun-icon-32.png", "image/png")]
    [InlineData("biikurun-icon-180.png", "image/png")]
    public async Task The_login_page_serves_its_product_icons_without_a_session(string fileName, string mediaType)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        using var login = await client.SendAsync(Get("/login/", accept: "text/html"));
        login.EnsureSuccessStatusCode();
        Assert.Contains($"href=\"icons/{fileName}\"", await login.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var image = await client.SendAsync(Get($"/login/icons/{fileName}", accept: mediaType));
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal(mediaType, image.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_tenant_administrator_is_signed_in_and_gets_a_hardened_session_cookie()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        app.Verifier.Result = FakeVerifier.Admin();

        var response = await client.GetAsync("/auth/pleasanter/callback?next=%2F%23tree");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/%23tree", response.Headers.Location!.OriginalString.Replace("#", "%23", StringComparison.Ordinal));
        var cookie = AppFixture.SessionCookie(response)!;
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);

        var pair = cookie.Split(';')[0];
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views", pair))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/index.html", pair, "text/html"))).StatusCode);
        var me = await (await client.SendAsync(Get("/auth/me", pair))).Content.ReadAsStringAsync();
        Assert.Contains("stv-admin", me, StringComparison.Ordinal);
        Assert.Contains("\"via\":\"pleasanter\"", me, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_return_path_outside_the_app_is_ignored()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        app.Verifier.Result = FakeVerifier.Admin();

        var response = await client.GetAsync("/auth/pleasanter/callback?next=https%3A%2F%2Fevil.example%2F");

        Assert.Equal("/", response.Headers.Location!.OriginalString);
        Assert.Null(SessionCookies_SafeNext("//evil.example"));
        Assert.Null(SessionCookies_SafeNext("/\\evil.example"));
        Assert.Null(SessionCookies_SafeNext("/auth/logout"));
        Assert.Equal("/x?y=1", SessionCookies_SafeNext("/x?y=1"));
    }

    private static string? SessionCookies_SafeNext(string value) => Auth.SessionCookies.SafeNext(value);

    [Fact]
    public async Task A_general_user_is_refused_without_a_session()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        app.Verifier.Result = FakeVerifier.Admin(userId: 3, loginId: "stv-user", tenantManager: false);

        var response = await client.GetAsync("/auth/pleasanter/callback");

        Assert.Equal("/login/?error=forbidden", response.Headers.Location!.OriginalString);
        Assert.Null(AppFixture.SessionCookie(response));
    }

    [Fact]
    public async Task Only_a_confirmed_true_tenant_manager_flag_is_accepted()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        // false も、応答に項目が無い（null）も、管理者ではない（安全側）
        foreach (bool? flag in new bool?[] { false, null })
        {
            app.Verifier.Result = FakeVerifier.Admin(tenantManager: flag);
            Assert.Equal("/login/?error=forbidden", (await client.GetAsync("/auth/pleasanter/callback")).Headers.Location!.OriginalString);
        }

        app.Verifier.Result = FakeVerifier.Admin();
        Assert.NotNull(AppFixture.SessionCookie(await client.GetAsync("/auth/pleasanter/callback")));
    }

    [Fact]
    public async Task Other_tenant_administrators_are_refused()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        app.Verifier.Result = FakeVerifier.Admin(tenant: 2);
        Assert.Equal("/login/?error=forbidden", (await client.GetAsync("/auth/pleasanter/callback")).Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_configured_policy_is_checked_even_without_a_legacy_membership_allowlist()
    {
        using var app = new AppFixture(new() { ["PleasanterSso__LoginPolicy__Tenant"] = "Allow" });
        using var client = app.NewClient();
        app.Verifier.Result = FakeVerifier.Admin();
        app.Verifier.Membership = new(PleasanterMembershipStatus.Denied, "login-policy-denied");

        var response = await client.GetAsync("/auth/pleasanter/callback");

        Assert.Equal("/login/?error=forbidden", response.Headers.Location!.OriginalString);
        Assert.Null(AppFixture.SessionCookie(response));
    }

    [Fact]
    public async Task Not_logged_in_to_pleasanter_goes_back_to_the_login_page_and_check_reports_it()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        var callback = await client.GetAsync("/auth/pleasanter/callback");
        Assert.Equal("/login/?error=not-logged-in", callback.Headers.Location!.OriginalString);

        var check = await client.SendAsync(PostJson("/auth/pleasanter/check"));
        Assert.Contains("\"unauthenticated\"", await check.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_verification_is_never_treated_as_success()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        app.Verifier.Result = PleasanterVerification.Error("timeout");
        var upstream = await client.GetAsync("/auth/pleasanter/callback");
        Assert.Equal("/login/?error=unavailable", upstream.Headers.Location!.OriginalString);
        Assert.Null(AppFixture.SessionCookie(upstream));

        // API の利用禁止（403）などは、成功にしない
        app.Verifier.Result = PleasanterVerification.Error("api-unavailable");
        var forbiddenApi = await client.GetAsync("/auth/pleasanter/callback");
        Assert.Equal("/login/?error=unavailable", forbiddenApi.Headers.Location!.OriginalString);
        Assert.Null(AppFixture.SessionCookie(forbiddenApi));
    }

    [Fact]
    public async Task The_allowed_membership_is_checked_at_sign_in_and_at_revalidation_and_refused_on_any_doubt()
    {
        using var app = new AppFixture(new() { ["SITETREEVIEWER_PLEASANTERSSO_ALLOWEDGROUPIDS"] = "9" });
        using var client = app.NewClient();
        app.Verifier.Result = FakeVerifier.Admin();

        app.Verifier.Membership = new(PleasanterMembershipStatus.Denied, "membership-not-allowed");
        Assert.Equal("/login/?error=forbidden", (await client.GetAsync("/auth/pleasanter/callback")).Headers.Location!.OriginalString);

        // 所属を取れなかったときは、成功にしない
        app.Verifier.Membership = new(PleasanterMembershipStatus.Unavailable, "membership-failed");
        var unavailable = await client.GetAsync("/auth/pleasanter/callback");
        Assert.Equal("/login/?error=unavailable", unavailable.Headers.Location!.OriginalString);
        Assert.Null(AppFixture.SessionCookie(unavailable));

        app.Verifier.Membership = new(PleasanterMembershipStatus.Allowed, "ok");
        var cookie = await app.SignInAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);

        // 再検証で所属から外れたら、セッションを終える
        app.Time.Advance(TimeSpan.FromMinutes(6));
        app.Verifier.Membership = new(PleasanterMembershipStatus.Denied, "membership-not-allowed");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);
    }

    [Fact]
    public async Task The_session_expires_and_is_not_extended_by_use()
    {
        using var app = new AppFixture(new() { ["SITETREEVIEWER_AUTH_SESSION_HOURS"] = "2" });
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);
        app.Verifier.Result = FakeVerifier.Admin();

        app.Time.Advance(TimeSpan.FromMinutes(90));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);

        app.Time.Advance(TimeSpan.FromMinutes(40));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);
    }

    [Fact]
    public async Task The_session_ends_when_pleasanter_logs_out_or_the_administrator_flag_is_removed()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);
        var calls = app.Verifier.Calls;

        // 間隔内は問い合わせない
        app.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);
        Assert.Equal(calls, app.Verifier.Calls);

        // 間隔を過ぎたら Pleasanter に確かめ直す。管理者のままなら通る
        app.Time.Advance(TimeSpan.FromMinutes(4));
        app.Verifier.Result = FakeVerifier.Admin();
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);

        // 管理者の印が外れた
        app.Time.Advance(TimeSpan.FromMinutes(6));
        app.Verifier.Result = FakeVerifier.Admin(tenantManager: null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);
    }

    [Theory]
    [InlineData("logout")]
    [InlineData("other-user")]
    [InlineData("upstream-error")]
    public async Task Revalidation_rejects_a_changed_pleasanter_session(string change)
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);
        app.Time.Advance(TimeSpan.FromMinutes(6));
        app.Verifier.Result = change switch
        {
            "logout" => PleasanterVerification.Unauthenticated("not-logged-in"),
            "other-user" => FakeVerifier.Admin(userId: 1, loginId: "Administrator"),
            _ => PleasanterVerification.Error("unreachable"),
        };

        var response = await client.SendAsync(Get("/api/views", cookie));

        Assert.Equal(change == "upstream-error" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);
    }

    [Fact]
    public async Task Logout_ends_the_server_side_session_and_cross_site_requests_are_refused()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var cookie = await app.SignInAsync(client);

        var crossSite = await client.SendAsync(PostJson("/auth/logout", cookie).With("Sec-Fetch-Site", "cross-site"));
        Assert.Equal(HttpStatusCode.Forbidden, crossSite.StatusCode);
        var badOrigin = await client.SendAsync(PostJson("/auth/logout", cookie).With("Origin", "http://evil.example"));
        Assert.Equal(HttpStatusCode.Forbidden, badOrigin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);

        var ok = await client.SendAsync(PostJson("/auth/logout", cookie).With("Origin", "http://localhost").With("Sec-Fetch-Site", "same-origin"));
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/api/views", cookie))).StatusCode);
    }

    [Fact]
    public async Task The_check_endpoint_is_refused_from_another_site()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        app.Verifier.Result = FakeVerifier.Admin();

        var response = await client.SendAsync(PostJson("/auth/pleasanter/check").With("Sec-Fetch-Site", "cross-site"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, app.Verifier.Calls);
    }

    [Fact]
    public async Task Sign_in_attempts_are_rate_limited_per_client()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        HttpStatusCode last = default;
        for (var i = 0; i < 21; i++)
        {
            last = (await client.GetAsync("/auth/pleasanter/callback")).StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Fact]
    public async Task The_apps_own_cookie_is_never_forwarded_to_pleasanter()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();
        var own = await app.SignInAsync(client);
        app.Time.Advance(TimeSpan.FromMinutes(6));
        app.Verifier.Result = FakeVerifier.Admin();

        await client.SendAsync(Get("/api/views", own + "; .AspNetCore.Cookies=abc; .AspNetCore.CookiesC1=def; Pleasanter_SessionGuid=ghi; other=1"));

        // 認証クッキーと分割だけ。本アプリのクッキー・Pleasanter_SessionGuid・ほかは転送しない
        Assert.Equal(".AspNetCore.Cookies=abc; .AspNetCore.CookiesC1=def", app.Verifier.LastCookieHeader);
    }

    [Fact]
    public async Task Without_authentication_on_localhost_the_app_works_as_before()
    {
        using var app = new AppFixture(authEnabled: false);
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/views"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/index.html", accept: "text/html"))).StatusCode);
        Assert.Contains("\"enabled\":false", await (await client.SendAsync(Get("/auth/me"))).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await app.NewClient("evil.example").SendAsync(Get("/api/views"))).StatusCode);
    }

    [Fact]
    public async Task A_public_host_must_be_in_the_allow_list_and_the_sub_path_is_enforced()
    {
        using var app = new AppFixture(new()
        {
            ["SITETREEVIEWER_ALLOWED_HOSTS"] = "tools.example.test",
            ["SITETREEVIEWER_PUBLIC_BASEURL"] = "https://tools.example.test/sitetree",
            ["SITETREEVIEWER_PATH_BASE"] = "/sitetree",
            ["SITETREEVIEWER_FORWARDED_PROXY_NETWORKS"] = "127.0.0.0/8,::1/128",
        });

        using var wrongHost = app.NewClient("evil.example");
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await wrongHost.SendAsync(Get("/sitetree/api/views"))).StatusCode);

        using var client = app.NewClient("tools.example.test");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Get("/sitetree/api/views"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Get("/api/views"))).StatusCode);

        var root = await client.SendAsync(Get("/sitetree", accept: "text/html"));
        Assert.Equal("/sitetree/", root.Headers.Location!.OriginalString);
        var page = await client.SendAsync(Get("/sitetree/", accept: "text/html"));
        Assert.Equal("/sitetree/login/?next=%2F", page.Headers.Location!.OriginalString);

        app.Verifier.Result = FakeVerifier.Admin();
        var signedIn = await client.GetAsync("/sitetree/auth/pleasanter/callback");
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal("/sitetree/", signedIn.Headers.Location!.OriginalString);
        var cookie = AppFixture.SessionCookie(signedIn)!;
        Assert.Contains("path=/sitetree", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);

        var start = await client.GetAsync("/sitetree/auth/pleasanter/start?next=%2F");
        Assert.StartsWith("/users/login?ReturnUrl=%2Fsitetree%2Fauth%2Fpleasanter%2Fcallback", start.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public void Cookie_names_of_the_app_are_excluded_from_forwarding()
    {
        // 転送する Cookie の選別は SessionLink が行う（認証 Cookie と分割だけ。本アプリの Cookie と Pleasanter_SessionGuid は送らない）
        using var verifier = new Auth.SessionLinkIdentityVerifier(AuthSettingsFor().Pleasanter);
        Assert.Null(verifier.GetForwardingCookie(["sitetreeviewer_session=s"]));
        Assert.Null(verifier.GetForwardingCookie(["Pleasanter_SessionGuid=g"]));
        Assert.Null(verifier.GetForwardingCookie(["unrelated=1"]));
        Assert.Equal(".AspNetCore.Cookies=a", verifier.GetForwardingCookie(["sitetreeviewer_session=s; .AspNetCore.Cookies=a; unrelated=1"]));
    }

    private static Auth.AuthSettings AuthSettingsFor()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SITETREEVIEWER_AUTH_ENABLED"] = "true",
                ["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = "true",
                ["SITETREEVIEWER_PLEASANTERSSO_INTERNALBASEURL"] = "http://p/",
                ["SITETREEVIEWER_PLEASANTERSSO_LOGINURL"] = "/users/login",
            }).Build();
        return Auth.AuthSettings.FromConfiguration(configuration);
    }

}
