using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>ログイン・ログアウトの入口（<c>/auth/*</c>）と、ログイン画面（<c>/login/</c>）の補助。</summary>
internal static class AuthEndpoints
{
    /// <summary>ログインの入口に掛ける枠の名前と大きさ。IP ごと 5 分に 20 回（失敗・成功とも数える）。</summary>
    public const string CheckPolicy = "auth-check";
    public const int CheckLimit = 20;
    public static readonly TimeSpan CheckWindow = TimeSpan.FromMinutes(5);

    public static void MapAuth(this WebApplication app, AuthSettings settings)
    {
        var auth = app.MapGroup("/auth");

        // ログイン画面が出す方式の一覧（有効なものだけ）。認証の有無・方式の詳細は、設定の公開の範囲にとどめる
        auth.MapGet("/methods", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { enabled = settings.Enabled, methods = Methods(settings) });
        });

        // 利用者の名前と入った方式（画面の右上に出す）。認証が無効なら、そのことだけ返す
        auth.MapGet("/me", async (HttpContext http, IAdminSessionStore sessions, CancellationToken ct) =>
        {
            if (AuthItems.Get(http) is not { } me)
            {
                return Results.Ok(new { enabled = false });
            }

            // SAML で入ったかは、鍵があるかで分かる（セッションの印は Pleasanter か否かだけ）
            var via = me.Via == SessionVia.Password && await sessions.GetSamlKeysAsync(me.SessionId, ct).ConfigureAwait(false) is not null
                ? SessionVia.Saml
                : me.Via;
            return Results.Ok(new { enabled = true, loginId = me.LoginId, via, account = settings.Password.Enabled });
        });

        auth.MapPost("/logout", async (HttpContext http, IAdminSessionStore sessions, AuditWriter audit, CancellationToken ct) =>
        {
            if (!SessionCookies.IsSameOrigin(http, settings))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            SamlSessionKeys? samlKeys = null;
            if (SessionCookies.Read(http) is { } sessionId)
            {
                samlKeys = settings.Saml.SingleLogoutEnabled
                    ? await sessions.GetSamlKeysAsync(sessionId, ct).ConfigureAwait(false)
                    : null;
                await sessions.DeleteAsync(sessionId, ct).ConfigureAwait(false);
                await audit.WriteAsync(http, AuditActions.SignOut, true).ConfigureAwait(false);
            }

            // 2 要素の途中・登録し直しの途中も捨てる
            foreach (var name in new[] { SessionCookies.PendingCookieName, SessionCookies.ReenrollCookieName })
            {
                if (SessionCookies.ReadNamed(http, name) is { } partial)
                {
                    await sessions.DeleteAsync(partial, ct).ConfigureAwait(false);
                }

                SessionCookies.ClearNamed(http, settings, name);
            }

            SessionCookies.Clear(http, settings);
            http.Response.Headers.CacheControl = "no-store";

            // SAML で入り、IdP が単一ログアウトを持つなら、IdP へも頼む（先に本アプリのセッションは捨て済み）。
            // POST で受けるので、他サイトからの GET でログアウトさせられない
            if (samlKeys is not null
                && http.RequestServices.GetRequiredService<SamlSignIn>().StartLogout(http, samlKeys) is { } idpUrl)
            {
                return Results.Ok(new { redirect = idpUrl });
            }

            return Results.NoContent();
        });

        if (settings.Password.Enabled)
        {
            app.MapPasswordAuth(settings);
        }

        if (settings.Saml.Enabled)
        {
            MapSaml(auth, settings);
        }

        if (!settings.Pleasanter.Enabled)
        {
            return;
        }

        var pleasanter = auth.MapGroup("/pleasanter");

        // Pleasanter のログイン画面へ送る（戻り先つき）。戻り先が使えない構成（別のドメイン・ポート）では、戻り先なしで送る
        pleasanter.MapGet("/start", (HttpContext http, string? next) =>
        {
            var url = settings.Pleasanter.LoginUrl;
            if (ReturnSupported(settings))
            {
                var pathBase = http.Request.PathBase.Value ?? string.Empty;
                var safe = SessionCookies.SafeNext(next);
                var returnPath = $"{pathBase}/auth/pleasanter/callback" + (safe is null ? string.Empty : "?next=" + Uri.EscapeDataString(safe));
                url += (url.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "ReturnUrl=" + Uri.EscapeDataString(returnPath);
            }

            return Results.Redirect(url);
        });

        // Pleasanter から戻ってきた（または、ログイン済みで続ける）。cookie を転送して本人を確かめ、管理者ならセッションを発行する
        pleasanter.MapGet("/callback", async (HttpContext http, PleasanterSignIn signIn, string? next, CancellationToken ct) =>
        {
            var result = await signIn.SignInAsync(http, ct).ConfigureAwait(false);
            var pathBase = http.Request.PathBase.Value ?? string.Empty;
            var safe = SessionCookies.SafeNext(next);
            if (result.Outcome == PleasanterSignInOutcome.SignedIn)
            {
                return Results.Redirect(pathBase + (safe ?? "/"));
            }

            var error = result.Outcome switch
            {
                PleasanterSignInOutcome.NotLoggedIn => "not-logged-in",
                PleasanterSignInOutcome.Forbidden => "forbidden",
                _ => "unavailable",
            };
            return Results.Redirect($"{pathBase}/login/?error={error}" + (safe is null ? string.Empty : "&next=" + Uri.EscapeDataString(safe)));
        }).RequireSharedRateLimit(CheckPolicy, CheckLimit, CheckWindow);

        // 別窓でログインする構成（別のドメイン・ポート）の確認。本文は JSON で受ける（他所の form からは application/json を送れない）
        pleasanter.MapPost("/check", async (CheckRequest _, HttpContext http, PleasanterSignIn signIn, CancellationToken ct) =>
        {
            if (!SessionCookies.IsSameOrigin(http, settings))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var result = await signIn.SignInAsync(http, ct).ConfigureAwait(false);
            return Results.Ok(new
            {
                status = result.Outcome switch
                {
                    PleasanterSignInOutcome.SignedIn => "signedIn",
                    PleasanterSignInOutcome.NotLoggedIn => "unauthenticated",
                    PleasanterSignInOutcome.Forbidden => "forbidden",
                    _ => "unavailable",
                },
            });
        }).RequireSharedRateLimit(CheckPolicy, CheckLimit * 3, CheckWindow);
    }

    /// <summary>SAML の入口。メタデータ・ログイン開始・ACS・単一ログアウト。</summary>
    private static void MapSaml(RouteGroupBuilder auth, AuthSettings settings)
    {
        var saml = auth.MapGroup("/saml");

        // SP のメタデータ（IdP へ渡す）
        saml.MapGet("/metadata", (SamlSignIn signIn) => Results.Content(signIn.MetadataXml(), "application/samlmetadata+xml"));

        // ログインの開始: IdP へ AuthnRequest を渡す（リダイレクト結合）。戻り先は本アプリの中のパスだけ
        saml.MapGet("/start", (HttpContext http, SamlSignIn signIn, string? next) => Results.Redirect(signIn.StartLogin(http, next)))
            .RequireSharedRateLimit(CheckPolicy, CheckLimit, CheckWindow);

        // IdP からの応答（他サイトからの POST。CSRF は、相関 cookie と InResponseTo で防ぐ）
        saml.MapPost("/acs", async (HttpContext http, SamlSignIn signIn, CancellationToken ct) =>
        {
            var result = await signIn.CompleteAsync(http, ct).ConfigureAwait(false);
            var pathBase = http.Request.PathBase.Value ?? string.Empty;
            http.Response.Headers.CacheControl = "no-store";
            return result.Succeeded
                ? Results.Redirect(pathBase + result.Next)
                : Results.Redirect($"{pathBase}/login/?error=saml-{result.Error}");
        }).RequireSharedRateLimit(CheckPolicy, CheckLimit, CheckWindow);

        if (settings.Saml.SingleLogoutEnabled)
        {
            // IdP からの単一ログアウトの要求と、こちらが頼んだ要求への応答
            Delegate slo = async (HttpContext http, SamlSignIn signIn, CancellationToken ct) =>
                Results.Redirect(await signIn.HandleSloAsync(http, ct).ConfigureAwait(false));
            saml.MapGet("/slo", slo).RequireSharedRateLimit(CheckPolicy, CheckLimit, CheckWindow);
            saml.MapPost("/slo", slo).RequireSharedRateLimit(CheckPolicy, CheckLimit, CheckWindow);
        }
    }

    /// <summary>Pleasanter から本アプリへ戻れるか。ログインの URL が同じホストのパス、または公開 URL と同じオリジンのとき。</summary>
    internal static bool ReturnSupported(AuthSettings settings)
    {
        var login = settings.Pleasanter.LoginUrl;
        if (login.StartsWith('/'))
        {
            return true;
        }

        return settings.PublicBaseUrl is { } baseUrl
            && Uri.TryCreate(login, UriKind.Absolute, out var loginUri)
            && string.Equals(loginUri.GetLeftPart(UriPartial.Authority), baseUrl.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
    }

    internal static IReadOnlyList<AuthMethodInfo> Methods(AuthSettings settings)
    {
        var methods = new List<AuthMethodInfo>();
        if (settings.Enabled && settings.Pleasanter.Enabled)
        {
            methods.Add(new AuthMethodInfo(
                "pleasanter",
                string.IsNullOrWhiteSpace(settings.Pleasanter.ButtonLabel) ? "Pleasanter でログイン" : settings.Pleasanter.ButtonLabel,
                "auth/pleasanter/start",
                ReturnSupported(settings)));
        }

        if (settings.Enabled && settings.Password.Enabled)
        {
            // ID・パスワード（と TOTP・復旧コード）の入力は、ログイン画面の中で行う。開始の経路は無い（画面が /auth/password/* を呼ぶ）
            methods.Add(new AuthMethodInfo("password", "ID とパスワードでログイン", "auth/password/login", ReturnSupported: true));
            if (settings.Password.Passkey.Enabled)
            {
                methods.Add(new AuthMethodInfo("passkey", "パスキーでログイン", "auth/password/login/passkey/begin", ReturnSupported: true));
            }
        }

        if (settings.Enabled && settings.Saml.Enabled)
        {
            methods.Add(new AuthMethodInfo(
                "saml",
                string.IsNullOrWhiteSpace(settings.Saml.ButtonLabel) ? "SAML でログイン" : settings.Saml.ButtonLabel,
                "auth/saml/start",
                true));
        }

        return methods;
    }

    /// <summary>確認の入口の本文。中身は使わない（JSON で送らせるためだけにある）。</summary>
    public sealed record CheckRequest;
}
