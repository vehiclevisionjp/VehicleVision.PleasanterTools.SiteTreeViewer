using System.Net;
using System.Text;
using System.Text.Json;
using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>方式 3（SAML）。署名つきの応答は、テスト用の IdP（<see cref="SamlIdp"/>）が作る。</summary>
[Collection(WebCollection.Name)]
public sealed class SamlTests : IDisposable
{
    private readonly SamlIdp _idp = new();

    public void Dispose() => _idp.Dispose();

    private Dictionary<string, string> Settings(Dictionary<string, string>? extra = null)
    {
        var values = new Dictionary<string, string>
        {
            ["SITETREEVIEWER_PUBLIC_BASEURL"] = "http://localhost",
            ["SITETREEVIEWER_SAML_ENABLED"] = "true",
            ["SITETREEVIEWER_SAML_ENTITYID"] = SamlIdp.SpEntityId,
            ["SITETREEVIEWER_SAML_IDPENTITYID"] = SamlIdp.EntityId,
            ["SITETREEVIEWER_SAML_SINGLESIGNONURL"] = SamlIdp.SingleSignOnUrl,
            ["SITETREEVIEWER_SAML_SINGLELOGOUTURL"] = SamlIdp.SingleLogoutUrl,
            ["SITETREEVIEWER_SAML_IDPCERTIFICATE"] = _idp.CertificatePem,
        };
        foreach (var pair in extra ?? [])
        {
            values[pair.Key] = pair.Value;
        }

        return values;
    }

    /// <summary>管理者を 1 人（Pleasanter のログインで）作っておく。SAML だけでは最初の管理者を作れないため。</summary>
    private static async Task SeedAdminAsync(AppFixture app, HttpClient client) => _ = await app.SignInAsync(client);

    private static async Task<(string RequestId, string? RelayCookie, HttpResponseMessage Response)> StartAsync(HttpClient client, string? next = null)
    {
        var response = await client.GetAsync("/auth/saml/start" + (next is null ? string.Empty : "?next=" + Uri.EscapeDataString(next)));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var relay = response.Headers.GetValues("Set-Cookie").FirstOrDefault(v => v.StartsWith("sitetreeviewer_saml=", StringComparison.Ordinal));
        return (SamlIdp.RequestIdOf(response.Headers.Location!.OriginalString), relay?.Split(';')[0], response);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string field, string value, string? cookie, string? relayState = null)
    {
        var form = new Dictionary<string, string> { [field] = value };
        if (relayState is not null)
        {
            form["RelayState"] = relayState;
        }

        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(form) };
        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PostAcsAsync(HttpClient client, string? cookie, string samlResponse, string? relayState = null) =>
        PostAsync(client, "/auth/saml/acs", "SAMLResponse", samlResponse, cookie, relayState);

    private static string? Session(HttpResponseMessage response) => AppFixture.SessionCookie(response)?.Split(';')[0];

    private static string Location(HttpResponseMessage response) => response.Headers.Location!.OriginalString;

    /// <summary>ログインして、セッション cookie を返す。</summary>
    private async Task<string> SamlSignInAsync(HttpClient client, string nameId, string? sessionIndex = "session-1")
    {
        var (id, relay, _) = await StartAsync(client);
        var response = await PostAcsAsync(client, relay, _idp.Response(id, nameId, sessionIndex));
        Assert.Equal("/", Location(response));
        return Session(response) ?? throw new InvalidOperationException("no session cookie");
    }

    private static async Task<HttpStatusCode> ApiStatusAsync(HttpClient client, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/auth/me").With("Accept", "application/json").With("Cookie", cookie);
        var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task Saml_is_hidden_when_disabled()
    {
        using var app = new AppFixture();
        using var client = app.NewClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/auth/saml/start")).StatusCode);
        var methods = await client.GetStringAsync("/auth/methods");
        Assert.DoesNotContain("saml", methods, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Enabled_saml_shows_a_button_and_publishes_the_metadata()
    {
        using var app = new AppFixture(Settings(new() { ["SITETREEVIEWER_SAML_BUTTONLABEL"] = "社内 IdP" }));
        using var client = app.NewClient();

        var methods = await client.GetStringAsync("/auth/methods");
        Assert.Contains("\"id\":\"saml\"", methods, StringComparison.Ordinal);
        Assert.Contains("社内 IdP", methods, StringComparison.Ordinal);
        Assert.Contains("auth/saml/start", methods, StringComparison.Ordinal);

        var metadata = await client.GetAsync("/auth/saml/metadata");
        Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
        var xml = await metadata.Content.ReadAsStringAsync();
        Assert.Contains(SamlIdp.SpEntityId, xml, StringComparison.Ordinal);
        Assert.Contains(SamlIdp.AcsUrl.ToString(), xml, StringComparison.Ordinal);
        Assert.Contains(SamlIdp.SloUrl.ToString(), xml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_login_start_hands_a_request_to_the_idp_and_keeps_a_scoped_correlation_cookie()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();

        var (id, relay, response) = await StartAsync(client, "/views");

        Assert.StartsWith(SamlIdp.SingleSignOnUrl, Location(response), StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(id));
        var header = response.Headers.GetValues("Set-Cookie").First(v => v.StartsWith("sitetreeviewer_saml=", StringComparison.Ordinal));
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/auth/saml", header, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(relay);
    }

    [Fact]
    public async Task A_registered_administrator_signs_in_and_gets_the_same_session_cookie_as_other_methods()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);

        var (id, relay, _) = await StartAsync(client, "/views");
        var response = await PostAcsAsync(client, relay, _idp.Response(id, "stv-admin"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/views", Location(response));
        var cookie = Session(response);
        Assert.NotNull(cookie);
        var header = AppFixture.SessionCookie(response)!;
        Assert.Contains("samesite=strict", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);

        var me = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/auth/me").With("Accept", "application/json").With("Cookie", cookie!));
        var json = JsonDocument.Parse(await me.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("stv-admin", json.GetProperty("loginId").GetString());
        Assert.Equal("saml", json.GetProperty("via").GetString());

        var keys = await app.Factory.Services.GetRequiredService<IAdminSessionStore>().GetSamlKeysAsync(cookie!.Split('=')[1]);
        Assert.Equal(new SamlSessionKeys("stv-admin", "session-1"), keys);
    }

    [Fact]
    public async Task The_login_id_can_come_from_an_attribute()
    {
        using var app = new AppFixture(Settings(new()
        {
            ["SITETREEVIEWER_SAML_LOGINIDSOURCE"] = "Claim",
            ["SITETREEVIEWER_SAML_LOGINIDCLAIM"] = "uid",
        }));
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);

        var (id, relay, _) = await StartAsync(client);
        var response = await PostAcsAsync(client, relay, _idp.Response(id, "opaque-name-id", extraClaims: [new Claim("uid", "stv-admin")]));

        Assert.Equal("/", Location(response));
        Assert.NotNull(Session(response));
    }

    [Fact]
    public async Task Return_paths_outside_the_app_are_ignored()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);

        // 開始の next が外のサイト
        var (id, relay, _) = await StartAsync(client, "https://evil.test/");
        var response = await PostAcsAsync(client, relay, _idp.Response(id, "stv-admin"));
        Assert.Equal("/", Location(response));

        // IdP が返す RelayState は使わない
        var (id2, relay2, _) = await StartAsync(client);
        var response2 = await PostAcsAsync(client, relay2, _idp.Response(id2, "stv-admin"), relayState: "https://evil.test/");
        Assert.Equal("/", Location(response2));

        // 相関 cookie の戻り先を書き換えても、本アプリの中のパスだけ
        var (id3, _, _) = await StartAsync(client);
        var response3 = await PostAcsAsync(client, $"sitetreeviewer_saml=in|{Uri.EscapeDataString(id3)}|{Uri.EscapeDataString("//evil.test/")}", _idp.Response(id3, "stv-admin"));
        Assert.Equal("/", Location(response3));
    }

    public static TheoryData<string> Defects =>
        ["signature", "audience", "issuer", "destination", "in-response-to", "expired", "idp-error", "no-relay", "wrong-relay"];

    [Theory]
    [MemberData(nameof(Defects))]
    public async Task A_response_with_any_defect_is_refused(string defect)
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);
        using var other = new SamlIdp();

        var (id, relay, _) = await StartAsync(client);
        var xml = defect switch
        {
            "signature" => _idp.Response(id, "stv-admin", signWith: other.Certificate),
            "audience" => _idp.Response(id, "stv-admin", audience: "https://other.test/sp"),
            "issuer" => _idp.Response(id, "stv-admin", issuer: "https://evil-idp.test/"),
            "destination" => _idp.Response(id, "stv-admin", destination: new Uri("http://localhost/other")),
            "in-response-to" => _idp.Response("_someone-else", "stv-admin"),
            "expired" => _idp.Response(id, "stv-admin", lifetimeMinutes: -30),
            "idp-error" => _idp.Response(id, "stv-admin", success: false),
            _ => _idp.Response(id, "stv-admin"),
        };
        var cookie = defect switch
        {
            "no-relay" => null,
            "wrong-relay" => "sitetreeviewer_saml=out|" + Uri.EscapeDataString(id) + "|",
            _ => relay,
        };

        var response = await PostAcsAsync(client, cookie, xml);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login/?error=saml-invalid", Location(response));
        Assert.Null(Session(response));
    }

    [Fact]
    public async Task A_tampered_response_is_refused()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);

        var (id, relay, _) = await StartAsync(client);
        var xml = Encoding.UTF8.GetString(Convert.FromBase64String(_idp.Response(id, "stv-admin"))).Replace(">stv-admin<", ">someone-else<", StringComparison.Ordinal);
        var response = await PostAcsAsync(client, relay, Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)));

        Assert.Equal("/login/?error=saml-invalid", Location(response));
        Assert.Null(Session(response));
    }

    [Fact]
    public async Task An_unsigned_response_is_refused()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);

        var (id, relay, _) = await StartAsync(client);
        var xml = System.Text.RegularExpressions.Regex.Replace(
            Encoding.UTF8.GetString(Convert.FromBase64String(_idp.Response(id, "stv-admin"))),
            "<(\\w+:)?Signature[\\s\\S]*?</(\\w+:)?Signature>", string.Empty);
        var response = await PostAcsAsync(client, relay, Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)));

        Assert.Equal("/login/?error=saml-invalid", Location(response));
        Assert.Null(Session(response));
    }

    [Fact]
    public async Task A_response_cannot_be_used_twice()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);

        var (id, relay, _) = await StartAsync(client);
        var xml = _idp.Response(id, "stv-admin");
        var first = await PostAcsAsync(client, relay, xml);
        var second = await PostAcsAsync(client, relay, xml);

        Assert.NotNull(Session(first));
        Assert.Equal("/login/?error=saml-invalid", Location(second));
        Assert.Null(Session(second));
    }

    [Fact]
    public async Task Nobody_signs_in_with_saml_while_there_is_no_administrator()
    {
        using var app = new AppFixture(Settings(new()
        {
            ["SITETREEVIEWER_SAML_UNKNOWNUSER"] = "Register",
            ["SITETREEVIEWER_SAML_ALLOWEDCLAIM"] = "groups",
            ["SITETREEVIEWER_SAML_ALLOWEDVALUES"] = "viewers",
        }));
        using var client = app.NewClient();

        var (id, relay, _) = await StartAsync(client);
        var response = await PostAcsAsync(client, relay, _idp.Response(id, "first", extraClaims: [new Claim("groups", "viewers")]));

        Assert.Equal("/login/?error=saml-forbidden", Location(response));
        Assert.Null(Session(response));
        Assert.Empty(await app.Factory.Services.GetRequiredService<IAdminUserStore>().ListAsync());
    }

    [Fact]
    public async Task An_unknown_person_is_refused_by_default_and_the_refusal_is_audited()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);

        var (id, relay, _) = await StartAsync(client);
        var response = await PostAcsAsync(client, relay, _idp.Response(id, "stranger"));

        Assert.Equal("/login/?error=saml-unknown-user", Location(response));
        Assert.Null(Session(response));
        var logs = await app.Factory.Services.GetRequiredService<IAuditLogStore>().ListAsync(new AuditLogQuery());
        Assert.Contains(logs, e => e.Action == "auth.saml.rejected" && !e.Succeeded);
    }

    [Fact]
    public async Task Auto_registration_needs_the_group_and_never_makes_an_administrator()
    {
        using var app = new AppFixture(Settings(new()
        {
            ["SITETREEVIEWER_SAML_UNKNOWNUSER"] = "Register",
            ["SITETREEVIEWER_SAML_ALLOWEDCLAIM"] = "groups",
            ["SITETREEVIEWER_SAML_ALLOWEDVALUES"] = "viewers, auditors",
            ["SITETREEVIEWER_SAML_REGISTERROLE"] = "Viewer",
        }));
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);

        var (id1, relay1, _) = await StartAsync(client);
        var outsider = await PostAcsAsync(client, relay1, _idp.Response(id1, "outsider", extraClaims: [new Claim("groups", "sales")]));
        Assert.Equal("/login/?error=saml-forbidden", Location(outsider));
        Assert.Null(Session(outsider));

        var (id2, relay2, _) = await StartAsync(client);
        var member = await PostAcsAsync(client, relay2, _idp.Response(id2, "newbie", extraClaims: [new Claim("groups", "Auditors")]));
        Assert.Equal("/", Location(member));
        Assert.NotNull(Session(member));

        var users = await app.Factory.Services.GetRequiredService<IAdminUserStore>().ListAsync();
        Assert.Equal("Viewer", users.Single(u => u.LoginId == "newbie").Role);
        Assert.DoesNotContain(users, u => u.LoginId == "outsider");
    }

    [Fact]
    public async Task The_role_for_auto_registration_cannot_be_an_administrator()
    {
        using var app = new AppFixture(Settings(), authEnabled: true);
        var values = Settings(new() { ["SITETREEVIEWER_SAML_REGISTERROLE"] = "Administrator" });
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values!).Build();

        Assert.ThrowsAny<InvalidOperationException>(() => AuthSettings.FromConfiguration(configuration));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Disabled_and_locked_users_are_refused()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);
        var store = app.Factory.Services.GetRequiredService<IAdminUserStore>();
        var user = (await store.CreateAsync("second", "x", "Viewer", "ja"))!;

        _ = await store.SetDisabledAsync(user.Id, true);
        var (id1, relay1, _) = await StartAsync(client);
        var disabled = await PostAcsAsync(client, relay1, _idp.Response(id1, "second"));
        Assert.Equal("/login/?error=saml-disabled", Location(disabled));

        _ = await store.SetDisabledAsync(user.Id, false);
        _ = await store.RecordFailureAsync(user.Id, 1, TimeSpan.FromHours(1));
        var (id2, relay2, _) = await StartAsync(client);
        var locked = await PostAcsAsync(client, relay2, _idp.Response(id2, "second"));
        Assert.Equal("/login/?error=saml-forbidden", Location(locked));
        Assert.Null(Session(locked));
    }

    [Fact]
    public async Task Single_logout_from_the_idp_ends_the_matching_sessions_only()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);
        var mine = await SamlSignInAsync(client, "stv-admin", "s-1");
        var other = await SamlSignInAsync(client, "stv-admin", "s-2");

        var response = await PostAsync(client, "/auth/saml/slo", "SAMLRequest", _idp.LogoutRequest("stv-admin", "s-1"), cookie: null);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith(SamlIdp.SingleLogoutUrl, Location(response), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, await ApiStatusAsync(client, mine));
        Assert.Equal(HttpStatusCode.OK, await ApiStatusAsync(client, other));
    }

    [Fact]
    public async Task A_single_logout_request_without_a_valid_signature_ends_nothing()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);
        var cookie = await SamlSignInAsync(client, "stv-admin");
        using var other = new SamlIdp();

        var unsigned = await PostAsync(client, "/auth/saml/slo", "SAMLRequest", _idp.LogoutRequest("stv-admin", "session-1", sign: false), cookie: null);
        var forged = await PostAsync(client, "/auth/saml/slo", "SAMLRequest", _idp.LogoutRequest("stv-admin", "session-1", signWith: other.Certificate), cookie: null);

        Assert.Equal("/login/", Location(unsigned));
        Assert.Equal("/login/", Location(forged));
        Assert.Equal(HttpStatusCode.OK, await ApiStatusAsync(client, cookie));
    }

    [Fact]
    public async Task Logging_out_ends_the_session_and_asks_the_idp_for_single_logout()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);
        var cookie = await SamlSignInAsync(client, "stv-admin");

        var request = new HttpRequestMessage(HttpMethod.Post, "/auth/logout") { Content = new StringContent("{}", Encoding.UTF8, "application/json") }.With("Cookie", cookie);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var redirect = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("redirect").GetString();
        Assert.StartsWith(SamlIdp.SingleLogoutUrl, redirect, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, await ApiStatusAsync(client, cookie));
    }

    [Fact]
    public async Task Logging_out_from_another_site_is_refused()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);
        var cookie = await SamlSignInAsync(client, "stv-admin");

        var request = new HttpRequestMessage(HttpMethod.Post, "/auth/logout") { Content = new StringContent("{}", Encoding.UTF8, "application/json") }
            .With("Cookie", cookie).With("Sec-Fetch-Site", "cross-site");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await ApiStatusAsync(client, cookie));
    }

    [Fact]
    public async Task Without_a_single_logout_url_the_idp_is_not_asked_and_the_endpoint_is_absent()
    {
        var values = Settings();
        values["SITETREEVIEWER_SAML_SINGLELOGOUTURL"] = string.Empty;
        using var app = new AppFixture(values);
        using var client = app.NewClient();
        await SeedAdminAsync(app, client);
        var cookie = await SamlSignInAsync(client, "stv-admin");

        var logout = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/auth/logout") { Content = new StringContent("{}", Encoding.UTF8, "application/json") }.With("Cookie", cookie));
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(client, "/auth/saml/slo", "SAMLRequest", "x", null)).StatusCode);
    }

    [Fact]
    public async Task The_login_entrances_are_rate_limited()
    {
        using var app = new AppFixture(Settings());
        using var client = app.NewClient();

        HttpStatusCode last = default;
        for (var i = 0; i < AuthEndpoints.CheckLimit + 2; i++)
        {
            last = (await client.GetAsync("/auth/saml/start")).StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Fact]
    public void Startup_checks_refuse_incomplete_saml_settings()
    {
        AuthSettings Build(Dictionary<string, string> extra)
        {
            var values = Settings(new() { ["SITETREEVIEWER_AUTH_ENABLED"] = "true", ["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = "false" });
            foreach (var pair in extra)
            {
                values[pair.Key] = pair.Value;
            }

            return AuthSettings.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(values.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value))).Build());
        }

        string[] loopback = ["http://127.0.0.1:5282"];
        Assert.Empty(Build([]).Validate(loopback, null));

        // 公開 URL が無い（ACS の URL を作れない）
        Assert.NotEmpty(Build(new() { ["SITETREEVIEWER_PUBLIC_BASEURL"] = string.Empty }).Validate(loopback, null));
        // 自動登録は、許可する所属の指定がなければ起動しない
        Assert.NotEmpty(Build(new() { ["SITETREEVIEWER_SAML_UNKNOWNUSER"] = "Register" }).Validate(loopback, null));
        // 必須の設定が足りない・証明書が読めない
        Assert.ThrowsAny<InvalidOperationException>(() => Build(new() { ["SITETREEVIEWER_SAML_IDPCERTIFICATE"] = string.Empty }));
        Assert.ThrowsAny<InvalidOperationException>(() => Build(new() { ["SITETREEVIEWER_SAML_SINGLESIGNONURL"] = string.Empty }));
        Assert.ThrowsAny<InvalidOperationException>(() => Build(new() { ["SITETREEVIEWER_SAML_IDPCERTIFICATE"] = "not a certificate" }));
        // 認証が無効なら、SAML だけを有効にできない
        var disabled = AuthSettings.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(
            Settings().Select(p => new KeyValuePair<string, string?>(p.Key, p.Value))).Build());
        Assert.NotEmpty(disabled.Validate(loopback, null));
    }
}
