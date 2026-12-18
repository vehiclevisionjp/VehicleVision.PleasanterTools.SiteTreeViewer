using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SessionLink;
using PleasanterSsoOptions = VehicleVision.PleasanterTools.Core.Web.PleasanterSsoOptions;
using PleasanterSsoSettingKeys = VehicleVision.PleasanterTools.Core.Web.PleasanterSsoSettingKeys;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>
/// 認証（第 2 段階、Issue #3）の設定。環境変数の名前は <c>SITETREEVIEWER_*</c>。
/// <b>認証を無効にできるのは、localhost だけに待ち受けるとき（開発用）だけ。</b>
/// </summary>
public sealed record AuthSettings
{
    public const string Prefix = "SITETREEVIEWER_";

    public const string EnabledSetting = Prefix + "AUTH_ENABLED";
    public const string SessionHoursSetting = Prefix + "AUTH_SESSION_HOURS";
    public const string AllowedHostsSetting = Prefix + "ALLOWED_HOSTS";
    public const string PublicBaseUrlSetting = Prefix + "PUBLIC_BASEURL";
    public const string PathBaseSetting = Prefix + "PATH_BASE";
    public const string ForwardedProxyNetworksSetting = Prefix + "FORWARDED_PROXY_NETWORKS";
    public const string AllowInsecureTransportSetting = Prefix + "ALLOW_INSECURE_TRANSPORT";

    /// <summary>本アプリの cookie の名前の接頭辞。Pleasanter へは転送しない（<see cref="PleasanterSsoOptions"/> が除く）。</summary>
    public const string OwnCookiePrefix = "sitetreeviewer";

    public const string SessionCookieName = OwnCookiePrefix + "_session";

    public const int DefaultSessionHours = 8;
    public const int MaximumSessionHours = 168;

    /// <summary>認証を有効にするか。</summary>
    public bool Enabled { get; init; }

    /// <summary>セッションの寿命（延長しない）。</summary>
    public TimeSpan SessionLifetime { get; init; } = TimeSpan.FromHours(DefaultSessionHours);

    /// <summary>公開する <c>Host</c> の許可リスト。空なら localhost 系だけ。</summary>
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    /// <summary>利用者のブラウザから見た、本アプリの URL（<c>https://host/sitetree</c> のようにパスを含めてよい）。</summary>
    public Uri? PublicBaseUrl { get; init; }

    /// <summary>リバースプロキシ配下のパス（<c>/sitetree</c>）。</summary>
    public PathBaseOptions PathBase { get; init; } = PathBaseOptions.Root;

    /// <summary>転送ヘッダ（<c>X-Forwarded-*</c>）を信頼するプロキシのネットワーク。</summary>
    public IReadOnlyList<IPNetwork> ProxyNetworks { get; init; } = [];

    /// <summary>HTTPS の検査を緩める（<b>危険</b>。HTTPS の終端を、プロキシの外へ出さない構成でだけ）。</summary>
    public TransportSecurityOptions Transport { get; init; } = new(false);

    /// <summary>Pleasanter のログイン（方式 1）。</summary>
    public PleasanterSsoOptions Pleasanter { get; init; } = new(OwnCookiePrefix, AdminRoleNames);

    /// <summary>Pleasanter SSO の所属制限に加えて評価する権限ツリー。</summary>
    public LoginPolicyRules? PleasanterLoginPolicy { get; init; }
    public bool PleasanterTenantManagerOrLoginPolicy { get; init; }
    public int? PleasanterPrivilegedTenantId { get; init; }
    public string[] PleasanterPrivilegedUsers { get; init; } = [];

    /// <summary>アプリ専用の管理者アカウント（方式 2。パスワード・TOTP・復旧コード・パスキー・招待）。</summary>
    public PasswordAuthOptions Password { get; init; } = new();

    /// <summary>localhost の外から届く構成か（起動時に決まる。<see cref="Validate"/> の前に設定する）。</summary>
    public bool Exposed { get; init; }

    /// <summary>SAML（方式 3）。IdP が証明するのは「その人が誰か」だけ。認可は本アプリの管理者の登録で行う。</summary>
    public SamlOptions Saml { get; init; } = new(ViewerRoleName);

    /// <summary>SAML の自動登録（JIT）を許可する所属を表す属性（クレーム）の名前。<see cref="SamlAllowedValues"/> と対で指定する。</summary>
    public string SamlAllowedClaim { get; init; } = string.Empty;

    /// <summary>SAML の自動登録を許可する所属の値。応答の <see cref="SamlAllowedClaim"/> がこのどれかを含むときだけ登録する。</summary>
    public IReadOnlyList<string> SamlAllowedValues { get; init; } = [];

    /// <summary>有効な方式が 1 つ以上あるか。</summary>
    public bool AnyMethodEnabled => Pleasanter.Enabled || Password.Enabled || Saml.Enabled;

    /// <summary>公開の経路で使う（Host の許可リスト・公開 URL）設定があるか。</summary>
    public bool HasPublicHosts => AllowedHosts.Count > 0;

    private const string AdminRoleNames = "Administrator";

    /// <summary>SAML の自動登録で付ける役割。<b>管理者（Administrator）は指定できない</b>（Core の決定 U8）。</summary>
    public const string ViewerRoleName = "Viewer";

    public const string SamlAllowedClaimSetting = Prefix + "SAML_ALLOWEDCLAIM";
    public const string SamlAllowedValuesSetting = Prefix + "SAML_ALLOWEDVALUES";

    /// <summary>設定を読む。読めない値は <see cref="InvalidOperationException"/>。</summary>
    public static AuthSettings FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string? Get(string name) => configuration[name];

        var enabled = ParseBool(Get(EnabledSetting), EnabledSetting);
        var hours = DefaultSessionHours;
        if (!string.IsNullOrWhiteSpace(Get(SessionHoursSetting)))
        {
            if (!int.TryParse(Get(SessionHoursSetting), NumberStyles.None, CultureInfo.InvariantCulture, out hours)
                || hours is < 1 or > MaximumSessionHours)
            {
                throw new InvalidOperationException($"{SessionHoursSetting} must be an integer from 1 to {MaximumSessionHours}.");
            }
        }

        Uri? publicBase = null;
        var publicText = Get(PublicBaseUrlSetting)?.Trim();
        if (!string.IsNullOrEmpty(publicText))
        {
            if (!Uri.TryCreate(publicText, UriKind.Absolute, out publicBase)
                || (publicBase.Scheme != Uri.UriSchemeHttps && publicBase.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(publicBase.Query) || !string.IsNullOrEmpty(publicBase.Fragment)
                || !string.IsNullOrEmpty(publicBase.UserInfo))
            {
                throw new InvalidOperationException(
                    $"{PublicBaseUrlSetting} must be an absolute http(s) URL without query, fragment or credentials.");
            }
        }

        return new AuthSettings
        {
            Enabled = enabled,
            SessionLifetime = TimeSpan.FromHours(hours),
            AllowedHosts = HostAllowList.Parse(Get(AllowedHostsSetting), AllowedHostsSetting),
            PublicBaseUrl = publicBase,
            PathBase = PathBaseOptions.Parse(Get(PathBaseSetting), PathBaseSetting),
            ProxyNetworks = global::VehicleVision.PleasanterTools.Core.Web.ForwardedProxyNetworks.Parse(Get(ForwardedProxyNetworksSetting), ForwardedProxyNetworksSetting),
            Transport = TransportSecurityOptions.FromConfiguration(configuration, AllowInsecureTransportSetting),
            Pleasanter = PleasanterSsoOptions.FromValues(
                Get, new PleasanterSsoSettingKeys(Prefix), OwnCookiePrefix, [AdminRoleNames], AdminRoleNames),
            PleasanterLoginPolicy = configuration.GetSection("PleasanterSso:LoginPolicy")
                .Get<LoginPolicyRules>(o => o.ErrorOnUnknownConfiguration = true),
            PleasanterTenantManagerOrLoginPolicy = configuration.GetValue<bool>("PleasanterSso:TenantManagerOrLoginPolicy"),
            PleasanterPrivilegedTenantId = configuration.GetValue<int?>("PleasanterSso:PrivilegedTenantId"),
            PleasanterPrivilegedUsers = configuration.GetSection("PleasanterSso:PrivilegedUsers").Get<string[]>() ?? [],
            Password = PasswordAuthOptions.FromConfiguration(configuration),
            Saml = SamlOptions.FromValues(Get, new SamlSettingKeys(Prefix), [ViewerRoleName], ViewerRoleName),
            SamlAllowedClaim = Get(SamlAllowedClaimSetting)?.Trim() ?? string.Empty,
            SamlAllowedValues = (Get(SamlAllowedValuesSetting) ?? string.Empty)
                .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        };
    }

    /// <summary>
    /// 起動の検査。<b>安全側に倒す</b>: 満たさない設定は、警告ではなく起動の失敗にする。返すのは、運用者へ見せる英語の文言（秘密は含めない）。
    /// </summary>
    /// <param name="listenUrls">待ち受ける URL。</param>
    /// <param name="pleasanterTenantId">Pleasanter の読み取りに設定したテナント（<c>SITETREEVIEWER_PLEASANTER_TENANT_ID</c>）。</param>
    public IReadOnlyList<string> Validate(IReadOnlyList<string> listenUrls, int? pleasanterTenantId)
    {
        ArgumentNullException.ThrowIfNull(listenUrls);
        var errors = new List<string>();
        var loopbackOnly = ListenUrls.IsLoopbackOnly(listenUrls);
        var exposed = !loopbackOnly || HasPublicHosts;

        if (!Enabled && exposed)
        {
            errors.Add(
                $"Authentication is disabled but the app is reachable beyond localhost (listening on a non-loopback address or {AllowedHostsSetting} is set). "
                + $"Set {EnabledSetting}=true and enable a sign-in method. Authentication can be disabled only when listening on localhost only.");
        }

        if (Enabled && !AnyMethodEnabled)
        {
            errors.Add($"{EnabledSetting}=true requires at least one sign-in method (for example {Prefix}PLEASANTERSSO_ENABLED=true or {Prefix}SAML_ENABLED=true or {PasswordAuthOptions.EnabledSetting}=true).");
        }

        if (Saml.Enabled)
        {
            if (!Enabled)
            {
                errors.Add($"{Prefix}SAML_ENABLED=true requires {EnabledSetting}=true.");
            }

            if (PublicBaseUrl is null)
            {
                errors.Add($"{Prefix}SAML_ENABLED=true requires {PublicBaseUrlSetting} (the assertion consumer service URL is built from it; the request's Host header is not trusted).");
            }

            if (Saml.UnknownUser == SamlUnknownUserPolicy.Register
                && (SamlAllowedClaim.Length == 0 || SamlAllowedValues.Count == 0))
            {
                errors.Add(
                    $"{Prefix}SAML_UNKNOWNUSER=Register requires {SamlAllowedClaimSetting} and {SamlAllowedValuesSetting} "
                    + "(auto-registration is allowed only for the members of the listed groups or departments).");
            }

            if (Saml.UnknownUser != SamlUnknownUserPolicy.Register && (SamlAllowedClaim.Length > 0 || SamlAllowedValues.Count > 0))
            {
                errors.Add($"{SamlAllowedClaimSetting} and {SamlAllowedValuesSetting} are used only with {Prefix}SAML_UNKNOWNUSER=Register.");
            }
        }

        if (exposed)
        {
            if (!loopbackOnly && AllowedHosts.Count == 0)
            {
                errors.Add($"Listening on a non-loopback address requires {AllowedHostsSetting} (the host names clients use).");
            }

            if (PublicBaseUrl is null)
            {
                errors.Add($"{PublicBaseUrlSetting} is required when the app is reachable beyond localhost (it is used for redirects and the same-origin check).");
            }
            else if (AllowedHosts.Count > 0
                && !AllowedHosts.Contains(PublicBaseUrl.Host.ToLowerInvariant(), StringComparer.OrdinalIgnoreCase)
                && !AllowedHosts.Contains("[" + PublicBaseUrl.Host.Trim('[', ']').ToLowerInvariant() + "]", StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"The host of {PublicBaseUrlSetting} must be listed in {AllowedHostsSetting}.");
            }

            if (!Transport.AllowInsecure)
            {
                var tlsAtKestrel = ListenUrls.AllHttps(listenUrls);
                var tlsAtProxy = ProxyNetworks.Count > 0 && PublicBaseUrl?.Scheme == Uri.UriSchemeHttps;
                if (!tlsAtKestrel && !tlsAtProxy)
                {
                    errors.Add(
                        "HTTPS is required beyond localhost. Either listen on https URLs, or terminate TLS at a reverse proxy and set "
                        + $"{ForwardedProxyNetworksSetting} (the proxy's network) and an https {PublicBaseUrlSetting}. "
                        + $"({AllowInsecureTransportSetting}=true skips this check; do not use it in production.)");
                }
            }
        }

        if (Pleasanter.Enabled && pleasanterTenantId is null)
        {
            errors.Add($"{Prefix}PLEASANTERSSO_ENABLED=true requires {PleasanterOptions.TenantSetting} (only one tenant is supported; the signed-in user must be a tenant administrator of it).");
        }

        errors.AddRange(Password.Validate(exposed));
        if (!Enabled && Password.Enabled)
        {
            errors.Add($"{PasswordAuthOptions.EnabledSetting}=true requires {EnabledSetting}=true.");
        }

        return errors;
    }

    /// <summary>SAML の ACS・メタデータ・SLO の URL を作る基点（公開 URL。サブパスは重ねない）。</summary>
    public string SamlPublicUrl(string path) =>
        (PathBase.ComposePublicUrl(PublicBaseUrl?.ToString()) ?? throw new InvalidOperationException($"{PublicBaseUrlSetting} is not set.")).TrimEnd('/') + path;

    private static bool ParseBool(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return bool.TryParse(value.Trim(), out var parsed)
            ? parsed
            : throw new InvalidOperationException($"{name} must be true or false.");
    }
}
