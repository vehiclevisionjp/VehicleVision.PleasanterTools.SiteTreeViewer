namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>
/// セッション cookie と、状態を変える要求の確認（CSRF）。
/// cookie に載せるのは<b>推測できない 256 bit のセッション ID だけ</b>。中身（利用者・期限）はサーバ側の DB にあり、ログアウト・無効化がその場で効く。
/// <c>HttpOnly</c>・<c>SameSite=Strict</c>・<c>Secure</c>（HTTPS のとき）。<c>Path</c> は本アプリのサブパス（無ければ <c>/</c>）。
/// </summary>
internal static class SessionCookies
{
    public static void Set(HttpContext http, AuthSettings settings, string sessionId) =>
        http.Response.Cookies.Append(AuthSettings.SessionCookieName, sessionId, Options(http, settings, settings.SessionLifetime));

    public static void Clear(HttpContext http, AuthSettings settings) =>
        http.Response.Cookies.Delete(AuthSettings.SessionCookieName, Options(http, settings, null));

    public static string? Read(HttpContext http) =>
        http.Request.Cookies.TryGetValue(AuthSettings.SessionCookieName, out var value) && !string.IsNullOrEmpty(value) ? value : null;

    /// <summary>2 要素の途中（Pending）の cookie。<b>何も通さない</b>（ゲートは Session の種類だけを通す）。</summary>
    public const string PendingCookieName = AuthSettings.OwnCookiePrefix + "_pending";

    /// <summary>2 要素の登録し直しの途中の cookie（5 分）。</summary>
    public const string ReenrollCookieName = AuthSettings.OwnCookiePrefix + "_reenroll";

    public static void SetNamed(HttpContext http, AuthSettings settings, string name, string id, TimeSpan lifetime) =>
        http.Response.Cookies.Append(name, id, Options(http, settings, lifetime));

    public static void ClearNamed(HttpContext http, AuthSettings settings, string name) =>
        http.Response.Cookies.Delete(name, Options(http, settings, null));

    public static string? ReadNamed(HttpContext http, string name) =>
        http.Request.Cookies.TryGetValue(name, out var value) && !string.IsNullOrEmpty(value) ? value : null;

    private static CookieOptions Options(HttpContext http, AuthSettings settings, TimeSpan? lifetime) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = IsSecure(http, settings),
        Path = settings.PathBase.IsConfigured ? settings.PathBase.Value.Value! : "/",
        MaxAge = lifetime,
        IsEssential = true,
    };

    /// <summary>HTTPS の要求か、公開 URL が HTTPS のとき（TLS をプロキシで終端する構成では、要求自体は HTTP で届く）。</summary>
    public static bool IsSecure(HttpContext http, AuthSettings settings) =>
        http.Request.IsHttps || settings.PublicBaseUrl?.Scheme == Uri.UriSchemeHttps;

    /// <summary>
    /// 状態を変える要求が、同じサイトから来たものか（CSRF）。<c>SameSite=Strict</c> に加えて <c>Sec-Fetch-Site</c> と <c>Origin</c> を見る。
    /// どちらも無い要求（curl など）はブラウザ経由ではないので通す（CSRF はブラウザの cookie を悪用するもの）。
    /// </summary>
    public static bool IsSameOrigin(HttpContext http, AuthSettings settings)
    {
        var request = http.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        {
            return true;
        }

        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0 && site is not ("same-origin" or "none"))
        {
            return false;
        }

        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0)
        {
            return true;
        }

        var expected = settings.PublicBaseUrl is { } baseUrl
            ? baseUrl.GetLeftPart(UriPartial.Authority)
            : $"{request.Scheme}://{request.Host}";
        return string.Equals(origin.TrimEnd('/'), expected.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>要求の戻り先（<c>next</c>）を、本アプリの中のパスだけに絞る。外のサイト・ログイン経路・制御文字は <c>null</c>。</summary>
    public static string? SafeNext(string? next)
    {
        if (string.IsNullOrEmpty(next) || next.Length > 512 || !next.StartsWith('/')
            || next.StartsWith("//", StringComparison.Ordinal) || next.Contains('\\', StringComparison.Ordinal)
            || next.Any(char.IsControl))
        {
            return null;
        }

        var path = next.Split('?', '#')[0];
        return path.StartsWith("/auth", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/login", StringComparison.OrdinalIgnoreCase)
            ? null
            : next;
    }
}
