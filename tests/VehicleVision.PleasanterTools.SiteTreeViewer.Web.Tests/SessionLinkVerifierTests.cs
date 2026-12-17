using System.Collections.Immutable;
using System.Net;
using System.Text;
using VehicleVision.PleasanterTools.SessionLink;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>方式 1 の本人確認のアダプタ（SessionLink を包む）。Pleasanter への HTTP は、代役で差し替える。</summary>
public sealed class SessionLinkVerifierTests
{
    private const string AuthCookie = ".AspNetCore.Cookies=abc";

    private static PleasanterLoginSettings Options(ImmutableArray<int> depts = default, ImmutableArray<int> groups = default, string baseUrl = "http://pleasanter.test/") =>
        Settings(new()
        {
            ["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = "true",
            ["SITETREEVIEWER_PLEASANTERSSO_INTERNALBASEURL"] = baseUrl,
            ["SITETREEVIEWER_PLEASANTERSSO_LOGINURL"] = "/users/login",
            ["SITETREEVIEWER_PLEASANTERSSO_ALLOWEDDEPTIDS"] = depts.IsDefaultOrEmpty ? null : string.Join(",", depts),
            ["SITETREEVIEWER_PLEASANTERSSO_ALLOWEDGROUPIDS"] = groups.IsDefaultOrEmpty ? null : string.Join(",", groups),
        });

    private static PleasanterLoginSettings Settings(Dictionary<string, string?> values) =>
        PleasanterLoginSettings.FromValues(key => values.GetValueOrDefault(key), "SITETREEVIEWER_", "sitetreeviewer");

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Own(string extra = "\"TenantManager\":true") =>
        "{\"StatusCode\":200,\"Response\":{\"TotalCount\":1,\"Data\":[{\"TenantId\":1,\"UserId\":2,\"LoginId\":\"stv-admin\",\"Name\":\"N\",\"DeptId\":5" + (extra.Length > 0 ? "," + extra : "") + "}]}}";

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public List<string?> Cookies { get; } = [];

        public List<string?> ForwardedFor { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Cookies.Add(request.Headers.TryGetValues("Cookie", out var c) ? string.Join("|", c) : null);
            ForwardedFor.Add(request.Headers.TryGetValues("X-Forwarded-For", out var f) ? string.Join("|", f) : null);
            return Task.FromResult(respond(request));
        }
    }

    [Theory]
    [InlineData("\"TenantManager\":true", true)]
    [InlineData("\"TenantManager\":false", false)]
    [InlineData("", null)]
    [InlineData("\"TenantManager\":\"true\"", null)]
    public async Task The_tenant_manager_flag_is_read_from_the_same_users_get_response(string extra, bool? expected)
    {
        var stub = new Stub(_ => Json(Own(extra)));
        using var verifier = new SessionLinkIdentityVerifier(Options(), stub);

        var result = await verifier.VerifyAsync([AuthCookie + "; sitetreeviewer_session=secret"], IPAddress.Parse("203.0.113.9"), default);

        Assert.Equal(PleasanterVerificationStatus.Authenticated, result.Status);
        Assert.Equal(new VerifiedPleasanterUser(1, 2, "stv-admin", expected, 5), result.Identity);
        // 1 回だけ。本人のクッキーだけ（API キーは使わない）。アプリのクッキーは転送しない。IP は転送する
        var request = Assert.Single(stub.Requests);
        Assert.EndsWith("/api/users/get", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(AuthCookie, stub.Cookies[0]);
        Assert.Equal("203.0.113.9", stub.ForwardedFor[0]);
        Assert.False(request.Headers.Contains("X-ApiKey"));
    }

    [Fact]
    public async Task Failures_are_mapped_to_the_audit_vocabulary_and_never_to_success()
    {
        var cases = new (Func<HttpRequestMessage, HttpResponseMessage> Respond, PleasanterVerificationStatus Status, string Reason)[]
        {
            (_ => new(HttpStatusCode.Unauthorized), PleasanterVerificationStatus.Unauthenticated, "not-logged-in"),
            (_ => new(HttpStatusCode.Forbidden), PleasanterVerificationStatus.UpstreamError, "api-unavailable"),
            (_ => new(HttpStatusCode.Found), PleasanterVerificationStatus.UpstreamError, "redirect"),
            (_ => new(HttpStatusCode.InternalServerError), PleasanterVerificationStatus.UpstreamError, "unexpected-status"),
            (_ => new(HttpStatusCode.OK) { Content = new StringContent("<html>", Encoding.UTF8, "text/html") }, PleasanterVerificationStatus.UpstreamError, "not-json"),
            (_ => Json("{\"StatusCode\":200,\"Response\":{\"TotalCount\":2,\"Data\":[{},{}]}}"), PleasanterVerificationStatus.UpstreamError, "multiple-rows"),
            (_ => Json("{\"StatusCode\":200,\"Response\":{\"TotalCount\":1,\"Data\":[{\"UserId\":2,\"LoginId\":\"x\"}]}}"), PleasanterVerificationStatus.UpstreamError, "invalid-row"),
            (_ => Json("not json"), PleasanterVerificationStatus.UpstreamError, "invalid-row"),
            (_ => throw new HttpRequestException("down"), PleasanterVerificationStatus.UpstreamError, "unreachable"),
        };
        foreach (var (respond, status, reason) in cases)
        {
            using var verifier = new SessionLinkIdentityVerifier(Options(), new Stub(respond));
            var result = await verifier.VerifyAsync([AuthCookie], null, default);
            Assert.Equal((status, reason), (result.Status, result.Reason));
            Assert.Null(result.Identity);
        }
    }

    [Fact]
    public async Task Without_an_authentication_cookie_nothing_is_asked()
    {
        var stub = new Stub(_ => Json(Own()));
        using var verifier = new SessionLinkIdentityVerifier(Options(), stub);

        var result = await verifier.VerifyAsync(["Pleasanter_SessionGuid=abc; sitetreeviewer_session=x"], null, default);

        Assert.Equal((PleasanterVerificationStatus.Unauthenticated, "no-cookie"), (result.Status, result.Reason));
        Assert.Empty(stub.Requests);
        Assert.Null(verifier.GetForwardingCookie(["Pleasanter_SessionGuid=abc"]));
    }

    [Fact]
    public async Task SessionLink_reports_no_cookie_and_401_with_their_own_reasons_which_keep_the_previous_audit_marks()
    {
        // SessionLink 0.6.0 から、未ログインの FailureReason は None ではなく NoCookie・Unauthorized。本アプリの印は従来どおり
        var stub = new Stub(_ => new(HttpStatusCode.Unauthorized));
        using var client = new PleasanterSsoClient(Options().Verification!, stub);

        var noCookie = await client.VerifyAsync(["Pleasanter_SessionGuid=abc"]);
        Assert.Equal((SessionCheck.NotLoggedIn, SessionFailureReason.NoCookie), (noCookie.Status, noCookie.FailureReason));
        Assert.Empty(stub.Requests);

        var unauthorized = await client.VerifyAsync([AuthCookie]);
        Assert.Equal((SessionCheck.NotLoggedIn, SessionFailureReason.Unauthorized), (unauthorized.Status, unauthorized.FailureReason));

        Assert.Equal("no-cookie", SessionLinkIdentityVerifier.ReasonOf(SessionFailureReason.NoCookie));
        Assert.Equal("not-logged-in", SessionLinkIdentityVerifier.ReasonOf(SessionFailureReason.Unauthorized));

        // 本アプリを通しても、401 は not-logged-in のまま
        using var verifier = new SessionLinkIdentityVerifier(Options(), new Stub(_ => new(HttpStatusCode.Unauthorized)));
        var result = await verifier.VerifyAsync([AuthCookie], null, default);
        Assert.Equal((PleasanterVerificationStatus.Unauthenticated, "not-logged-in"), (result.Status, result.Reason));
    }

    [Fact]
    public async Task A_disabled_setting_asks_nothing_and_is_not_success()
    {
        using var verifier = new SessionLinkIdentityVerifier(new PleasanterLoginSettings());

        var result = await verifier.VerifyAsync([AuthCookie], null, default);

        Assert.Equal((PleasanterVerificationStatus.UpstreamError, "disabled"), (result.Status, result.Reason));
    }

    [Fact]
    public void The_forwarding_cookie_keeps_authentication_cookies_and_their_chunks_only()
    {
        using var verifier = new SessionLinkIdentityVerifier(Options());

        Assert.Equal(
            ".AspNetCore.Cookies=abc; .AspNetCore.CookiesC1=def",
            verifier.GetForwardingCookie(["sitetreeviewer_session=s; .AspNetCore.Cookies=abc; Pleasanter_SessionGuid=g; other=1; .AspNetCore.CookiesC1=def"]));
    }

    [Fact]
    public void The_environment_settings_keep_the_previous_defaults_and_meaning()
    {
        var verification = Options().Verification!;
        Assert.Equal(".AspNetCore.Cookies", verification.CookieName);
        Assert.Empty(verification.AdditionalCookieNames);
        Assert.True(verification.StrictVerification);
        // 内部の URL が http のときは、従来どおり、そのまま受け付ける
        Assert.True(verification.AllowInternalHttp);
        Assert.Equal(TimeSpan.FromSeconds(PleasanterLoginSettings.DefaultTimeoutSeconds), verification.Timeout);

        Assert.False(Options(baseUrl: "https://pleasanter.test/").Verification!.AllowInternalHttp);

        var names = Settings(new()
        {
            ["SITETREEVIEWER_PLEASANTERSSO_INTERNALBASEURL"] = "https://p.test/",
            ["SITETREEVIEWER_PLEASANTERSSO_COOKIENAMES"] = ".AspNetCore.Cookies,Pleasanter_SessionGuid,MyAuth",
            ["SITETREEVIEWER_PLEASANTERSSO_TIMEOUTSECONDS"] = "12",
        }).Verification!;
        Assert.Equal(".AspNetCore.Cookies", names.CookieName);
        Assert.Equal(["MyAuth"], names.AdditionalCookieNames);
        Assert.Equal(TimeSpan.FromSeconds(12), names.Timeout);
    }

    [Fact]
    public void The_administration_settings_are_read_by_the_app_and_keep_their_names_and_defaults()
    {
        var disabled = Settings([]);
        Assert.False(disabled.Enabled);
        Assert.Null(disabled.InternalBaseUrl);
        Assert.Null(disabled.Verification);
        Assert.Equal(TimeSpan.FromMinutes(5), disabled.RevalidateInterval);

        var settings = Settings(new()
        {
            ["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = "true",
            ["SITETREEVIEWER_PLEASANTERSSO_INTERNALBASEURL"] = "https://p.test",
            ["SITETREEVIEWER_PLEASANTERSSO_LOGINURL"] = "https://p.test/users/login",
            ["SITETREEVIEWER_PLEASANTERSSO_BUTTONLABEL"] = " 入口 ",
            ["SITETREEVIEWER_PLEASANTERSSO_REVALIDATEMINUTES"] = "10",
            ["SITETREEVIEWER_PLEASANTERSSO_ALLOWEDDEPTIDS"] = "5,6,5",
            ["SITETREEVIEWER_PLEASANTERSSO_ALLOWEDGROUPIDS"] = "9",
        });
        Assert.Equal("https://p.test/", settings.InternalBaseUrl!.ToString());
        Assert.Equal("入口", settings.ButtonLabel);
        Assert.Equal(TimeSpan.FromMinutes(10), settings.RevalidateInterval);
        Assert.Equal([5, 6], settings.AllowedDeptIds.ToArray());
        Assert.Equal([9], settings.AllowedGroupIds.ToArray());
        Assert.True(settings.HasMembershipRestriction);
    }

    [Theory]
    [InlineData("ENABLED", "yes")]
    [InlineData("REVALIDATEMINUTES", "61")]
    [InlineData("TIMEOUTSECONDS", "31")]
    [InlineData("LOGINURL", "//evil.test/")]
    [InlineData("ALLOWEDDEPTIDS", "0")]
    [InlineData("INTERNALBASEURL", "ftp://p.test/")]
    [InlineData("COOKIENAMES", "sitetreeviewer_session")]
    [InlineData("COOKIENAMES", "bad name")]
    public void Invalid_values_are_refused_even_when_disabled(string key, string value)
    {
        Assert.Throws<InvalidOperationException>(() => Settings(new() { ["SITETREEVIEWER_PLEASANTERSSO_" + key] = value }));
    }

    [Theory]
    [InlineData("INTERNALBASEURL")]
    [InlineData("LOGINURL")]
    public void Enabling_requires_the_internal_url_and_the_login_url(string missing)
    {
        var values = new Dictionary<string, string?>
        {
            ["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = "true",
            ["SITETREEVIEWER_PLEASANTERSSO_INTERNALBASEURL"] = "https://p.test/",
            ["SITETREEVIEWER_PLEASANTERSSO_LOGINURL"] = "/users/login",
        };
        values.Remove("SITETREEVIEWER_PLEASANTERSSO_" + missing);

        Assert.Throws<InvalidOperationException>(() => Settings(values));
    }

    [Fact]
    public void The_allowed_ids_become_allow_only_rules_so_any_match_allows_and_no_match_denies()
    {
        var rules = SessionLinkIdentityVerifier.ToRules(Options(depts: [5, 6], groups: [9]));
        Assert.Equal(LoginPolicyEffect.Unspecified, rules.Tenant);
        Assert.All(rules.Departments.Values, e => Assert.Equal(LoginPolicyEffect.Allow, e));
        Assert.Equal([5, 6], rules.Departments.Keys.Order());
        Assert.Equal([9], rules.Groups.Keys);

        Assert.True(LoginPolicyEvaluator.Evaluate(rules, 2, [5], []).Allowed);
        Assert.True(LoginPolicyEvaluator.Evaluate(rules, 2, [1], [9]).Allowed);
        Assert.False(LoginPolicyEvaluator.Evaluate(rules, 2, [1], [8]).Allowed);
    }

    private static HttpResponseMessage Membership(HttpRequestMessage request, string groups) => request.RequestUri!.AbsolutePath switch
    {
        "/api/groups/get" => Json(groups),
        _ => Json(Own()),
    };

    [Theory]
    [InlineData("{\"StatusCode\":200,\"Response\":{\"TotalCount\":1,\"Data\":[{\"GroupId\":9,\"GroupName\":\"g\"}]}}", "Allowed", "ok")]
    [InlineData("{\"StatusCode\":200,\"Response\":{\"TotalCount\":0,\"Data\":[]}}", "Denied", "membership-not-allowed")]
    public async Task Membership_is_judged_by_the_allowed_groups(string groups, string status, string reason)
    {
        using var verifier = new SessionLinkIdentityVerifier(Options(groups: [9]), new Stub(r => Membership(r, groups)));
        var verified = await verifier.VerifyAsync([AuthCookie], null, default);

        var verdict = await verifier.CheckMembershipAsync([AuthCookie], 1, verified.Identity!, null, default);

        Assert.Equal((status, reason), (verdict.Status.ToString(), verdict.Reason));
    }

    [Fact]
    public async Task A_department_match_allows_without_asking_groups_for_a_different_user_and_tenant_mismatches_are_refused()
    {
        var stub = new Stub(r => Membership(r, "{\"StatusCode\":200,\"Response\":{\"TotalCount\":0,\"Data\":[]}}"));
        using var verifier = new SessionLinkIdentityVerifier(Options(depts: [5]), stub);
        var verified = await verifier.VerifyAsync([AuthCookie], null, default);

        Assert.Equal(PleasanterMembershipStatus.Allowed, (await verifier.CheckMembershipAsync([AuthCookie], 1, verified.Identity!, null, default)).Status);

        // 設定のテナントと確認済みの本人のテナントが違えば、所属は取れない（拒否側）
        var other = await verifier.CheckMembershipAsync([AuthCookie], 2, verified.Identity!, null, default);
        Assert.Equal(PleasanterMembershipStatus.Unavailable, other.Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "membership-api-unavailable")]
    [InlineData(HttpStatusCode.Unauthorized, "membership-not-logged-in")]
    [InlineData(HttpStatusCode.InternalServerError, "membership-failed")]
    public async Task When_membership_cannot_be_read_it_is_refused_never_allowed(HttpStatusCode code, string reason)
    {
        using var verifier = new SessionLinkIdentityVerifier(
            Options(groups: [9]),
            new Stub(r => r.RequestUri!.AbsolutePath == "/api/groups/get" ? new(code) : Json(Own())));
        var verified = await verifier.VerifyAsync([AuthCookie], null, default);

        var verdict = await verifier.CheckMembershipAsync([AuthCookie], 1, verified.Identity!, null, default);

        Assert.Equal((PleasanterMembershipStatus.Unavailable, reason), (verdict.Status, verdict.Reason));
    }

    [Fact]
    public async Task Without_a_restriction_membership_is_not_asked()
    {
        var stub = new Stub(_ => Json(Own()));
        using var verifier = new SessionLinkIdentityVerifier(Options(), stub);
        var verified = await verifier.VerifyAsync([AuthCookie], null, default);

        var verdict = await verifier.CheckMembershipAsync([AuthCookie], 1, verified.Identity!, null, default);

        Assert.Equal(PleasanterMembershipStatus.Allowed, verdict.Status);
        Assert.Single(stub.Requests);
    }

    [Fact]
    public void Every_failure_reason_has_a_lowercase_hyphenated_audit_reason()
    {
        foreach (var reason in Enum.GetValues<SessionFailureReason>())
        {
            Assert.Matches("^[a-z]+(-[a-z]+)*$", SessionLinkIdentityVerifier.ReasonOf(reason));
        }
    }
}
