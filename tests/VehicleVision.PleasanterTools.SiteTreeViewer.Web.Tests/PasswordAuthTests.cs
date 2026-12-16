using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OtpNet;
using VehicleVision.PleasanterTools.Core.Security;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Tests;

/// <summary>cookie を自分で持つ、方式 2 の試験用クライアント（Set-Cookie を見て、付ける cookie を管理する）。</summary>
internal sealed class PwClient(AppFixture app, HttpClient http)
{
    private readonly Dictionary<string, string> _jar = [];

    public const string Password = "correct-horse-battery-1";

    /// <summary>1 回ごとに時計を 1 分進めるか（同じ時間枠の数字の再利用を試すときは止める）。</summary>
    public bool Advance { get; set; } = true;

    public void SetCookie(string name, string value) => _jar[name] = value;

    public bool Has(string name) => _jar.ContainsKey(name);

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null, string? origin = null)
    {
        var request = new HttpRequestMessage(method, url).With("Accept", "application/json");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (_jar.Count > 0)
        {
            request.With("Cookie", string.Join("; ", _jar.Select(p => $"{p.Key}={p.Value}")));
        }

        if (origin is not null)
        {
            request.With("Origin", origin).With("Sec-Fetch-Site", "cross-site");
        }

        var response = await http.SendAsync(request);

        // ログインの枠（IP ごと 5 分に 10 回）に当たらないよう、要求の後で時計を進める（枠の窓が替わる）
        if (Advance)
        {
            app.Time.Advance(TimeSpan.FromMinutes(1));
        }

        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in cookies)
            {
                var pair = cookie.Split(';')[0].Split('=', 2);
                if (pair[1].Length == 0 || cookie.Contains("1970", StringComparison.Ordinal))
                {
                    _jar.Remove(pair[0]);
                }
                else
                {
                    _jar[pair[0]] = pair[1];
                }
            }
        }

        return response;
    }

    public Task<HttpResponseMessage> PostAsync(string url, object? body = null, string? origin = null) =>
        SendAsync(HttpMethod.Post, url, body ?? new { }, origin);

    public Task<HttpResponseMessage> GetAsync(string url) => SendAsync(HttpMethod.Get, url);

    public static async Task<JsonElement> JsonOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    public Task<HttpResponseMessage> LoginAsync(string loginId, string? password = null) =>
        PostAsync("/auth/password/login", new { loginId, password = password ?? Password });

    public async Task SetupAsync(string loginId = "root", string? token = null)
    {
        var response = await PostAsync("/auth/password/setup", new { loginId, password = Password, setupToken = token });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public async Task<HttpStatusCode> ApiStatusAsync() => (await GetAsync("/api/views")).StatusCode;

    /// <summary>TOTP を登録する（パスワード再確認 → 数字で確定）。返すのは、共有鍵と復旧コード。</summary>
    public async Task<(string Secret, string[] Codes)> EnrollTotpAsync(string? password = null)
    {
        var begin = await PostAsync("/auth/password/me/totp/begin", new { password = password ?? Password });
        Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
        var secret = (await JsonOf(begin)).GetProperty("secret").GetString()!;
        var complete = await PostAsync("/auth/password/me/totp/complete", new { code = CodeAt(secret, app.Time.GetUtcNow().UtcDateTime) });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var codes = (await JsonOf(complete)).GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToArray();
        return (secret, codes);
    }

    public static string CodeAt(string secret, DateTime utc) => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(utc);
}

[Collection(WebCollection.Name)]
public sealed class PasswordAuthTests
{
    private static Dictionary<string, string> Settings(Action<Dictionary<string, string>>? more = null)
    {
        var settings = new Dictionary<string, string>
        {
            ["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = "false",
            ["SITETREEVIEWER_PASSWORD_ENABLED"] = "true",
            ["SITETREEVIEWER_AUTH_SECRETKEY"] = SecretProtector.GenerateKey(),
        };
        more?.Invoke(settings);
        return settings;
    }

    private static PwClient Client(AppFixture app) => new(app, app.NewClient());

    private static async Task<PwClient> SignedInAsync(AppFixture app, string loginId = "root")
    {
        var client = Client(app);
        await client.SetupAsync(loginId);
        var login = await client.LoginAsync(loginId);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("done", (await PwClient.JsonOf(login)).GetProperty("step").GetString());
        return client;
    }

    [Fact]
    public async Task Only_enabled_methods_are_listed()
    {
        using (var app = new AppFixture(Settings()))
        {
            var methods = await PwClient.JsonOf(await app.NewClient().GetAsync("/auth/methods"));
            Assert.Equal(["password"], methods.GetProperty("methods").EnumerateArray().Select(m => m.GetProperty("id").GetString()!).ToArray());
        }

        using (var app = new AppFixture(Settings(s =>
        {
            s["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = "true";
            s["SITETREEVIEWER_ADMIN_PASSKEY"] = "true";
        })))
        {
            var methods = await PwClient.JsonOf(await app.NewClient().GetAsync("/auth/methods"));
            Assert.Equal(["pleasanter", "password", "passkey"], methods.GetProperty("methods").EnumerateArray().Select(m => m.GetProperty("id").GetString()!).ToArray());
        }

        using (var app = new AppFixture())
        {
            var response = await app.NewClient().PostAsJsonAsync("/auth/password/login", new { loginId = "a", password = "b" });
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode); // 方式 2 が無効なら、入口そのものが無い（401 ではなく 404 相当）
        }
    }

    [Fact]
    public async Task The_first_administrator_can_be_created_only_once()
    {
        using var app = new AppFixture(Settings());
        var client = Client(app);

        var status = await PwClient.JsonOf(await client.GetAsync("/auth/password/status"));
        Assert.True(status.GetProperty("setupRequired").GetBoolean());

        await client.SetupAsync();
        var again = await client.PostAsync("/auth/password/setup", new { loginId = "other", password = PwClient.Password });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        status = await PwClient.JsonOf(await client.GetAsync("/auth/password/status"));
        Assert.False(status.GetProperty("setupRequired").GetBoolean());
        // 作っただけでは入れない（ログインして初めてセッションが張られる）
        Assert.Equal(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());
    }

    [Fact]
    public async Task The_setup_token_is_required_when_configured_and_weak_passwords_are_refused()
    {
        using var app = new AppFixture(Settings(s => s["SITETREEVIEWER_PASSWORD_SETUP_TOKEN"] = "setup-token-0123456789"));
        var client = Client(app);

        var wrong = await client.PostAsync("/auth/password/setup", new { loginId = "root", password = PwClient.Password, setupToken = "nope" });
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        var missing = await client.PostAsync("/auth/password/setup", new { loginId = "root", password = PwClient.Password });
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        var weak = await client.PostAsync("/auth/password/setup", new { loginId = "root", password = "short", setupToken = "setup-token-0123456789" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        await client.SetupAsync(token: "setup-token-0123456789");
        // 使った後は、正しいトークンでも作れない
        var reuse = await client.PostAsync("/auth/password/setup", new { loginId = "second", password = PwClient.Password, setupToken = "setup-token-0123456789" });
        Assert.Equal(HttpStatusCode.Conflict, reuse.StatusCode);
    }

    [Fact]
    public async Task Password_sign_in_sets_a_hardened_session_cookie_and_logout_ends_it()
    {
        using var app = new AppFixture(Settings());
        var client = Client(app);
        await client.SetupAsync();

        var wrong = await client.LoginAsync("root", "wrong-password-123");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());

        var ok = await client.LoginAsync("ROOT"); // ログイン ID は大文字小文字を区別しない
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var cookie = AppFixture.SessionCookie(ok)!;
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("root", cookie, StringComparison.OrdinalIgnoreCase);

        Assert.NotEqual(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());
        var me = await PwClient.JsonOf(await client.GetAsync("/auth/me"));
        Assert.Equal("root", me.GetProperty("loginId").GetString());
        Assert.True(me.GetProperty("account").GetBoolean());

        await client.PostAsync("/auth/logout");
        Assert.Equal(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());
    }

    [Fact]
    public async Task Repeated_failures_lock_the_account_even_for_the_right_password()
    {
        using var app = new AppFixture(Settings());
        var client = Client(app);
        await client.SetupAsync();

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync("root", "wrong-password-123")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync("root")).StatusCode);
        app.Time.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync("root")).StatusCode);
    }

    [Fact]
    public async Task Login_attempts_are_rate_limited_per_address()
    {
        using var app = new AppFixture(Settings());
        var http = app.NewClient();
        var last = HttpStatusCode.OK;
        for (var i = 0; i < 12; i++)
        {
            last = (await http.PostAsJsonAsync("/auth/password/login", new { loginId = "nobody", password = "wrong-password-123" })).StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Fact]
    public async Task Cross_site_requests_are_refused_even_before_sign_in()
    {
        using var app = new AppFixture(Settings());
        var client = Client(app);
        await client.SetupAsync();

        var response = await client.PostAsync("/auth/password/login", new { loginId = "root", password = PwClient.Password }, origin: "http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Totp_is_required_after_enrollment_and_the_pending_stage_passes_nothing()
    {
        using var app = new AppFixture(Settings());
        var first = await SignedInAsync(app);
        var (secret, _) = await first.EnrollTotpAsync();

        var client = Client(app);
        client.Advance = false; // 途中（Pending）は 5 分で切れる。時計を止めて続けて試す
        var login = await client.LoginAsync("root");
        Assert.Equal("totp", (await PwClient.JsonOf(login)).GetProperty("step").GetString());
        Assert.False(client.Has("sitetreeviewer_session"));
        Assert.True(client.Has("sitetreeviewer_pending"));

        // 途中では、何も通らない（API・アカウントの操作・パスワードの変更も）
        Assert.Equal(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/password/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/password/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/auth/password/me/password", new { currentPassword = PwClient.Password, newPassword = "another-password-1" })).StatusCode);
        // 登録済みの人の鍵は、途中の状態から差し替えられない
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/auth/password/me/totp/begin", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/auth/password/login/totp", new { code = "000000" })).StatusCode);
        var good = await client.PostAsync("/auth/password/login/totp", new { code = PwClient.CodeAt(secret, app.Time.GetUtcNow().UtcDateTime) });
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        Assert.True(client.Has("sitetreeviewer_session"));
        Assert.False(client.Has("sitetreeviewer_pending"));
        Assert.NotEqual(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());
    }

    [Fact]
    public async Task A_totp_code_cannot_be_used_twice_and_a_recovery_code_only_once()
    {
        using var app = new AppFixture(Settings());
        var first = await SignedInAsync(app);
        var (secret, codes) = await first.EnrollTotpAsync();

        // 同じ時間枠の数字は、2 度通らない（盗み見られた数字の再利用を防ぐ）。時計は止めて試す
        var one = Client(app);
        one.Advance = false;
        var two = Client(app);
        two.Advance = false;
        await one.LoginAsync("root");
        await two.LoginAsync("root");
        var code = PwClient.CodeAt(secret, app.Time.GetUtcNow().UtcDateTime);
        Assert.Equal(HttpStatusCode.OK, (await one.PostAsync("/auth/password/login/totp", new { code })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await two.PostAsync("/auth/password/login/totp", new { code })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await two.ApiStatusAsync());

        // 復旧コードは 1 回だけ（大文字小文字・区切りは問わない）
        var viaRecovery = Client(app);
        await viaRecovery.LoginAsync("root");
        Assert.Equal(HttpStatusCode.OK, (await viaRecovery.PostAsync("/auth/password/login/recovery", new { code = codes[0].ToLowerInvariant() })).StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, await viaRecovery.ApiStatusAsync());

        var again = Client(app);
        await again.LoginAsync("root");
        Assert.Equal(HttpStatusCode.Unauthorized, (await again.PostAsync("/auth/password/login/recovery", new { code = codes[0] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await again.PostAsync("/auth/password/login/recovery", new { code = codes[1] })).StatusCode);
    }

    [Fact]
    public async Task When_two_factor_is_required_an_unenrolled_admin_must_enroll_before_getting_a_session()
    {
        using var app = new AppFixture(Settings(s => s["SITETREEVIEWER_PASSWORD_TWOFACTOR"] = "Required"));
        var client = Client(app);
        await client.SetupAsync();
        client.Advance = false;

        var login = await client.LoginAsync("root");
        Assert.Equal("enroll", (await PwClient.JsonOf(login)).GetProperty("step").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());

        var begin = await client.PostAsync("/auth/password/me/totp/begin");
        var secret = (await PwClient.JsonOf(begin)).GetProperty("secret").GetString()!;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/auth/password/me/totp/complete", new { code = "000000" })).StatusCode);
        var complete = await client.PostAsync("/auth/password/me/totp/complete", new { code = PwClient.CodeAt(secret, app.Time.GetUtcNow().UtcDateTime) });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());

        // 必須のときは、自分で解除できない
        var disable = await client.PostAsync("/auth/password/me/totp/disable", new { password = PwClient.Password });
        Assert.Equal(HttpStatusCode.Forbidden, disable.StatusCode);
    }

    [Fact]
    public async Task Totp_enrollment_is_closed_when_two_factor_is_disabled()
    {
        using var app = new AppFixture(Settings(s => s["SITETREEVIEWER_PASSWORD_TWOFACTOR"] = "Disabled"));
        var client = await SignedInAsync(app);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/auth/password/me/totp/begin", new { password = PwClient.Password })).StatusCode);
    }

    [Fact]
    public async Task Re_enrolling_needs_the_password_and_replaces_the_recovery_codes()
    {
        using var app = new AppFixture(Settings());
        var client = await SignedInAsync(app);

        var denied = await client.PostAsync("/auth/password/me/totp/begin", new { password = "wrong-password-123" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var (_, oldCodes) = await client.EnrollTotpAsync();
        var (_, newCodes) = await client.EnrollTotpAsync();
        Assert.Empty(oldCodes.Intersect(newCodes));

        var login = Client(app);
        login.Advance = false;
        await login.LoginAsync("root");
        Assert.Equal(HttpStatusCode.Unauthorized, (await login.PostAsync("/auth/password/login/recovery", new { code = oldCodes[0] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await login.PostAsync("/auth/password/login/recovery", new { code = newCodes[0] })).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_ends_the_other_sessions_and_needs_the_current_password()
    {
        using var app = new AppFixture(Settings());
        var a = await SignedInAsync(app);
        var b = Client(app);
        await b.LoginAsync("root");
        Assert.NotEqual(HttpStatusCode.Unauthorized, await b.ApiStatusAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await a.PostAsync("/auth/password/me/password", new { currentPassword = "wrong-password-123", newPassword = "brand-new-password-9" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync("/auth/password/me/password", new { currentPassword = PwClient.Password, newPassword = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync("/auth/password/me/password", new { currentPassword = PwClient.Password, newPassword = "brand-new-password-9" })).StatusCode);

        Assert.NotEqual(HttpStatusCode.Unauthorized, await a.ApiStatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await b.ApiStatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(app).LoginAsync("root")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client(app).LoginAsync("root", "brand-new-password-9")).StatusCode);
    }

    [Fact]
    public async Task Sessions_can_be_listed_and_revoked()
    {
        using var app = new AppFixture(Settings());
        var a = await SignedInAsync(app);
        var b = Client(app);
        await b.LoginAsync("root");

        var list = await PwClient.JsonOf(await a.GetAsync("/auth/password/me/sessions"));
        var sessions = list.GetProperty("sessions").EnumerateArray().ToArray();
        Assert.Equal(2, sessions.Length);
        var other = sessions.Single(s => !s.GetProperty("current").GetBoolean()).GetProperty("handle").GetString()!;

        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/auth/password/me/sessions/{other}/revoke")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await b.ApiStatusAsync());
        Assert.NotEqual(HttpStatusCode.Unauthorized, await a.ApiStatusAsync());
    }

    [Fact]
    public async Task Invitations_let_the_invitee_choose_a_password_once_and_disabling_ends_their_sessions()
    {
        using var app = new AppFixture(Settings());
        var admin = await SignedInAsync(app);

        var invite = await admin.PostAsync("/auth/password/users", new { loginId = "second" });
        Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
        var body = await PwClient.JsonOf(invite);
        var id = body.GetProperty("id").GetString()!;
        var token = body.GetProperty("invitation").GetProperty("token").GetString()!;
        // 同じログイン ID は作れない
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/auth/password/users", new { loginId = "SECOND" })).StatusCode);

        // 招待を受けるまで、パスワードでは入れない
        var invitee = Client(app);
        Assert.Equal(HttpStatusCode.Unauthorized, (await invitee.LoginAsync("second", "guess-guess-guess-1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await invitee.PostAsync("/auth/password/invitation/accept", new { token = "x", password = "invitee-password-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await invitee.PostAsync("/auth/password/invitation/accept", new { token, password = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await invitee.PostAsync("/auth/password/invitation/accept", new { token, password = "invitee-password-1" })).StatusCode);
        // 使い切り
        Assert.Equal(HttpStatusCode.BadRequest, (await invitee.PostAsync("/auth/password/invitation/accept", new { token, password = "invitee-password-2" })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await invitee.LoginAsync("second", "invitee-password-1")).StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, await invitee.ApiStatusAsync());

        // 止めると、その場で入れなくなる。自分自身は止められない
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/auth/password/users/{(await PwClient.JsonOf(await admin.GetAsync("/auth/password/me"))).GetProperty("id").GetString()}/disable")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/auth/password/users/{id}/disable")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await invitee.ApiStatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(app).LoginAsync("second", "invitee-password-1")).StatusCode);
    }

    [Fact]
    public async Task An_expired_invitation_is_refused_and_re_issuing_kills_the_previous_one()
    {
        using var app = new AppFixture(Settings());
        var admin = await SignedInAsync(app);
        var invite = await PwClient.JsonOf(await admin.PostAsync("/auth/password/users", new { loginId = "second" }));
        var id = invite.GetProperty("id").GetString()!;
        var first = invite.GetProperty("invitation").GetProperty("token").GetString()!;

        var reissued = await PwClient.JsonOf(await admin.PostAsync($"/auth/password/users/{id}/invite"));
        var second = reissued.GetProperty("invitation").GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/auth/password/invitation/accept", new { token = first, password = "invitee-password-1" })).StatusCode);

        app.Time.Advance(TimeSpan.FromHours(49));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/auth/password/invitation/accept", new { token = second, password = "invitee-password-1" })).StatusCode);
    }

    [Fact]
    public async Task Another_administrator_can_reset_a_lost_second_factor_but_not_their_own()
    {
        using var app = new AppFixture(Settings());
        var admin = await SignedInAsync(app);
        var invite = await PwClient.JsonOf(await admin.PostAsync("/auth/password/users", new { loginId = "second" }));
        var secondId = invite.GetProperty("id").GetString()!;
        var second = Client(app);
        await second.PostAsync("/auth/password/invitation/accept", new { token = invite.GetProperty("invitation").GetProperty("token").GetString(), password = "invitee-password-1" });
        await second.LoginAsync("second", "invitee-password-1");
        await second.EnrollTotpAsync("invitee-password-1");

        var myId = (await PwClient.JsonOf(await admin.GetAsync("/auth/password/me"))).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/auth/password/users/{myId}/totp/reset")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/auth/password/users/{secondId}/totp/reset")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await second.ApiStatusAsync());

        var relogin = Client(app);
        Assert.Equal("done", (await PwClient.JsonOf(await relogin.LoginAsync("second", "invitee-password-1"))).GetProperty("step").GetString());
    }

    [Fact]
    public async Task The_last_administrator_cannot_be_disabled()
    {
        using var app = new AppFixture(Settings());
        var admin = await SignedInAsync(app);
        var invite = await PwClient.JsonOf(await admin.PostAsync("/auth/password/users", new { loginId = "second" }));
        var secondId = invite.GetProperty("id").GetString()!;

        // 招待しただけの人（一度もログインしていない）は、有効な管理者に数えない。root を止められる相手は存在しない
        var other = Client(app);
        await other.PostAsync("/auth/password/invitation/accept", new { token = invite.GetProperty("invitation").GetProperty("token").GetString(), password = "invitee-password-1" });
        await other.LoginAsync("second", "invitee-password-1");
        Assert.Equal(HttpStatusCode.NoContent, (await other.PostAsync($"/auth/password/users/{(await PwClient.JsonOf(await admin.GetAsync("/auth/password/me"))).GetProperty("id").GetString()}/disable")).StatusCode);
        // 残るのは second だけ。自分自身は止められない（最後の 1 人でもある）
        Assert.Equal(HttpStatusCode.Conflict, (await other.PostAsync($"/auth/password/users/{secondId}/disable")).StatusCode);
    }

    [Fact]
    public async Task Method_1_and_method_2_share_the_account_table_and_a_login_id_cannot_be_taken_twice()
    {
        using var app = new AppFixture(Settings(s => s["SITETREEVIEWER_PLEASANTERSSO_ENABLED"] = "true"));
        var http = app.NewClient();

        // 方式 1 で入った人の行（JIT）が作られる。パスワードは誰も知らない値
        var viaPleasanter = new PwClient(app, http);
        var cookie = (await app.SignInAsync(http)).Split('=', 2);
        viaPleasanter.SetCookie(cookie[0], cookie[1]);

        // 管理者が 1 人でも居れば、最初の管理者の作成は閉じる
        var anonymous = new PwClient(app, http);
        Assert.Equal(HttpStatusCode.Conflict, (await anonymous.PostAsync("/auth/password/setup", new { loginId = "root", password = PwClient.Password })).StatusCode);

        // 方式 1 の行はパスワードでは入れない。同じログイン ID は新しく作れない
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.LoginAsync("stv-admin", "guess-guess-guess-1")).StatusCode);
        var users = await PwClient.JsonOf(await viaPleasanter.GetAsync("/auth/password/users"));
        Assert.Equal("stv-admin", users.GetProperty("users")[0].GetProperty("loginId").GetString());
        var clash = await viaPleasanter.PostAsync("/auth/password/users", new { loginId = "stv-admin" });
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);

        // 招待を出し直すと、同じ行にパスワードを持たせられる（方式 1 の入口も、そのまま使える）
        var id = users.GetProperty("users")[0].GetProperty("id").GetString();
        var token = (await PwClient.JsonOf(await viaPleasanter.PostAsync($"/auth/password/users/{id}/invite"))).GetProperty("invitation").GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsync("/auth/password/invitation/accept", new { token, password = "pleasanter-admin-pw-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.LoginAsync("stv-admin", "pleasanter-admin-pw-1")).StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, await anonymous.ApiStatusAsync());
    }

    [Fact]
    public async Task Passkey_endpoints_exist_only_when_enabled()
    {
        using (var app = new AppFixture(Settings()))
        {
            var response = await app.NewClient().PostAsJsonAsync("/auth/password/login/passkey/begin", new { });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var app = new AppFixture(Settings(s => s["SITETREEVIEWER_ADMIN_PASSKEY"] = "true")))
        {
            var begin = await app.NewClient().PostAsJsonAsync("/auth/password/login/passkey/begin", new { });
            Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
            Assert.True((await PwClient.JsonOf(begin)).TryGetProperty("challenge", out _));
            // 登録は、ログインしていなければ使えない
            var anonymous = await app.NewClient().PostAsJsonAsync("/auth/password/me/passkeys/begin", new { password = "x" });
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
    }

    [Fact]
    public async Task A_passkey_can_be_registered_and_used_to_sign_in_with_a_virtual_authenticator()
    {
        using var app = new AppFixture(Settings(s => s["SITETREEVIEWER_ADMIN_PASSKEY"] = "true"));
        var admin = await SignedInAsync(app);
        var authenticator = new VehicleVision.PleasanterTools.Core.Web.Testing.VirtualPasskeyAuthenticator();
        const string origin = "http://localhost";

        // 登録は、パスワードの再確認つき
        var denied = await admin.PostAsync("/auth/password/me/passkeys/begin", new { password = "wrong-password-123" });
        Assert.NotEqual(HttpStatusCode.OK, denied.StatusCode);
        var begin = await admin.PostAsync("/auth/password/me/passkeys/begin", new { password = PwClient.Password });
        Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
        var credential = JsonDocument.Parse(authenticator.Create(await begin.Content.ReadAsStringAsync(), origin)).RootElement.Clone();
        var complete = await admin.PostAsync("/auth/password/me/passkeys/complete", new { credential, name = "test key" });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var list = await PwClient.JsonOf(await admin.GetAsync("/auth/password/me/passkeys"));
        Assert.Equal("test key", list.GetProperty("passkeys")[0].GetProperty("name").GetString());

        // パスワードなしで入れる。2 要素（TOTP）を登録していても、途中（Pending）を経ない
        await admin.EnrollTotpAsync();
        var client = Client(app);
        var options = await client.PostAsync("/auth/password/login/passkey/begin");
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        var assertion = JsonDocument.Parse(authenticator.Get(await options.Content.ReadAsStringAsync(), origin)).RootElement.Clone();
        var done = await client.PostAsync("/auth/password/login/passkey/complete", new { credential = assertion });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.True(client.Has("sitetreeviewer_session"));
        Assert.NotEqual(HttpStatusCode.Unauthorized, await client.ApiStatusAsync());
        Assert.Equal("passkey", (await PwClient.JsonOf(await client.GetAsync("/auth/password/me"))).GetProperty("via").GetString());

        // 壊れた署名・別の origin は通らない
        var again = Client(app);
        var options2 = await again.PostAsync("/auth/password/login/passkey/begin");
        var bad = JsonDocument.Parse(authenticator.Get(await options2.Content.ReadAsStringAsync(), origin, new VehicleVision.PleasanterTools.Core.Web.Testing.VirtualPasskeyAuthenticator.Tamper { BreakSignature = true })).RootElement.Clone();
        Assert.NotEqual(HttpStatusCode.OK, (await again.PostAsync("/auth/password/login/passkey/complete", new { credential = bad })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await again.ApiStatusAsync());
    }
}
