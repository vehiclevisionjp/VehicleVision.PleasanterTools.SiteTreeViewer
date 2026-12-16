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
        auth.MapGet("/me", (HttpContext http) =>
            AuthItems.Get(http) is { } me
                ? Results.Ok(new { enabled = true, loginId = me.LoginId, via = me.Via, account = settings.Password.Enabled })
                : Results.Ok(new { enabled = false }));

        auth.MapPost("/logout", async (HttpContext http, IAdminSessionStore sessions, AuditWriter audit, CancellationToken ct) =>
        {
            if (!SessionCookies.IsSameOrigin(http, settings))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (SessionCookies.Read(http) is { } sessionId)
            {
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
            return Results.NoContent();
        });

        if (settings.Password.Enabled)
        {
            app.MapPasswordAuth(settings);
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

        return methods;
    }

    /// <summary>確認の入口の本文。中身は使わない（JSON で送らせるためだけにある）。</summary>
    public sealed record CheckRequest;
}
