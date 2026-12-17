using VehicleVision.PleasanterTools.SessionLink;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>
/// Pleasanter のログイン（方式 1）の設定。環境変数は <c>SITETREEVIEWER_PLEASANTERSSO_*</c>。
/// 読み取りと検証は、すべて SessionLink が行う（管理画面の項目は <see cref="PleasanterSsoAdminSettings"/>、
/// 本人確認の項目は <see cref="PleasanterSsoOptions"/>）。本アプリは、従来の既定を保つ調整だけを加える。
/// </summary>
/// <param name="Admin">管理画面の項目（有効・ログイン URL・ボタンの文言・再検証の間隔・許可する組織とグループ）。</param>
/// <param name="Verification">本人確認の設定。接続先（<c>INTERNALBASEURL</c>）が無ければ <c>null</c>。</param>
public sealed record PleasanterLoginSettings(PleasanterSsoAdminSettings Admin, PleasanterSsoOptions? Verification)
{
    /// <summary>問い合わせの待ち時間の既定（秒）。SessionLink の既定（10 秒）ではなく、従来どおり 5 秒にする。</summary>
    public const int DefaultTimeoutSeconds = 5;

    private const string AdministratorRole = "Administrator";

    /// <summary>無効で接続先が無いときに、他の項目の誤記を調べるためだけに渡す仮の接続先（結果は捨てる）。</summary>
    private const string PlaceholderBaseUrl = "https://pleasanter.invalid/";

    /// <summary>既定（無効）。</summary>
    public PleasanterLoginSettings()
        : this(new PleasanterSsoAdminSettings(), null)
    {
    }

    public bool Enabled => Admin.Enabled;

    public string LoginUrl => Admin.LoginUrl;

    public string ButtonLabel => Admin.ButtonLabel;

    public TimeSpan RevalidateInterval => Admin.RevalidateInterval;

    public bool HasMembershipRestriction => Admin.HasMembershipRestriction;

    /// <summary>サーバから Pleasanter への URL。設定が無ければ <c>null</c>。</summary>
    public Uri? InternalBaseUrl => Verification?.BaseUrl;

    /// <summary>設定の値から読む。誤りは <see cref="InvalidOperationException"/>（無効のときも、値の誤記は拒否する）。</summary>
    /// <param name="valueOf">環境変数名から値を返す関数。</param>
    /// <param name="prefix">環境変数の接頭辞（末尾の下線を含む。例: <c>SITETREEVIEWER_</c>）。</param>
    /// <param name="ownCookiePrefix">本アプリの Cookie の接頭辞。重なる Cookie の名前の指定は拒否する。</param>
    public static PleasanterLoginSettings FromValues(Func<string, string?> valueOf, string prefix, string ownCookiePrefix)
    {
        ArgumentNullException.ThrowIfNull(valueOf);
        var keys = new PleasanterSsoOptionKeys(prefix);
        var baseUrlText = valueOf(keys.InternalBaseUrlKey)?.Trim() ?? string.Empty;
        var hasBaseUrl = baseUrlText.Length > 0;

        // SessionLink に渡すのは、本アプリが持つ鍵だけ（他の鍵は渡さない）
        string? Verification(string key)
        {
            if (key == keys.InternalBaseUrlKey)
            {
                return hasBaseUrl ? baseUrlText : PlaceholderBaseUrl;
            }

            if (key == keys.AllowInternalHttpKey)
            {
                // 従来は、内部の URL が http でもそのまま受け付けた。設定を変えずに済むよう、http のときは許可する
                return baseUrlText.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "true" : null;
            }

            if (key == keys.TimeoutSecondsKey)
            {
                return string.IsNullOrWhiteSpace(valueOf(key)) ? DefaultTimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) : valueOf(key);
            }

            return key == keys.CookieNamesKey ? valueOf(key) : null;
        }

        try
        {
            var admin = PleasanterSsoAdminSettings.FromValues(valueOf, prefix, [AdministratorRole], AdministratorRole);
            var verification = PleasanterSsoOptions.FromValues(Verification, prefix, ownCookiePrefix) with
            {
                // 200 でも JSON ではない応答と、TenantId の無い応答を拒否する（従来と同じ厳格さ）
                StrictVerification = true,
            };
            return new PleasanterLoginSettings(admin, hasBaseUrl ? verification : null);
        }
        catch (PleasanterSsoSettingException exception)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }
    }
}
