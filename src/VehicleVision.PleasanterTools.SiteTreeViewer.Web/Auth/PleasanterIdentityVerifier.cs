using System.Net;
using VehicleVision.PleasanterTools.SessionLink;
using PleasanterSsoOptions = VehicleVision.PleasanterTools.Core.Web.PleasanterSsoOptions;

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

    /// <summary>許可した組織・グループ（<see cref="PleasanterSsoOptions.AllowedDeptIds"/>・<c>AllowedGroupIds</c>）に所属しているかを確かめる。</summary>
    Task<PleasanterMembershipVerdict> CheckMembershipAsync(
        IEnumerable<string> cookieHeaders, int tenantId, VerifiedPleasanterUser identity, IPAddress? trustedClientIp, CancellationToken cancellationToken);
}

/// <summary>
/// SessionLink（<c>PleasanterSsoClient</c>）による本人確認。環境変数の設定（Core.Web の <see cref="PleasanterSsoOptions"/>）を、
/// SessionLink の設定へ写す変換は <see cref="ToSessionLinkOptions"/> の 1 か所だけ。
/// </summary>
internal sealed class SessionLinkIdentityVerifier : IPleasanterIdentityVerifier, IDisposable
{
    /// <summary>
    /// SessionLink が転送しない Cookie。Core.Web の既定の転送の指定には入っているが、認証には要らないので写さない
    /// （<c>Pleasanter_SessionGuid</c> は、SessionLink の規則で、認証の確認にも書き込みにも転送しない）。
    /// </summary>
    internal const string UnforwardedCookieName = "Pleasanter_SessionGuid";

    private readonly PleasanterSsoOptions _options;
    private readonly PleasanterSsoClient? _client;
    private readonly LoginPolicyRules _rules;
    private readonly LoginPolicyRules? _loginPolicy;
    private readonly int? _privilegedTenantId;
    private readonly string[] _privilegedUsers;
    private readonly bool _tenantManagerOrLoginPolicy;

    public SessionLinkIdentityVerifier(PleasanterSsoOptions options)
        : this(options, null)
    {
    }

    /// <param name="handler">テスト用の差し替え（Pleasanter への HTTP の代役）。</param>
    internal SessionLinkIdentityVerifier(PleasanterSsoOptions options, HttpMessageHandler? handler,
        LoginPolicyRules? loginPolicy = null, int? privilegedTenantId = null, string[]? privilegedUsers = null,
        bool tenantManagerOrLoginPolicy = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _rules = ToRules(options);
        _loginPolicy = loginPolicy;
        _privilegedTenantId = privilegedTenantId;
        _privilegedUsers = privilegedUsers ?? [];
        _tenantManagerOrLoginPolicy = tenantManagerOrLoginPolicy;
        // 無効のときは、接続先が無いので、クライアントを作らない（呼ばれても何も問い合わせない）
        _client = options.Enabled && options.InternalBaseUrl is not null ? new PleasanterSsoClient(ToSessionLinkOptions(options), handler) : null;
    }

    /// <summary>
    /// 設定の写し。<b>写せないもの</b>: ① Cookie の名前の前方一致の指定は、完全一致の名前と、その分割（<c>C1</c>…）になる。
    /// ② <c>Pleasanter_SessionGuid</c> は転送しない。③ 問い合わせ全体の時間切れは、本人確認と所属の確認のそれぞれに掛かる。
    /// ④ ログイン・ログアウトの URL、未登録の利用者の扱い、再検証の間隔、ボタンの文言は、本アプリの画面・結び付けの設定で、写す先が無い。
    /// </summary>
    internal static SessionLink.PleasanterSsoOptions ToSessionLinkOptions(PleasanterSsoOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var names = options.CookieNamePrefixes
            .Where(name => !string.Equals(name, UnforwardedCookieName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var baseUrl = options.InternalBaseUrl ?? throw new InvalidOperationException("The internal Pleasanter URL is not set.");
        return new SessionLink.PleasanterSsoOptions
        {
            BaseUrl = baseUrl,
            CookieName = names.Length > 0 ? names[0] : ".AspNetCore.Cookies",
            AdditionalCookieNames = names.Length > 1 ? names[1..] : [],
            Timeout = options.Timeout,
            // Core.Web も http を許していた（内部 URL は運用者が決める）。写すと http のときだけ許す
            AllowInternalHttp = string.Equals(baseUrl.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase),
            // 200 でも JSON ではない応答と、TenantId の無い応答を拒否する（Core.Web と同じ厳格さ）
            StrictVerification = true,
        };
    }

    /// <summary>許可する組織・グループの ID を、ログイン規則へ。どちらかに該当すれば許可、どれにも該当しなければ拒否（現在の挙動と同じ）。</summary>
    internal static LoginPolicyRules ToRules(PleasanterSsoOptions options) => new()
    {
        Departments = options.AllowedDeptIds.ToDictionary(id => id, _ => LoginPolicyEffect.Allow),
        Groups = options.AllowedGroupIds.ToDictionary(id => id, _ => LoginPolicyEffect.Allow),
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

        var privileged = _privilegedTenantId == tenantId && identity.TenantId == tenantId
            && _privilegedUsers.Contains(identity.LoginId, StringComparer.Ordinal);
        var loginPolicy = privileged || _tenantManagerOrLoginPolicy && identity.TenantManager == true ? null : _loginPolicy;
        if (!_options.HasMembershipRestriction && loginPolicy is null)
        {
            return new(PleasanterMembershipStatus.Allowed, "ok");
        }

        // 本人確認の結果（同じ Cookie）を再利用する。本人・テナントが一致しなければ SessionLink が Failed にする
        var session = new SessionResult(SessionCheck.Verified, identity.UserId, identity.LoginId, identity.TenantId) { DeptId = identity.DeptId };
        var membership = await _client.GetMembershipAsync(
            cookieHeaders, tenantId, session, MembershipScope.DepartmentId | MembershipScope.Groups,
            trustedClientIp, cancellationToken).ConfigureAwait(false);
        if (membership.Status is not MembershipCheck.Found || membership.Membership is not { } found)
        {
            // 所属を取れなかったときも、拒否側（現在の挙動と同じ）
            return new(PleasanterMembershipStatus.Unavailable, "membership-" + (membership.Status switch
            {
                MembershipCheck.NotLoggedIn => "not-logged-in",
                MembershipCheck.ApiUnavailable => "api-unavailable",
                _ => "failed",
            }));
        }

        if (_options.HasMembershipRestriction && !LoginPolicyEvaluator.Evaluate(_rules, identity.UserId, found).Allowed)
        {
            return new(PleasanterMembershipStatus.Denied, "membership-not-allowed");
        }

        return loginPolicy is null || LoginPolicyEvaluator.Evaluate(loginPolicy, identity.UserId, found).Allowed
            ? new(PleasanterMembershipStatus.Allowed, "ok")
            : new(PleasanterMembershipStatus.Denied, "login-policy-denied");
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
