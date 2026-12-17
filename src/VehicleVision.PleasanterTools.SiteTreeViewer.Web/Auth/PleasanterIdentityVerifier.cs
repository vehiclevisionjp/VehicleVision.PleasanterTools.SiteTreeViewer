using System.Net;
using VehicleVision.PleasanterTools.SessionLink;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>Pleasanter に聞いた本人の結果の種類。</summary>
internal enum PleasanterVerificationStatus
{
    /// <summary>Pleasanter にログインしている。</summary>
    Authenticated,

    /// <summary>Pleasanter にログインしていない。</summary>
    Unauthenticated,

    /// <summary>確かめられなかった（接続できない・API の利用禁止・想定外の応答）。<b>成功とは決して扱わない。</b></summary>
    UpstreamError,
}

/// <summary>
/// Pleasanter が返した本人。<paramref name="TenantManager"/> は <c>true</c> のときだけ管理者として扱う
/// （<c>null</c>＝応答に無い、と <c>false</c> は管理者ではない）。
/// </summary>
internal sealed record VerifiedPleasanterUser(int TenantId, int UserId, string LoginId, bool? TenantManager, int? DeptId = null);

/// <param name="Reason">監査ログ・運用のログに残す短い理由（英小文字とハイフン）。<b>画面へは出さない。</b></param>
internal sealed record PleasanterVerification(PleasanterVerificationStatus Status, VerifiedPleasanterUser? Identity = null, string Reason = "")
{
    public static PleasanterVerification Unauthenticated(string reason) => new(PleasanterVerificationStatus.Unauthenticated, Reason: reason);

    public static PleasanterVerification Error(string reason) => new(PleasanterVerificationStatus.UpstreamError, Reason: reason);

    public static PleasanterVerification Admin(int tenantId = 1, int userId = 2, string loginId = "stv-admin", bool? tenantManager = true) =>
        new(PleasanterVerificationStatus.Authenticated, new VerifiedPleasanterUser(tenantId, userId, loginId, tenantManager));
}

/// <summary>許可する組織・グループの確認の結果。</summary>
internal enum PleasanterMembershipStatus
{
    Allowed,

    /// <summary>本人だが、許可した組織・グループに所属していない。</summary>
    Denied,

    /// <summary>所属を取れなかった。<b>拒否として扱う</b>（成功とは決して扱わない）。</summary>
    Unavailable,
}

internal sealed record PleasanterMembershipVerdict(PleasanterMembershipStatus Status, string Reason);

/// <summary>
/// 方式 1 の本人確認の差し替え口。実装は SessionLink の <c>PleasanterSsoClient</c> を包む
/// （<see cref="SessionLinkIdentityVerifier"/>）。テストでは偽物に差し替える。
/// </summary>
internal interface IPleasanterIdentityVerifier
{
    /// <summary>Pleasanter へ転送する <c>Cookie</c> ヘッダの値（認証クッキーと分割だけ）。無ければ <c>null</c>。本アプリ自身のクッキーは含めない。</summary>
    string? GetForwardingCookie(IEnumerable<string> cookieHeaders);

    /// <summary>ブラウザの Pleasanter のクッキーを転送し、Pleasanter に本人を聞く。</summary>
    /// <param name="trustedClientIp">信頼できるプロキシ経由で確定した利用者の IP（Pleasanter の IP 制限のため）。</param>
    Task<PleasanterVerification> VerifyAsync(IEnumerable<string> cookieHeaders, IPAddress? trustedClientIp, CancellationToken cancellationToken);

    /// <summary>許可した組織・グループ（<see cref="PleasanterLoginSettings.AllowedDeptIds"/>・<c>AllowedGroupIds</c>）に所属しているかを確かめる。</summary>
    Task<PleasanterMembershipVerdict> CheckMembershipAsync(
        IEnumerable<string> cookieHeaders, int tenantId, VerifiedPleasanterUser identity, IPAddress? trustedClientIp, CancellationToken cancellationToken);
}

/// <summary>
/// SessionLink（<c>PleasanterSsoClient</c>）による本人確認。設定は <see cref="PleasanterLoginSettings"/>
/// （本人確認の項目は、SessionLink の <c>PleasanterSsoOptions</c> をそのまま使う）。
/// </summary>
internal sealed class SessionLinkIdentityVerifier : IPleasanterIdentityVerifier, IDisposable
{
    private readonly PleasanterLoginSettings _settings;
    private readonly PleasanterSsoClient? _client;
    private readonly LoginPolicyRules _rules;

    public SessionLinkIdentityVerifier(PleasanterLoginSettings settings)
        : this(settings, null)
    {
    }

    /// <param name="settings">方式 1 の設定。</param>
    /// <param name="handler">テスト用の差し替え（Pleasanter への HTTP の代役）。</param>
    internal SessionLinkIdentityVerifier(PleasanterLoginSettings settings, HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _rules = ToRules(settings);
        // 無効のときは、接続先が無いので、クライアントを作らない（呼ばれても何も問い合わせない）
        _client = settings.Enabled && settings.Verification is { } verification ? new PleasanterSsoClient(verification, handler) : null;
    }

    /// <summary>許可する組織・グループの ID を、ログイン規則へ。どちらかに該当すれば許可、どれにも該当しなければ拒否（現在の挙動と同じ）。</summary>
    internal static LoginPolicyRules ToRules(PleasanterLoginSettings settings) => new()
    {
        Departments = settings.AllowedDeptIds.ToDictionary(id => id, _ => LoginPolicyEffect.Allow),
        Groups = settings.AllowedGroupIds.ToDictionary(id => id, _ => LoginPolicyEffect.Allow),
    };

    public string? GetForwardingCookie(IEnumerable<string> cookieHeaders) => _client?.GetForwardingCookie(cookieHeaders);

    public async Task<PleasanterVerification> VerifyAsync(IEnumerable<string> cookieHeaders, IPAddress? trustedClientIp, CancellationToken cancellationToken)
    {
        if (_client is null)
        {
            return PleasanterVerification.Error("disabled");
        }

        if (_client.GetForwardingCookie(cookieHeaders) is null)
        {
            // 送るものが無ければ聞くまでもない
            return PleasanterVerification.Unauthenticated("no-cookie");
        }

        var result = await _client.VerifyAsync(cookieHeaders, trustedClientIp, cancellationToken).ConfigureAwait(false);
        return result.Status switch
        {
            SessionCheck.Verified when result.TenantId is { } tenant && !string.IsNullOrWhiteSpace(result.LoginId) =>
                new(PleasanterVerificationStatus.Authenticated, new VerifiedPleasanterUser(tenant, result.UserId, result.LoginId.Trim(), result.TenantManager, result.DeptId)),
            SessionCheck.Verified => PleasanterVerification.Error("invalid-row"),
            // SessionLink 0.6.0 から、未ログインの理由は NoCookie（送る Cookie が無い）・Unauthorized（401）。従来の印へそろえる
            // （判定は Status で行う。NoCookie 以外は、None が来ても従来どおり not-logged-in）
            SessionCheck.NotLoggedIn => PleasanterVerification.Unauthenticated(
                result.FailureReason == SessionFailureReason.NoCookie ? "no-cookie" : "not-logged-in"),
            // API の利用禁止・テナントの無効・IP 制限。成功とは決して扱わない
            SessionCheck.ApiUnavailable => PleasanterVerification.Error("api-unavailable"),
            _ => PleasanterVerification.Error(ReasonOf(result.FailureReason)),
        };
    }

    public async Task<PleasanterMembershipVerdict> CheckMembershipAsync(
        IEnumerable<string> cookieHeaders, int tenantId, VerifiedPleasanterUser identity, IPAddress? trustedClientIp, CancellationToken cancellationToken)
    {
        if (_client is null)
        {
            return new(PleasanterMembershipStatus.Unavailable, "disabled");
        }

        if (!_settings.HasMembershipRestriction)
        {
            return new(PleasanterMembershipStatus.Allowed, "ok");
        }

        // 本人確認の結果（同じ Cookie）を再利用する。本人・テナントが一致しなければ SessionLink が Failed にする
        var session = new SessionResult(SessionCheck.Verified, identity.UserId, identity.LoginId, identity.TenantId) { DeptId = identity.DeptId };
        var outcome = await _client.EvaluateLoginPolicyAsync(cookieHeaders, tenantId, session, _rules, trustedClientIp, cancellationToken).ConfigureAwait(false);
        if (outcome.Membership is not MembershipCheck.Found)
        {
            // 所属を取れなかったときも、拒否側（現在の挙動と同じ）
            return new(PleasanterMembershipStatus.Unavailable, "membership-" + ((outcome.Membership ?? MembershipCheck.Failed) switch
            {
                MembershipCheck.NotLoggedIn => "not-logged-in",
                MembershipCheck.ApiUnavailable => "api-unavailable",
                _ => "failed",
            }));
        }

        return outcome.Allowed
            ? new(PleasanterMembershipStatus.Allowed, "ok")
            : new(PleasanterMembershipStatus.Denied, "membership-not-allowed");
    }

    /// <summary>SessionLink の失敗の理由を、監査ログの理由（英小文字とハイフン）へ。従来の語彙に、できるだけ合わせる。</summary>
    internal static string ReasonOf(SessionFailureReason reason) => reason switch
    {
        SessionFailureReason.Redirect => "redirect",
        SessionFailureReason.NotJson => "not-json",
        SessionFailureReason.UnexpectedStatus => "unexpected-status",
        SessionFailureReason.ResponseTooLarge => "too-large",
        SessionFailureReason.Timeout => "timeout",
        SessionFailureReason.Unreachable => "unreachable",
        SessionFailureReason.UnexpectedShape => "invalid-row",
        SessionFailureReason.NotSingle => "multiple-rows",
        // 0.6.0 の未ログインの理由（NotLoggedIn のときだけ入る）も、同じ印にそろえておく
        SessionFailureReason.NoCookie => "no-cookie",
        SessionFailureReason.Unauthorized => "not-logged-in",
        _ => "failed",
    };

    public void Dispose() => _client?.Dispose();
}
