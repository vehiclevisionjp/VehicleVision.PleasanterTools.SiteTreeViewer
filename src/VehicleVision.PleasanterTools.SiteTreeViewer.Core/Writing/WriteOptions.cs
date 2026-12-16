namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>
/// 書き込み機能（Issue #29・#33）の設定。<b>既定は無効</b>で、無効のあいだは、書き込みの画面・API を一切出さず、既存の動作を変えない。
/// 変更は Pleasanter の Web API 経由で行う（DB は読み取り専用のまま）。
/// </summary>
/// <param name="Enabled">書き込みを有効にするか。</param>
/// <param name="OperatorLoginId">操作用の Pleasanter 利用者のログイン ID。方式 1 以外のログインでは、この利用者の API キー（DB の <c>Users.ApiKey</c>）で書く。</param>
/// <param name="BaseUrl">Pleasanter の URL（アプリのサーバーから届く、API の呼び先）。未指定なら、方式 1 の内部 URL を使う。</param>
/// <param name="AllowInsecureHttp">ループバック以外の http を許す（検証用の環境だけ。既定は無効）。</param>
public sealed record WriteOptions(bool Enabled, string? OperatorLoginId, string? BaseUrl, bool AllowInsecureHttp)
{
    public const string EnabledSetting = "SITETREEVIEWER_WRITE_ENABLED";
    public const string OperatorLoginIdSetting = "SITETREEVIEWER_WRITE_OPERATOR_LOGINID";
    public const string BaseUrlSetting = "SITETREEVIEWER_WRITE_PLEASANTER_BASEURL";
    public const string AllowInsecureHttpSetting = "SITETREEVIEWER_WRITE_ALLOW_INSECURE_HTTP";

    /// <summary>書き込みを使わない設定（既定）。</summary>
    public static WriteOptions Disabled { get; } = new(false, null, null, false);

    /// <summary>設定値から作る。読めない値は <see cref="InvalidOperationException"/>。</summary>
    public static WriteOptions FromSettings(Func<string, string?> get)
    {
        ArgumentNullException.ThrowIfNull(get);
        return new WriteOptions(
            ParseBool(get(EnabledSetting), EnabledSetting),
            NullIfBlank(get(OperatorLoginIdSetting)),
            NullIfBlank(get(BaseUrlSetting)),
            ParseBool(get(AllowInsecureHttpSetting), AllowInsecureHttpSetting));
    }

    /// <summary>
    /// 起動時の検査。矛盾があれば、運用者向けの文言（英語。値は含めない）を返す。無効なら常に空。
    /// </summary>
    /// <param name="environment">認証の設定から得た前提。</param>
    public IReadOnlyList<string> Validate(WriteEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (!Enabled)
        {
            return [];
        }

        var errors = new List<string>();
        if (!environment.AuthEnabled)
        {
            errors.Add($"{EnabledSetting}=true requires authentication to be enabled (writing is never open without a signed-in administrator).");
        }

        if (!environment.AnySignInEnabled && environment.AuthEnabled)
        {
            errors.Add($"{EnabledSetting}=true requires at least one sign-in method.");
        }

        var baseUrl = EffectiveBaseUrl(environment);
        if (baseUrl is null)
        {
            errors.Add($"{EnabledSetting}=true requires the Pleasanter URL. Set {BaseUrlSetting} (or the internal base URL of the Pleasanter sign-in).");
        }
        else if (!IsUsableBaseUrl(baseUrl, AllowInsecureHttp))
        {
            errors.Add($"{BaseUrlSetting} must be an absolute https URL without credentials, query or fragment (http is allowed only for loopback, or with {AllowInsecureHttpSetting}=true for a test environment).");
        }

        if (OperatorLoginId is null && environment.OtherSignInEnabled)
        {
            // 専用アカウント・SAML のログインは Pleasanter の利用者ではないので、書き込みの資格情報が無い
            errors.Add($"{EnabledSetting}=true with a sign-in method other than the Pleasanter login requires {OperatorLoginIdSetting} (the login id of the Pleasanter user whose API key is used for writing).");
        }

        if (OperatorLoginId is { } login && (login.Length > 256 || login.Any(char.IsControl)))
        {
            errors.Add($"{OperatorLoginIdSetting} is not a valid login id.");
        }

        return errors;
    }

    /// <summary>API の呼び先。<see cref="BaseUrl"/> を優先し、無ければ方式 1 の内部 URL。</summary>
    public string? EffectiveBaseUrl(WriteEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return BaseUrl ?? environment.PleasanterInternalBaseUrl;
    }

    /// <summary>DotNetClient が受け付ける URL か（https。http はループバック、または検証用の許可だけ。資格情報・クエリ・フラグメントなし）。</summary>
    public static bool IsUsableBaseUrl(string baseUrl, bool allowInsecureHttp)
    {
        try
        {
            new DotNetClient.PleasanterOptions { BaseUrl = baseUrl, ApiKey = "x", AllowInsecureHttp = allowInsecureHttp }.Validate();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool ParseBool(string? value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? false
            : bool.TryParse(value, out var parsed)
                ? parsed
                : throw new InvalidOperationException($"The value of {name} must be true or false.");
}

/// <summary>書き込みの検査が見る、認証まわりの前提（Web の設定から作る）。</summary>
/// <param name="AuthEnabled">認証が有効か。</param>
/// <param name="PleasanterSignInEnabled">方式 1（Pleasanter のログイン）が有効か。</param>
/// <param name="OtherSignInEnabled">方式 2（専用アカウント）または方式 3（SAML）が有効か。</param>
/// <param name="PleasanterInternalBaseUrl">方式 1 の内部 URL（Pleasanter の呼び先）。</param>
public sealed record WriteEnvironment(bool AuthEnabled, bool PleasanterSignInEnabled, bool OtherSignInEnabled, string? PleasanterInternalBaseUrl)
{
    public bool AnySignInEnabled => PleasanterSignInEnabled || OtherSignInEnabled;
}
