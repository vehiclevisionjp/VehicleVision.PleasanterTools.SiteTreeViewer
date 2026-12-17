using System.Security.Cryptography;
using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>Pleasanter のログインの結果。理由は運用者向けの短い印（画面へは出さない）。</summary>
internal enum PleasanterSignInOutcome
{
    SignedIn,

    /// <summary>Pleasanter にログインしていない（cookie が無い・無効）。</summary>
    NotLoggedIn,

    /// <summary>本人だが、テナント管理者ではない（ほか、無効・別のテナントなど）。</summary>
    Forbidden,

    /// <summary>確かめられなかった（Pleasanter・DB に届かない）。<b>成功とは決して扱わない。</b></summary>
    Unavailable,
}

internal sealed record PleasanterSignInResult(PleasanterSignInOutcome Outcome, string Reason);

/// <summary>
/// 方式 1: Pleasanter のログイン。<b>Pleasanter にログイン済みの、設定したテナントのテナント管理者だけ</b>を通す。
/// </summary>
/// <remarks>
/// <para>
/// 本人は、ブラウザが持つ Pleasanter の cookie を転送して Pleasanter に決めさせる（<see cref="IPleasanterIdentityVerifier"/>。実体は SessionLink。
/// 他人の ID を渡す入口は無い）。<b>cookie は検証のために 1 回転送するだけで、保存もログ出力もしない。</b>
/// </para>
/// <para>
/// テナント管理者かどうかは、本人確認と同じ <c>api/users/get</c> の応答の <c>TenantManager</c> で決める
/// （<b><c>true</c> のときだけ</b>管理者。応答に無い・<c>false</c> は管理者ではない）。別のテナントは拒否する。
/// 無効な利用者は、Pleasanter が <c>api/users/get</c> に答えないので、本人確認の時点で通らない。
/// 判定は<b>入るとき</b>と<b>一定間隔の再検証</b>で行い、Pleasanter でのログアウト・別人への入れ替わり・管理者の取り消しを、本アプリへ反映する。
/// </para>
/// </remarks>
internal sealed class PleasanterSignIn(
    AuthSettings settings,
    PleasanterOptions pleasanter,
    IPleasanterIdentityVerifier verifier,
    IAdminUserStore users,
    IAdminSessionStore sessions,
    AuditWriter audit,
    TimeProvider time,
    ILogger<PleasanterSignIn> logger)
{
    private static readonly PasswordHasher Hasher = new();

    public async Task<PleasanterSignInResult> SignInAsync(HttpContext http, CancellationToken cancellationToken)
    {
        var options = settings.Pleasanter;
        if (!options.Enabled)
        {
            return new(PleasanterSignInOutcome.Unavailable, "disabled");
        }

        var verification = await verifier.VerifyAsync(http.Request.Headers.Cookie, http.Connection.RemoteIpAddress, cancellationToken).ConfigureAwait(false);
        switch (verification.Status)
        {
            case PleasanterVerificationStatus.Unauthenticated:
                // まだログインしていないだけ（画面は待つ間これを繰り返す）。記録しない
                return new(PleasanterSignInOutcome.NotLoggedIn, verification.Reason);
            case PleasanterVerificationStatus.UpstreamError:
                logger.LogWarning("Pleasanter sign-in could not be verified ({Reason}).", verification.Reason);
                await audit.WriteAsync(http, AuditActions.PleasanterRejected, false, detail: "upstream:" + verification.Reason).ConfigureAwait(false);
                return new(PleasanterSignInOutcome.Unavailable, verification.Reason);
        }

        var identity = verification.Identity!;
        var verdict = await JudgeAsync(http, identity, cancellationToken).ConfigureAwait(false);
        if (verdict.Outcome != PleasanterSignInOutcome.SignedIn)
        {
            await Reject(http, verdict.Outcome == PleasanterSignInOutcome.Forbidden ? identity.LoginId : null, verdict.Reason).ConfigureAwait(false);
            return verdict;
        }

        // 本アプリの管理者へ結び付ける（ログイン ID で突き合わせる。居なければ作る。作るのは、テナント管理者だと確かめた後だけ）
        var loginId = identity.LoginId.Trim();
        var found = await users.FindForLoginAsync(loginId, cancellationToken).ConfigureAwait(false);
        var user = found?.User;
        var registered = false;
        if (user is null)
        {
            // 誰にも渡さない推測できない値（パスワードでは入れない）
            var unknowable = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            user = await users.CreateAsync(loginId, Hasher.Hash(unknowable), AdminRoleNames.Administrator, "ja", cancellationToken)
                .ConfigureAwait(false);
            if (user is null)
            {
                // 同時に同じ人が来て、先に作られた
                user = (await users.FindForLoginAsync(loginId, cancellationToken).ConfigureAwait(false))?.User;
            }
            else
            {
                registered = true;
            }
        }

        if (user is null || user.IsDisabled)
        {
            await Reject(http, loginId, "app-account-disabled").ConfigureAwait(false);
            return new(PleasanterSignInOutcome.Forbidden, "app-account-disabled");
        }

        // ログインし直したら、前のセッションは使えない
        if (SessionCookies.Read(http) is { } previous)
        {
            await sessions.DeleteAsync(previous, cancellationToken).ConfigureAwait(false);
        }

        var now = time.GetUtcNow();
        var sessionId = await sessions.CreateWithViaAsync(
            user.Id,
            AdminSessionKinds.Session,
            settings.SessionLifetime,
            SessionVia.Pleasanter,
            cancellationToken,
            http.Connection.RemoteIpAddress?.ToString(),
            Truncate(http.Request.Headers.UserAgent.ToString(), 512),
            new SessionSso(Pleasanter: new PleasanterSsoKeys(identity.TenantId, identity.UserId, now))).ConfigureAwait(false);
        SessionCookies.Set(http, settings, sessionId);
        await users.RecordSuccessAsync(user.Id, cancellationToken).ConfigureAwait(false);

        if (registered)
        {
            await audit.WriteAsync(http, AuditActions.PleasanterRegistered, true, user.LoginId).ConfigureAwait(false);
        }

        await audit.WriteAsync(http, AuditActions.PleasanterSignIn, true, user.LoginId).ConfigureAwait(false);
        logger.LogInformation("A Pleasanter tenant administrator signed in (Pleasanter user {UserId}).", identity.UserId);
        return new(PleasanterSignInOutcome.SignedIn, "ok");
    }

    /// <summary>Pleasanter のログインで入ったセッションを、一定間隔で確かめ直す。</summary>
    /// <returns><c>true</c> なら通す。<c>false</c> のときは、<paramref name="unavailable"/> で「確かめられなかった」かどうかを返す。</returns>
    public async Task<(bool Valid, bool Unavailable)> RevalidateAsync(
        HttpContext http, string sessionId, AdminSession session, CancellationToken cancellationToken)
    {
        if (session.Pleasanter is not { } keys)
        {
            return (!settings.RequirePleasanterSso, false);
        }

        var options = settings.Pleasanter;
        if (!options.Enabled)
        {
            // 確かめる手段が無いセッションは残さない
            logger.LogInformation("The Pleasanter sign-in was disabled; ending sessions created with it.");
            return (false, false);
        }

        var now = time.GetUtcNow();
        if (!settings.RequirePleasanterSso && now - keys.VerifiedAt < options.RevalidateInterval)
        {
            return (true, false);
        }

        var verification = await verifier.VerifyAsync(http.Request.Headers.Cookie, http.Connection.RemoteIpAddress, cancellationToken).ConfigureAwait(false);
        switch (verification.Status)
        {
            case PleasanterVerificationStatus.Authenticated
                when verification.Identity is { } identity && identity.TenantId == keys.TenantId && identity.UserId == keys.UserId:
                var verdict = await JudgeAsync(http, identity, cancellationToken).ConfigureAwait(false);
                if (verdict.Outcome == PleasanterSignInOutcome.SignedIn)
                {
                    if (!settings.RequirePleasanterSso)
                    {
                        await sessions.TouchPleasanterVerifiedAsync(sessionId, now, cancellationToken).ConfigureAwait(false);
                    }
                    return (true, false);
                }

                logger.LogInformation("The Pleasanter user is no longer an administrator; ending the session ({Reason}).", verdict.Reason);
                return (false, verdict.Outcome == PleasanterSignInOutcome.Unavailable);
            case PleasanterVerificationStatus.Authenticated:
                logger.LogWarning("A different Pleasanter user is signed in now; ending the session.");
                return (false, false);
            case PleasanterVerificationStatus.UpstreamError:
                logger.LogWarning("Pleasanter could not be asked again; ending the session ({Reason}).", verification.Reason);
                return (false, true);
            default:
                logger.LogInformation("The Pleasanter sign-in ended; ending the session ({Reason}).", verification.Reason);
                return (false, false);
        }
    }

    /// <summary>本人が、設定したテナントのテナント管理者で、許可した所属に入っているか。</summary>
    private async Task<PleasanterSignInResult> JudgeAsync(HttpContext http, VerifiedPleasanterUser identity, CancellationToken cancellationToken)
    {
        if (pleasanter.TenantId is not { } tenant || identity.TenantId != tenant)
        {
            return new(PleasanterSignInOutcome.Forbidden, "tenant-mismatch");
        }

        // true のときだけ管理者（null・false は拒否。安全側）
        if (identity.TenantManager != true)
        {
            return new(PleasanterSignInOutcome.Forbidden, "not-tenant-manager");
        }

        if (settings.Pleasanter.HasMembershipRestriction)
        {
            var membership = await verifier.CheckMembershipAsync(http.Request.Headers.Cookie, tenant, identity, http.Connection.RemoteIpAddress, cancellationToken)
                .ConfigureAwait(false);
            switch (membership.Status)
            {
                case PleasanterMembershipStatus.Denied:
                    return new(PleasanterSignInOutcome.Forbidden, membership.Reason);
                case PleasanterMembershipStatus.Unavailable:
                    logger.LogWarning("The Pleasanter membership could not be checked ({Reason}).", membership.Reason);
                    return new(PleasanterSignInOutcome.Unavailable, membership.Reason);
            }
        }

        return new(PleasanterSignInOutcome.SignedIn, "ok");
    }

    private async Task Reject(HttpContext http, string? loginId, string reason)
    {
        logger.LogWarning("A Pleasanter sign-in was rejected ({Reason}; login id {LoginId}).", LogText.Safe(reason), LogText.Safe(loginId));
        await audit.WriteAsync(http, AuditActions.PleasanterRejected, false, loginId, reason).ConfigureAwait(false);
    }

    private static string? Truncate(string value, int max) =>
        value.Length == 0 ? null : value.Length <= max ? value : value[..max];
}
