using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>
/// 認証の門。<b>認証が有効なら、すべての要求（<c>/api/*</c>・画面・静的ファイル・存在しない経路）にセッションを要求する。</b>
/// 認証なしで通すのは、ログイン画面の表示に要るものと、ログインの入口、生存確認だけ。
/// </summary>
internal static class AuthPipeline
{
    /// <summary>認証なしで通す経路。それ以外は、セッションが無ければ 401（API）かログイン画面への誘導。</summary>
    internal static bool IsAnonymousPath(PathString path) =>
        path.StartsWithSegments("/login", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/methods", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/auth/pleasanter", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/auth/saml", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/logout", StringComparison.OrdinalIgnoreCase)
        || IsPasswordAnonymousPath(path)
        || PathBaseMiddlewareProbe(path);

    /// <summary>
    /// 方式 2 の、ログイン前に呼ぶ入口。<b>各入口が自分で本人を確かめる</b>（途中の cookie・招待のトークン・初期設定のトークン）。
    /// 上記以外の <c>/auth/password/*</c>（自分・利用者・パスキーの管理）は、ゲートがセッションを要求する。
    /// </summary>
    internal static bool IsPasswordAnonymousPath(PathString path) =>
        path.Equals("/auth/password/status", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/password/setup", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/password/invitation/accept", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/auth/password/login", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/password/me/totp/begin", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/password/me/totp/complete", StringComparison.OrdinalIgnoreCase);

    private static bool PathBaseMiddlewareProbe(PathString path) =>
        path.Equals("/healthz", StringComparison.OrdinalIgnoreCase) || path.Equals("/ready", StringComparison.OrdinalIgnoreCase);

    /// <summary>転送ヘッダ（信頼するプロキシがあるときだけ）。<b>レート制限・認証より前に置く。</b></summary>
    public static IApplicationBuilder UseConfiguredForwardedHeaders(this IApplicationBuilder app, AuthSettings settings)
    {
        if (settings.ProxyNetworks.Count > 0)
        {
            app.UseForwardedHeaders(global::VehicleVision.PleasanterTools.Core.Web.ForwardedProxyNetworks.CreateOptions(settings.ProxyNetworks));
        }

        return app;
    }

    /// <summary>セッションを確かめ、通らなければ断る。通ったら <see cref="AuthItems.SignedIn"/> に載せる。</summary>
    public static IApplicationBuilder UseSessionGate(this IApplicationBuilder app, AuthSettings settings) =>
        app.Use(async (http, next) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (IsAnonymousPath(http.Request.Path))
            {
                await next(http).ConfigureAwait(false);
                return;
            }

            var services = http.RequestServices;
            var sessions = services.GetRequiredService<IAdminSessionStore>();
            var users = services.GetRequiredService<IAdminUserStore>();
            var ct = http.RequestAborted;

            var sessionId = SessionCookies.Read(http);
            AdminSession? session = null;
            AdminUser? user = null;
            if (sessionId is not null)
            {
                session = await sessions.FindAsync(sessionId, ct).ConfigureAwait(false);
                if (session is { Kind: AdminSessionKinds.Session })
                {
                    user = await users.FindByIdAsync(session.UserId, ct).ConfigureAwait(false);
                }
            }

            if (sessionId is null || session is null || user is not { IsDisabled: false })
            {
                if (sessionId is not null)
                {
                    SessionCookies.Clear(http, settings);
                }

                await RejectAsync(http, settings, unavailable: false).ConfigureAwait(false);
                return;
            }

            var (valid, unavailable) = await services.GetRequiredService<PleasanterSignIn>()
                .RevalidateAsync(http, sessionId, session, ct).ConfigureAwait(false);
            if (!valid)
            {
                await sessions.DeleteAsync(sessionId, ct).ConfigureAwait(false);
                SessionCookies.Clear(http, settings);
                await services.GetRequiredService<AuditWriter>()
                    .WriteAsync(http, AuditActions.SessionEnded, false, user.LoginId, unavailable ? "unavailable" : "revalidation").ConfigureAwait(false);
                await RejectAsync(http, settings, unavailable).ConfigureAwait(false);
                return;
            }

            // 状態を変える要求は、同じサイトからのものだけ
            if (!SessionCookies.IsSameOrigin(http, settings))
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            http.Items[AuthItems.SignedIn] = new SignedInAdmin(user.Id, user.LoginId, ViaOf(session), sessionId, user.Role);
            await next(http).ConfigureAwait(false);
        });

    private static string ViaOf(AdminSession session) => session.Pleasanter is not null ? SessionVia.Pleasanter : SessionVia.Password;

    /// <summary>API・API 以外の呼び出しは 401（または 503）、ブラウザの画面はログイン画面への誘導。</summary>
    private static async Task RejectAsync(HttpContext http, AuthSettings settings, bool unavailable)
    {
        var request = http.Request;
        var wantsHtml = HttpMethods.IsGet(request.Method)
            && !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);
        if (wantsHtml)
        {
            var pathBase = request.PathBase.Value ?? string.Empty;
            var next = SessionCookies.SafeNext(request.Path.Value + request.QueryString.Value);
            var query = (unavailable ? "?error=unavailable" : string.Empty)
                + (next is null ? string.Empty : (unavailable ? "&" : "?") + "next=" + Uri.EscapeDataString(next));
            // 局所の URL でなければ例外にする（外部のサイトへ誘導しない）
            await Results.LocalRedirect($"{pathBase}/login/{query}").ExecuteAsync(http).ConfigureAwait(false);
            return;
        }

        http.Response.StatusCode = unavailable ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status401Unauthorized;
        await http.Response.WriteAsJsonAsync(new
        {
            error = unavailable ? "Sign-in could not be verified." : "Authentication required.",
        }).ConfigureAwait(false);
    }
}
