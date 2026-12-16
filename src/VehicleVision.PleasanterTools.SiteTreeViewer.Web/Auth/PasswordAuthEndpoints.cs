using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>方式 2（アプリ専用の管理者アカウント）の入口（<c>/auth/password/*</c>）。</summary>
internal static class PasswordAuthEndpoints
{
    /// <summary>ログインの試行の枠。IP ごと 5 分に 10 回（パスワード・TOTP・復旧コード・パスキー・初期設定・招待で共有）。</summary>
    public const string LoginPolicy = "auth-password-login";
    public const int LoginLimit = 10;
    public static readonly TimeSpan LoginWindow = TimeSpan.FromMinutes(5);

    public static void MapPasswordAuth(this WebApplication app, AuthSettings settings)
    {
        var group = app.MapGroup("/auth/password");

        // 状態を変える要求は、同じサイトから来たものだけ（ログイン前の入口も同じ）
        group.AddEndpointFilter(async (context, next) =>
            SessionCookies.IsSameOrigin(context.HttpContext, settings)
                ? await next(context).ConfigureAwait(false)
                : Results.Json(new { error = "cross-site-rejected" }, statusCode: StatusCodes.Status403Forbidden));

        // ---- ログイン前（各入口が自分で本人を確かめる）----
        group.MapGet("/status", (PasswordAuthService s, CancellationToken ct) => s.StatusAsync(ct));
        group.MapPost("/setup", (SetupRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.SetupAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);
        group.MapPost("/login", (LoginRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.LoginAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);
        group.MapPost("/login/totp", (CodeRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.LoginTotpAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);
        group.MapPost("/login/recovery", (CodeRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.LoginRecoveryAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);
        group.MapPost("/invitation/accept", (AcceptInvitationRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.AcceptInvitationAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);

        // 2 要素の登録は、ログイン済み、または「必須で未登録」の途中（Pending）から。中で判断する
        group.MapPost("/me/totp/begin", (PasswordRequest? r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.TotpBeginAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);
        group.MapPost("/me/totp/complete", (CodeRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.TotpCompleteAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);

        // ---- ログイン後（ゲートがセッションを要求する）----
        group.MapGet("/me", (HttpContext h, PasswordAuthService s, CancellationToken ct) => s.MeAsync(h, ct));
        group.MapPost("/me/password", (ChangePasswordRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.ChangePasswordAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);
        group.MapPost("/me/totp/disable", (PasswordRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.TotpDisableAsync(h, r, ct))
            .RequireSharedRateLimit(LoginPolicy, LoginLimit, LoginWindow);
        group.MapGet("/me/sessions", (HttpContext h, PasswordAuthService s, CancellationToken ct) => s.ListSessionsAsync(h, ct));
        group.MapPost("/me/sessions/{handle}/revoke", (string handle, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.RevokeSessionAsync(h, handle, ct));

        group.MapGet("/users", (PasswordAuthService s, CancellationToken ct) => s.ListUsersAsync(ct));
        group.MapPost("/users", (InviteRequest r, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.InviteNewAsync(h, r, ct));
        group.MapPost("/users/{id:guid}/invite", (Guid id, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.ReinviteAsync(h, id, ct));
        group.MapPost("/users/{id:guid}/disable", (Guid id, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.SetDisabledAsync(h, id, true, ct));
        group.MapPost("/users/{id:guid}/enable", (Guid id, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.SetDisabledAsync(h, id, false, ct));
        group.MapPost("/users/{id:guid}/totp/reset", (Guid id, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.ResetTotpAsync(h, id, ct));
        group.MapPost("/users/{id:guid}/unlock", (Guid id, HttpContext h, PasswordAuthService s, CancellationToken ct) => s.UnlockAsync(h, id, ct));

        // ---- パスキー（Core.Web の口。有効なときだけ）----
        if (settings.Password.Passkey.Enabled)
        {
            var passkeys = group.MapGroup(string.Empty);
            var limited = new SharedRateLimitFilter(LoginPolicy, LoginLimit, LoginWindow);
            passkeys.AddEndpointFilter(async (context, next) =>
            {
                var path = context.HttpContext.Request.Path.Value ?? string.Empty;
                var sensitive = path.Contains("/login/", StringComparison.Ordinal)
                    || path.EndsWith("/begin", StringComparison.Ordinal)
                    || path.EndsWith("/remove", StringComparison.Ordinal);
                return sensitive ? await limited.InvokeAsync(context, next).ConfigureAwait(false) : await next(context).ConfigureAwait(false);
            });
            passkeys.MapAdminPasskeyEndpoints(string.Empty);
        }
    }
}
