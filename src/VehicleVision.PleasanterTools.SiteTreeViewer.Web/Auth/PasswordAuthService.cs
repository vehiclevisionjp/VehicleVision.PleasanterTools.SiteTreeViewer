using System.Security.Cryptography;
using System.Text;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

internal sealed record SetupRequest(string? LoginId, string? Password, string? SetupToken);

internal sealed record LoginRequest(string? LoginId, string? Password);

internal sealed record CodeRequest(string? Code);

internal sealed record PasswordRequest(string? Password);

internal sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

internal sealed record InviteRequest(string? LoginId);

internal sealed record AcceptInvitationRequest(string? Token, string? Password);

/// <summary>ログインしている人（Session）または途中の人（Pending）。</summary>
internal sealed record PasswordCaller(AdminUser User, string SessionId, string Kind);

/// <summary>
/// 方式 2: アプリ専用の管理者アカウント。<b>Core 標準の <c>Core_AdminUsers</c> を使う</b>（Pleasanter の <c>Users</c> の行は管理者にしない）。
/// パスワード・TOTP・復旧コード・招待の流れで、CalendarFeed の管理者認証の仕様書と同じ約束に従う。
/// </summary>
internal sealed class PasswordAuthService(
    AuthSettings settings,
    IAdminUserStore users,
    IAdminSessionStore sessions,
    IAdminInvitationStore invitations,
    AuditWriter audit,
    TimeProvider time,
    ILogger<PasswordAuthService> logger)
{
    internal const string ReenrollKind = "Reenroll";

    private static readonly PasswordHasher Hasher = new();
    private static readonly TotpService Totp = new();

    // ログイン ID が無い人でも同じ時間をかけて照合するための、誰も知らない値のハッシュ（応答の速さで実在が分からないように）
    private static readonly Lazy<string> DummyHash = new(() => Hasher.Hash(Guid.NewGuid().ToString("N")));

    private PasswordAuthOptions Options => settings.Password;

    internal PasswordHasher PasswordHasher => Hasher;

    private static IResult Error(int status, string code) => Results.Json(new { error = code }, statusCode: status);

    private static IResult Invalid() => Error(StatusCodes.Status401Unauthorized, "invalid-credentials");

    private static IResult LoginRequired() => Error(StatusCodes.Status401Unauthorized, "login-required");

    private static string? Ip(HttpContext http) => http.Connection.RemoteIpAddress?.ToString();

    private static string? UserAgentOf(HttpContext http) =>
        http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? (ua.Length <= 512 ? ua : ua[..512]) : null;

    private static SignedInAdmin? CurrentOf(HttpContext http) => AuthItems.Get(http);

    // ---- 状態・最初の管理者 -----------------------------------------------------------

    /// <summary>ログイン画面が出し分けに使う（認証前に見える値だけ）。</summary>
    public async Task<IResult> StatusAsync(CancellationToken ct)
    {
        var setupRequired = await users.CountAsync(ct).ConfigureAwait(false) == 0;
        var tokenRequired = settings.Exposed || Options.SetupToken is not null;
        return Results.Ok(new
        {
            setupRequired,
            setupTokenRequired = setupRequired && tokenRequired,
            setupAvailable = setupRequired && (!tokenRequired || Options.SetupToken is not null),
            twoFactor = Options.TwoFactor.ToString(),
            passkey = Options.Passkey.Enabled,
        });
    }

    /// <summary>
    /// 最初の管理者を作る。<b>管理者が 0 人のときだけ通る</b>（<see cref="IAdminUserStore.CreateFirstAsync"/> が原子的に 1 回だけ）。
    /// localhost の外から届く構成では、設定したトークン（<c>SITETREEVIEWER_PASSWORD_SETUP_TOKEN</c>）が要る
    /// （最初に来た人に管理者を取られないように）。
    /// </summary>
    public async Task<IResult> SetupAsync(HttpContext http, SetupRequest request, CancellationToken ct)
    {
        if (await users.CountAsync(ct).ConfigureAwait(false) > 0)
        {
            return Error(StatusCodes.Status409Conflict, "already-set-up");
        }

        if (settings.Exposed || Options.SetupToken is not null)
        {
            if (Options.SetupToken is null)
            {
                return Error(StatusCodes.Status403Forbidden, "setup-token-not-configured");
            }

            if (!SameSecret(request.SetupToken, Options.SetupToken))
            {
                await audit.WriteAsync(http, AuditActions.PasswordSetup, false, detail: "bad-setup-token").ConfigureAwait(false);
                return Error(StatusCodes.Status403Forbidden, "setup-token-invalid");
            }
        }

        if (PasswordPolicy.ValidateLoginId(request.LoginId) is { } loginIdError)
        {
            return Error(StatusCodes.Status400BadRequest, loginIdError);
        }

        var loginId = request.LoginId!.Trim();
        if (PasswordPolicy.Validate(loginId, request.Password) is { } passwordError)
        {
            return Error(StatusCodes.Status400BadRequest, passwordError);
        }

        var admin = await users.CreateFirstAsync(loginId, Hasher.Hash(request.Password!), "ja", ct).ConfigureAwait(false);
        if (admin is null)
        {
            return Error(StatusCodes.Status409Conflict, "already-set-up");
        }

        logger.LogInformation("The first administrator was created ({UserId}).", admin.Id);
        await audit.WriteAsync(http, AuditActions.PasswordSetup, true, admin.LoginId).ConfigureAwait(false);
        return Results.Created("/auth/password/me", new { admin.Id, admin.LoginId });
    }

    private static bool SameSecret(string? given, string expected) =>
        given is not null
        && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

    // ---- ログイン ---------------------------------------------------------------------

    public async Task<IResult> LoginAsync(HttpContext http, LoginRequest request, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var loginId = request.LoginId?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;
        var found = loginId.Length is > 0 and <= 100 && password.Length is > 0 and <= PasswordPolicy.MaximumLength
            ? await users.FindForLoginAsync(loginId, ct).ConfigureAwait(false)
            : null;

        // 居なくても同じ時間をかけて照合する
        var verification = Hasher.Verify(password, found?.PasswordHash ?? DummyHash.Value);

        // 外へは同じ応答にするが、監査には理由を残す（総当たりと打ち間違いを運用者が見分けられるように）
        if (found is null)
        {
            await audit.WriteAsync(http, AuditActions.PasswordFailed, false, LogText.Safe(loginId), "unknown-user").ConfigureAwait(false);
            return Invalid();
        }

        var (user, hash) = found.Value;
        if (user.IsDisabled || user.IsLocked(now))
        {
            await audit.WriteAsync(http, AuditActions.PasswordFailed, false, user.LoginId, user.IsDisabled ? "disabled" : "locked").ConfigureAwait(false);
            return Invalid();
        }

        if (!verification.Verified)
        {
            var failure = await users.RecordFailureAsync(user.Id, Options.LockoutThreshold, Options.Lockout, ct).ConfigureAwait(false);
            await audit.WriteAsync(http, AuditActions.PasswordFailed, false, user.LoginId, "bad-password").ConfigureAwait(false);
            if (failure.LockedUntil is not null)
            {
                logger.LogWarning("Administrator {UserId} was locked out until {Until} after repeated failures.", user.Id, failure.LockedUntil);
                await audit.WriteAsync(http, AuditActions.PasswordLocked, false, user.LoginId).ConfigureAwait(false);
            }

            return Invalid();
        }

        // 反復回数を上げた後も、次のログインで移行できる
        if (verification.NeedsRehash || Hasher.NeedsRehash(hash))
        {
            await users.SetPasswordHashAsync(user.Id, Hasher.Hash(password), ct).ConfigureAwait(false);
        }

        await DropPreviousAsync(http, ct).ConfigureAwait(false);

        var needsSecondFactor = user.TotpEnabled;
        var mustEnroll = !user.TotpEnabled && Options.TwoFactor == TwoFactorMode.Required;
        if (needsSecondFactor || mustEnroll)
        {
            // 2 要素の途中。何も通さない（ゲートは Session の種類だけを通す）
            var pending = await sessions.CreateAsync(
                user.Id, AdminSessionKinds.Pending, Options.PendingLifetime, ct, Ip(http), UserAgentOf(http)).ConfigureAwait(false);
            SessionCookies.SetNamed(http, settings, SessionCookies.PendingCookieName, pending, Options.PendingLifetime);
            return Results.Ok(new { step = needsSecondFactor ? "totp" : "enroll" });
        }

        await StartSessionAsync(http, user, SessionVia.Password, ct).ConfigureAwait(false);
        return Results.Ok(new { step = "done" });
    }

    public async Task<IResult> LoginTotpAsync(HttpContext http, CodeRequest request, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (await ResolvePendingAsync(http, ct).ConfigureAwait(false) is not { } pending)
        {
            return Invalid();
        }

        var user = pending.User;
        if (user.IsDisabled || user.IsLocked(now))
        {
            return Invalid();
        }

        string? secret;
        try
        {
            secret = await users.GetTotpSecretAsync(user.Id, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidOperationException)
        {
            // 秘密の鍵を失った・変えた。500 にせず通常の失敗として扱う。復旧コードは鍵に依存しないので、それで入って 2 要素を登録し直せる
            logger.LogError("The TOTP secret of administrator {UserId} cannot be decrypted ({Reason}). Sign in with a recovery code and enroll again.", user.Id, ex.GetType().Name);
            return Invalid();
        }

        if (secret is null)
        {
            return Invalid();
        }

        // 数字の総当たりも、パスワードと同じ締め出しに数える。同じ時間枠の数字は二度通さない（盗み見られた数字がそのまま使えてしまう）
        var verified = Totp.Verify(secret, request.Code, now.UtcDateTime);
        if (!verified.Verified || !await users.TryUseTotpStepAsync(user.Id, verified.TimeStep, ct).ConfigureAwait(false))
        {
            await FailSecondFactorAsync(http, user, pending.SessionId, AuditActions.PasswordTotpFailed, ct).ConfigureAwait(false);
            return Invalid();
        }

        await sessions.DeleteAsync(pending.SessionId, ct).ConfigureAwait(false);
        await StartSessionAsync(http, user, SessionVia.Password, ct).ConfigureAwait(false);
        return Results.Ok(new { step = "done" });
    }

    public async Task<IResult> LoginRecoveryAsync(HttpContext http, CodeRequest request, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (await ResolvePendingAsync(http, ct).ConfigureAwait(false) is not { } pending)
        {
            return Invalid();
        }

        var user = pending.User;
        if (user.IsDisabled || user.IsLocked(now))
        {
            return Invalid();
        }

        // 復旧コードは使い切り。ハッシュは塩つきなので、未使用のものを順に照合し、合った行を「使用済み」にできたときだけ通す
        var used = false;
        if (!string.IsNullOrWhiteSpace(request.Code) && request.Code.Length <= 64)
        {
            foreach (var stored in await users.ListUnusedRecoveryCodeHashesAsync(user.Id, ct).ConfigureAwait(false))
            {
                if (RecoveryCode.Verify(request.Code, stored))
                {
                    used = await users.TryUseRecoveryCodeAsync(user.Id, stored, ct).ConfigureAwait(false);
                    break;
                }
            }
        }

        if (!used)
        {
            await FailSecondFactorAsync(http, user, pending.SessionId, AuditActions.PasswordRecoveryFailed, ct).ConfigureAwait(false);
            return Invalid();
        }

        logger.LogWarning("Administrator {UserId} signed in with a recovery code.", user.Id);
        await audit.WriteAsync(http, AuditActions.PasswordRecoveryUsed, true, user.LoginId).ConfigureAwait(false);
        await sessions.DeleteAsync(pending.SessionId, ct).ConfigureAwait(false);
        await StartSessionAsync(http, user, SessionVia.Password, ct).ConfigureAwait(false);
        return Results.Ok(new { step = "done", recoveryCodesLeft = await users.CountRecoveryCodesAsync(user.Id, ct).ConfigureAwait(false) });
    }

    private async Task FailSecondFactorAsync(HttpContext http, AdminUser user, string pendingId, string action, CancellationToken ct)
    {
        var failure = await users.RecordFailureAsync(user.Id, Options.LockoutThreshold, Options.Lockout, ct).ConfigureAwait(false);
        await audit.WriteAsync(http, action, false, user.LoginId).ConfigureAwait(false);
        if (failure.LockedUntil is not null)
        {
            await audit.WriteAsync(http, AuditActions.PasswordLocked, false, user.LoginId).ConfigureAwait(false);
            await sessions.DeleteAsync(pendingId, ct).ConfigureAwait(false);
            SessionCookies.ClearNamed(http, settings, SessionCookies.PendingCookieName);
        }
    }

    /// <summary>ログイン済みのセッションを張る（パスワード・TOTP・復旧コード・パスキーの共通の出口）。途中の cookie は消す。</summary>
    public async Task StartSessionAsync(HttpContext http, AdminUser user, string via, CancellationToken ct)
    {
        await DropPreviousAsync(http, ct).ConfigureAwait(false);
        var sessionId = await sessions.CreateWithViaAsync(
            user.Id, AdminSessionKinds.Session, settings.SessionLifetime, via, ct, Ip(http), UserAgentOf(http)).ConfigureAwait(false);
        SessionCookies.Set(http, settings, sessionId);
        SessionCookies.ClearNamed(http, settings, SessionCookies.PendingCookieName);
        SessionCookies.ClearNamed(http, settings, SessionCookies.ReenrollCookieName);
        await users.RecordSuccessAsync(user.Id, ct).ConfigureAwait(false);
        await sessions.DeleteExpiredAsync(ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordSignIn, true, user.LoginId, via).ConfigureAwait(false);
    }

    /// <summary>ログインし直したら、前の cookie のセッションは使えない。</summary>
    private async Task DropPreviousAsync(HttpContext http, CancellationToken ct)
    {
        foreach (var name in new[] { AuthSettings.SessionCookieName, SessionCookies.PendingCookieName, SessionCookies.ReenrollCookieName })
        {
            if (SessionCookies.ReadNamed(http, name) is { } id)
            {
                await sessions.DeleteAsync(id, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<PasswordCaller?> ResolvePendingAsync(HttpContext http, CancellationToken ct)
    {
        if (SessionCookies.ReadNamed(http, SessionCookies.PendingCookieName) is not { } id
            || await sessions.FindAsync(id, ct).ConfigureAwait(false) is not { Kind: AdminSessionKinds.Pending } session
            || await users.FindByIdAsync(session.UserId, ct).ConfigureAwait(false) is not { IsDisabled: false } user)
        {
            return null;
        }

        return new PasswordCaller(user, id, AdminSessionKinds.Pending);
    }

    // ---- 自分 -------------------------------------------------------------------------

    public async Task<IResult> MeAsync(HttpContext http, CancellationToken ct)
    {
        if (await CurrentUserAsync(http, ct).ConfigureAwait(false) is not { } me)
        {
            return LoginRequired();
        }

        var handle = sessions.HandleOf(me.SessionId);
        var via = (await sessions.ListForUserAsync(me.User.Id, ct).ConfigureAwait(false)).FirstOrDefault(s => s.Handle == handle)?.Via
            ?? SessionVia.Password;
        return Results.Ok(new
        {
            me.User.Id,
            me.User.LoginId,
            me.User.Role,
            me.User.TotpEnabled,
            me.User.LastLoginAt,
            via,
            twoFactor = Options.TwoFactor.ToString(),
            passkey = Options.Passkey.Enabled,
            recoveryCodesLeft = me.User.TotpEnabled ? await users.CountRecoveryCodesAsync(me.User.Id, ct).ConfigureAwait(false) : 0,
        });
    }

    private sealed record Me(AdminUser User, string SessionId);

    private async Task<Me?> CurrentUserAsync(HttpContext http, CancellationToken ct) =>
        CurrentOf(http) is { } me && await users.FindByIdAsync(me.UserId, ct).ConfigureAwait(false) is { IsDisabled: false } user
            ? new Me(user, me.SessionId)
            : null;

    public async Task<IResult> ChangePasswordAsync(HttpContext http, ChangePasswordRequest request, CancellationToken ct)
    {
        if (await CurrentUserAsync(http, ct).ConfigureAwait(false) is not { } me)
        {
            return LoginRequired();
        }

        // ログイン中の端末でも現在のパスワードを確かめる。乗っ取られた端末から変えられないように、失敗は締め出しに数える
        if (await ReconfirmAsync(me.User, request.CurrentPassword, AuditActions.PasswordChangeFailed, http, ct).ConfigureAwait(false) is { } rejected)
        {
            return rejected;
        }

        // 最初の管理者と同じ条件を通す（片方だけ緩いと、そこが一番弱い所になる）
        if (PasswordPolicy.Validate(me.User.LoginId, request.NewPassword) is { } error)
        {
            return Error(StatusCodes.Status400BadRequest, error);
        }

        await users.SetPasswordHashAsync(me.User.Id, Hasher.Hash(request.NewPassword!), ct).ConfigureAwait(false);

        // いまの端末以外のセッション（盗まれた登録途中の状態も）を失効させる
        await sessions.DeleteForUserAsync(me.User.Id, me.SessionId, ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordChanged, true, me.User.LoginId).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>現在のパスワードを確かめ直す。通れば <c>null</c>、通らなければ返す応答。失敗は締め出しに数える。</summary>
    private async Task<IResult?> ReconfirmAsync(AdminUser user, string? password, string failureAction, HttpContext http, CancellationToken ct)
    {
        if (user.IsLocked(time.GetUtcNow()))
        {
            return Error(StatusCodes.Status423Locked, "locked");
        }

        var found = !string.IsNullOrEmpty(password) && password.Length <= PasswordPolicy.MaximumLength
            ? await users.FindForLoginAsync(user.LoginId, ct).ConfigureAwait(false)
            : null;
        if (found is { } f && Hasher.Verify(password, f.PasswordHash).Verified)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(password))
        {
            var failure = await users.RecordFailureAsync(user.Id, Options.LockoutThreshold, Options.Lockout, ct).ConfigureAwait(false);
            if (failure.LockedUntil is not null)
            {
                await audit.WriteAsync(http, AuditActions.PasswordLocked, false, user.LoginId).ConfigureAwait(false);
            }
        }

        await audit.WriteAsync(http, failureAction, false, user.LoginId, "bad-current-password").ConfigureAwait(false);
        return Error(StatusCodes.Status403Forbidden, "current-password-rejected");
    }

    // ---- 2 要素の登録・解除 -----------------------------------------------------------

    public async Task<IResult> TotpBeginAsync(HttpContext http, PasswordRequest? request, CancellationToken ct)
    {
        if (Options.TwoFactor == TwoFactorMode.Disabled)
        {
            // 無効では登録の口を閉じる（画面から隠すだけでは、API を直接叩かれたときに通ってしまう）
            return Error(StatusCodes.Status403Forbidden, "two-factor-disabled");
        }

        if (await ResolveForEnrollmentAsync(http, ct).ConfigureAwait(false) is not { } who)
        {
            return LoginRequired();
        }

        if (who.User.IsLocked(time.GetUtcNow()))
        {
            return Error(StatusCodes.Status423Locked, "locked");
        }

        // 初回ログイン途中（Pending）はパスワード確認済み。ログイン後の登録は、ここで本人を確かめ直す
        if (who.Kind == AdminSessionKinds.Session
            && await ReconfirmAsync(who.User, request?.Password, AuditActions.PasswordTotpEnrollFailed, http, ct).ConfigureAwait(false) is { } rejected)
        {
            return rejected;
        }

        var secret = Totp.GenerateSecret();
        await users.SetTotpPendingAsync(who.User.Id, secret, ct).ConfigureAwait(false);
        if (who.Kind == AdminSessionKinds.Session)
        {
            if (SessionCookies.ReadNamed(http, SessionCookies.ReenrollCookieName) is { } previous)
            {
                await sessions.DeleteAsync(previous, ct).ConfigureAwait(false);
            }

            var reenrollId = await sessions.CreateAsync(who.User.Id, ReenrollKind, Options.ReenrollLifetime, ct).ConfigureAwait(false);
            SessionCookies.SetNamed(http, settings, SessionCookies.ReenrollCookieName, reenrollId, Options.ReenrollLifetime);
        }

        return Results.Ok(new { secret, uri = Totp.BuildUri(Options.Issuer, who.User.LoginId, secret) });
    }

    public async Task<IResult> TotpCompleteAsync(HttpContext http, CodeRequest request, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (Options.TwoFactor == TwoFactorMode.Disabled)
        {
            return Error(StatusCodes.Status403Forbidden, "two-factor-disabled");
        }

        if (await ResolveForEnrollmentAsync(http, ct).ConfigureAwait(false) is not { } who)
        {
            return LoginRequired();
        }

        if (who.User.IsLocked(now))
        {
            return Error(StatusCodes.Status423Locked, "locked");
        }

        string? reenrollId = null;
        if (who.Kind == AdminSessionKinds.Session)
        {
            // 再登録は、直前の「開始」（パスワードの再確認つき）から 5 分以内だけ
            reenrollId = SessionCookies.ReadNamed(http, SessionCookies.ReenrollCookieName);
            if (reenrollId is null
                || await sessions.FindAsync(reenrollId, ct).ConfigureAwait(false) is not { Kind: ReenrollKind } reenroll
                || reenroll.UserId != who.User.Id)
            {
                return Error(StatusCodes.Status400BadRequest, "enrollment-restart-required");
            }
        }

        if (await users.GetTotpPendingAsync(who.User.Id, ct).ConfigureAwait(false) is not { } secret)
        {
            return Error(StatusCodes.Status400BadRequest, "enrollment-begin-required");
        }

        var verified = Totp.Verify(secret, request.Code, now.UtcDateTime);
        if (!verified.Verified)
        {
            await users.RecordFailureAsync(who.User.Id, Options.LockoutThreshold, Options.Lockout, ct).ConfigureAwait(false);
            await audit.WriteAsync(http, AuditActions.PasswordTotpEnrollFailed, false, who.User.LoginId).ConfigureAwait(false);
            return Error(StatusCodes.Status400BadRequest, "totp-code-mismatch");
        }

        // 登録し直すと前の復旧コードは消える。復旧コードは、ここで 1 度だけ見せる
        var codes = RecoveryCode.Generate();
        await users.EnableTotpAsync(who.User.Id, secret, verified.TimeStep, codes.Select(RecoveryCode.Hash).ToList(), ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordTotpEnrolled, true, who.User.LoginId).ConfigureAwait(false);
        if (reenrollId is not null)
        {
            await sessions.DeleteAsync(reenrollId, ct).ConfigureAwait(false);
            SessionCookies.ClearNamed(http, settings, SessionCookies.ReenrollCookieName);
        }

        // 「必須で未登録」の途中（Pending）から来た人は、ここでログインが完了する
        if (who.Kind == AdminSessionKinds.Pending)
        {
            await sessions.DeleteAsync(who.SessionId, ct).ConfigureAwait(false);
            await StartSessionAsync(http, who.User, SessionVia.Password, ct).ConfigureAwait(false);
        }

        return Results.Ok(new { recoveryCodes = codes });
    }

    public async Task<IResult> TotpDisableAsync(HttpContext http, PasswordRequest request, CancellationToken ct)
    {
        if (await CurrentUserAsync(http, ct).ConfigureAwait(false) is not { } me)
        {
            return LoginRequired();
        }

        // 必須では自分で解除できない
        if (Options.TwoFactor == TwoFactorMode.Required)
        {
            return Error(StatusCodes.Status403Forbidden, "two-factor-required");
        }

        if (await ReconfirmAsync(me.User, request.Password, AuditActions.PasswordTotpDisableFailed, http, ct).ConfigureAwait(false) is { } rejected)
        {
            return rejected;
        }

        await users.DisableTotpAsync(me.User.Id, ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordTotpDisabled, true, me.User.LoginId).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>登録できるのは、ログイン済みの人、または「必須で、まだ登録していない」途中（Pending）の人だけ（登録済みの人の鍵を差し替えさせない）。</summary>
    private async Task<PasswordCaller?> ResolveForEnrollmentAsync(HttpContext http, CancellationToken ct)
    {
        if (SessionCookies.Read(http) is { } sessionId
            && await sessions.FindAsync(sessionId, ct).ConfigureAwait(false) is { Kind: AdminSessionKinds.Session } session
            && await users.FindByIdAsync(session.UserId, ct).ConfigureAwait(false) is { IsDisabled: false } user)
        {
            return new PasswordCaller(user, sessionId, AdminSessionKinds.Session);
        }

        if (Options.TwoFactor == TwoFactorMode.Required
            && await ResolvePendingAsync(http, ct).ConfigureAwait(false) is { } pending
            && !pending.User.TotpEnabled)
        {
            return pending;
        }

        return null;
    }

    // ---- セッション（端末）-------------------------------------------------------------

    public async Task<IResult> ListSessionsAsync(HttpContext http, CancellationToken ct)
    {
        if (CurrentOf(http) is not { } me)
        {
            return LoginRequired();
        }

        var current = sessions.HandleOf(me.SessionId);
        var list = await sessions.ListForUserAsync(me.UserId, ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            sessions = list.Select(s => new
            {
                s.Handle,
                s.CreatedAt,
                s.ExpiresAt,
                s.IpAddress,
                s.UserAgent,
                s.Via,
                current = s.Handle == current,
            }),
        });
    }

    public async Task<IResult> RevokeSessionAsync(HttpContext http, string handle, CancellationToken ct)
    {
        if (CurrentOf(http) is not { } me)
        {
            return LoginRequired();
        }

        var revoked = await sessions.DeleteByHandleAsync(me.UserId, handle, ct).ConfigureAwait(false);
        if (revoked)
        {
            await audit.WriteAsync(http, AuditActions.PasswordSessionRevoked, true, me.LoginId).ConfigureAwait(false);
        }

        return revoked ? Results.NoContent() : Error(StatusCodes.Status404NotFound, "not-found");
    }

    // ---- 管理者の管理（一覧・追加（招待）・無効化・招待の出し直し）---------------------

    public async Task<IResult> ListUsersAsync(CancellationToken ct)
    {
        var pending = (await invitations.ListPendingAdminUserIdsAsync(ct).ConfigureAwait(false)).ToHashSet();
        var now = time.GetUtcNow();
        var list = await users.ListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            users = list.Select(u => new
            {
                u.Id,
                u.LoginId,
                u.Role,
                u.IsDisabled,
                u.TotpEnabled,
                u.LastLoginAt,
                locked = u.IsLocked(now),
                invitationPending = pending.Contains(u.Id),
            }),
        });
    }

    /// <summary>管理者を追加する。パスワードは作る人が決めない。招待のトークンを 1 度だけ返し、本人が自分でパスワードを決める（メールは送らない。URL を手で渡す）。</summary>
    public async Task<IResult> InviteNewAsync(HttpContext http, InviteRequest request, CancellationToken ct)
    {
        if (CurrentOf(http) is not { } me)
        {
            return LoginRequired();
        }

        if (PasswordPolicy.ValidateLoginId(request.LoginId) is { } loginIdError)
        {
            return Error(StatusCodes.Status400BadRequest, loginIdError);
        }

        // 誰にも渡さない推測できない値のハッシュ（資格情報ではない。招待を受けるまで、パスワードでは入れない）
        var unknowable = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var user = await users.CreateAsync(request.LoginId!.Trim(), Hasher.Hash(unknowable), AdminRoleNames.Administrator, "ja", ct).ConfigureAwait(false);
        if (user is null)
        {
            // 同じログイン ID が既にある（Pleasanter のログインで入った人も含む）。パスワードを持たせたいなら、一覧の「招待を出し直す」を使う
            return Error(StatusCodes.Status409Conflict, "login-id-exists");
        }

        var invitation = await IssueInvitationAsync(user.Id, me.UserId, ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordUserInvited, true, me.LoginId, user.LoginId).ConfigureAwait(false);
        return Results.Created($"/auth/password/users/{user.Id}", new { user.Id, user.LoginId, invitation });
    }

    /// <summary>招待を出し直す。前の招待は失効する。新しいパスワードを決めさせる入口でもある（忘れた人・Pleasanter のログインで入った人にパスワードを持たせる）。</summary>
    public async Task<IResult> ReinviteAsync(HttpContext http, Guid id, CancellationToken ct)
    {
        if (CurrentOf(http) is not { } me)
        {
            return LoginRequired();
        }

        if (await users.FindByIdAsync(id, ct).ConfigureAwait(false) is not { } target)
        {
            return Error(StatusCodes.Status404NotFound, "not-found");
        }

        if (target.IsDisabled)
        {
            return Error(StatusCodes.Status409Conflict, "user-disabled");
        }

        var invitation = await IssueInvitationAsync(target.Id, me.UserId, ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordUserInvited, true, me.LoginId, target.LoginId).ConfigureAwait(false);
        return Results.Ok(new { target.Id, target.LoginId, invitation });
    }

    private async Task<object> IssueInvitationAsync(Guid userId, Guid createdBy, CancellationToken ct)
    {
        var token = InvitationToken.Create();
        var expires = time.GetUtcNow() + Options.InvitationLifetime;
        await invitations.ReplaceAsync(
            new AdminInvitation(Guid.NewGuid(), userId, InvitationToken.Hash(token, trim: false), expires, CreatedBy: createdBy), ct).ConfigureAwait(false);
        return new { token, expiresAt = expires };
    }

    /// <summary>招待を受けて、パスワードを決める。使い切り・期限つき。受け取ると、その人の既存のセッションをすべて失効させる。</summary>
    public async Task<IResult> AcceptInvitationAsync(HttpContext http, AcceptInvitationRequest request, CancellationToken ct)
    {
        var token = request.Token?.Trim();
        if (!InvitationToken.LooksValid(token))
        {
            return Error(StatusCodes.Status400BadRequest, "invitation-invalid");
        }

        var invitation = await invitations.FindByTokenHashAsync(InvitationToken.Hash(token!, trim: true), ct).ConfigureAwait(false);
        var user = invitation is null ? null : await users.FindByIdAsync(invitation.AdminUserId, ct).ConfigureAwait(false);
        if (invitation is null || user is null || invitation.UsedAt is not null || invitation.ExpiresAt <= time.GetUtcNow() || user.IsDisabled)
        {
            await audit.WriteAsync(http, AuditActions.PasswordInvitationFailed, false, detail: "invalid-or-expired").ConfigureAwait(false);
            return Error(StatusCodes.Status400BadRequest, "invitation-invalid");
        }

        if (PasswordPolicy.Validate(user.LoginId, request.Password) is { } passwordError)
        {
            return Error(StatusCodes.Status400BadRequest, passwordError);
        }

        if (!await invitations.TryConsumeAsync(invitation.InvitationId, ct).ConfigureAwait(false))
        {
            return Error(StatusCodes.Status400BadRequest, "invitation-invalid");
        }

        await users.SetPasswordHashAsync(user.Id, Hasher.Hash(request.Password!), ct).ConfigureAwait(false);
        await sessions.DeleteForUserAsync(user.Id, null, ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordInvitationAccepted, true, user.LoginId).ConfigureAwait(false);
        return Results.Ok(new { user.LoginId });
    }

    public async Task<IResult> SetDisabledAsync(HttpContext http, Guid id, bool disabled, CancellationToken ct)
    {
        if (CurrentOf(http) is not { } me)
        {
            return LoginRequired();
        }

        if (disabled && id == me.UserId)
        {
            return Error(StatusCodes.Status409Conflict, "cannot-disable-self");
        }

        var target = await users.FindByIdAsync(id, ct).ConfigureAwait(false);
        if (target is null)
        {
            return Error(StatusCodes.Status404NotFound, "not-found");
        }

        var result = await users.SetDisabledAsync(id, disabled, ct).ConfigureAwait(false);
        if (result == AdminChangeResult.NotFound)
        {
            return Error(StatusCodes.Status404NotFound, "not-found");
        }

        if (result == AdminChangeResult.LastAdministrator)
        {
            return Error(StatusCodes.Status409Conflict, "last-administrator");
        }

        if (disabled)
        {
            // 止めた人は、すぐに入れなくする（セッションを失効・未使用の招待を取り消す）
            await sessions.DeleteForUserAsync(id, null, ct).ConfigureAwait(false);
            await invitations.RevokeUnusedAsync(id, ct).ConfigureAwait(false);
        }

        await audit.WriteAsync(http, disabled ? AuditActions.PasswordUserDisabled : AuditActions.PasswordUserEnabled, true, me.LoginId, target.LoginId).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>締め出し（ログインの失敗の続き）を解く。</summary>
    public async Task<IResult> UnlockAsync(HttpContext http, Guid id, CancellationToken ct)
    {
        if (CurrentOf(http) is not { } me)
        {
            return LoginRequired();
        }

        if (await users.FindByIdAsync(id, ct).ConfigureAwait(false) is not { } target)
        {
            return Error(StatusCodes.Status404NotFound, "not-found");
        }

        await users.RecordSuccessAsync(id, ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordUserUnlocked, true, me.LoginId, target.LoginId).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>ほかの管理者の 2 要素（TOTP）を解除する（認証アプリと復旧コードを失くした人の救済）。自分では使えない（自分の解除は、パスワードの再確認つきの入口）。その人のセッションは失効する。</summary>
    public async Task<IResult> ResetTotpAsync(HttpContext http, Guid id, CancellationToken ct)
    {
        if (CurrentOf(http) is not { } me)
        {
            return LoginRequired();
        }

        if (id == me.UserId)
        {
            return Error(StatusCodes.Status409Conflict, "cannot-reset-self");
        }

        if (await users.FindByIdAsync(id, ct).ConfigureAwait(false) is not { } target)
        {
            return Error(StatusCodes.Status404NotFound, "not-found");
        }

        await users.DisableTotpAsync(id, ct).ConfigureAwait(false);
        await sessions.DeleteForUserAsync(id, null, ct).ConfigureAwait(false);
        await audit.WriteAsync(http, AuditActions.PasswordTotpReset, true, me.LoginId, target.LoginId).ConfigureAwait(false);
        return Results.NoContent();
    }
}
