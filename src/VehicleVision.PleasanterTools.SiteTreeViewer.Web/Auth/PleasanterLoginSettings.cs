using System.Collections.Immutable;
using System.Globalization;
using VehicleVision.PleasanterTools.SessionLink;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>
/// Pleasanter のログイン（方式 1）の設定。環境変数は <c>SITETREEVIEWER_PLEASANTERSSO_*</c>。
/// 本人確認の項目（<c>INTERNALBASEURL</c>・<c>COOKIENAMES</c>・<c>TIMEOUTSECONDS</c>）は SessionLink の
/// <see cref="PleasanterSsoOptions.FromValues(Func{string, string?}, string, string?)"/> で読み、管理画面の項目
/// （<c>ENABLED</c>・<c>LOGINURL</c>・<c>BUTTONLABEL</c>・<c>REVALIDATEMINUTES</c>・<c>ALLOWEDDEPTIDS</c>・<c>ALLOWEDGROUPIDS</c>）は
/// 本アプリで読む（SessionLink は管理画面の項目を読まない）。
/// </summary>
public sealed record PleasanterLoginSettings
{
    public const string SettingPrefix = "PLEASANTERSSO_";
    public const string EnabledKeySuffix = SettingPrefix + "ENABLED";
    public const string LoginUrlKeySuffix = SettingPrefix + "LOGINURL";
    public const string ButtonLabelKeySuffix = SettingPrefix + "BUTTONLABEL";
    public const string RevalidateMinutesKeySuffix = SettingPrefix + "REVALIDATEMINUTES";
    public const string AllowedDeptIdsKeySuffix = SettingPrefix + "ALLOWEDDEPTIDS";
    public const string AllowedGroupIdsKeySuffix = SettingPrefix + "ALLOWEDGROUPIDS";

    public const int DefaultRevalidateMinutes = 5;
    public const int MinimumRevalidateMinutes = 1;
    public const int MaximumRevalidateMinutes = 60;

    /// <summary>問い合わせの待ち時間の既定（秒）。SessionLink の既定（10 秒）ではなく、従来どおり 5 秒にする。</summary>
    public const int DefaultTimeoutSeconds = 5;

    /// <summary>転送しない Cookie。従来の既定の転送の指定に入っていたが、認証には要らない（SessionLink の規則でも転送しない）。</summary>
    internal const string UnforwardedCookieName = "Pleasanter_SessionGuid";

    public bool Enabled { get; init; }

    /// <summary>サーバから Pleasanter への URL。設定が無ければ <c>null</c>。</summary>
    public Uri? InternalBaseUrl { get; init; }

    /// <summary>ブラウザから見た Pleasanter のログイン URL（<c>/</c> で始まるパス、または絶対 URL）。</summary>
    public string LoginUrl { get; init; } = string.Empty;

    public string ButtonLabel { get; init; } = string.Empty;

    public TimeSpan RevalidateInterval { get; init; } = TimeSpan.FromMinutes(DefaultRevalidateMinutes);

    public ImmutableArray<int> AllowedDeptIds { get; init; } = [];

    public ImmutableArray<int> AllowedGroupIds { get; init; } = [];

    public bool HasMembershipRestriction => !AllowedDeptIds.IsDefaultOrEmpty || !AllowedGroupIds.IsDefaultOrEmpty;

    /// <summary>SessionLink の本人確認の設定。接続先（<see cref="InternalBaseUrl"/>）が無ければ <c>null</c>。</summary>
    public PleasanterSsoOptions? Verification { get; init; }

    /// <summary>設定の値から読む。誤りは <see cref="InvalidOperationException"/>（無効のときも、値の誤記は拒否する）。</summary>
    /// <param name="valueOf">環境変数名から値を返す関数。</param>
    /// <param name="prefix">環境変数の接頭辞（末尾の下線を含む。例: <c>SITETREEVIEWER_</c>）。</param>
    /// <param name="ownCookiePrefix">本アプリの Cookie の接頭辞。重なる Cookie の名前の指定は拒否する。</param>
    public static PleasanterLoginSettings FromValues(Func<string, string?> valueOf, string prefix, string ownCookiePrefix)
    {
        ArgumentNullException.ThrowIfNull(valueOf);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownCookiePrefix);

        string Value(string suffix) => valueOf(prefix + suffix)?.Trim() ?? string.Empty;
        var keys = new PleasanterSsoOptionKeys(prefix);

        var enabledKey = prefix + EnabledKeySuffix;
        var loginUrlKey = prefix + LoginUrlKeySuffix;
        var enabled = ParseBoolean(Value(EnabledKeySuffix), enabledKey);
        var loginUrl = Value(LoginUrlKeySuffix);
        var baseUrlText = valueOf(keys.InternalBaseUrlKey)?.Trim() ?? string.Empty;
        var revalidateMinutes = ParseInteger(
            Value(RevalidateMinutesKeySuffix), prefix + RevalidateMinutesKeySuffix,
            DefaultRevalidateMinutes, MinimumRevalidateMinutes, MaximumRevalidateMinutes);
        var allowedDepts = ParseAllowedIds(Value(AllowedDeptIdsKeySuffix), prefix + AllowedDeptIdsKeySuffix);
        var allowedGroups = ParseAllowedIds(Value(AllowedGroupIdsKeySuffix), prefix + AllowedGroupIdsKeySuffix);
        if (loginUrl.Length > 0)
        {
            ValidateBrowserUrl(loginUrl, loginUrlKey);
        }

        if (enabled && baseUrlText.Length == 0)
        {
            throw Required(enabledKey, keys.InternalBaseUrlKey);
        }

        if (enabled && loginUrl.Length == 0)
        {
            throw Required(enabledKey, loginUrlKey);
        }

        // SessionLink に渡すのは、本人確認の項目だけ（SessionLink が読む他の鍵は、本アプリには無いので渡さない）。
        // 接続先が無いときは、他の項目の誤記を調べるためだけに、仮の接続先を渡して結果を捨てる。
        var hasBaseUrl = baseUrlText.Length > 0;
        string? SessionLinkValue(string key)
        {
            if (key == keys.InternalBaseUrlKey)
            {
                return hasBaseUrl ? baseUrlText : "https://pleasanter.invalid/";
            }

            if (key == keys.AllowInternalHttpKey)
            {
                // 従来は、内部の URL が http でもそのまま受け付けた。設定を変えずに済むよう、http のときは許可する
                return baseUrlText.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "true" : null;
            }

            if (key == keys.TimeoutSecondsKey)
            {
                return valueOf(key) is { } timeout && !string.IsNullOrWhiteSpace(timeout)
                    ? timeout
                    : DefaultTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
            }

            return key == keys.CookieNamesKey ? valueOf(key) : null;
        }

        PleasanterSsoOptions verification;
        try
        {
            verification = PleasanterSsoOptions.FromValues(SessionLinkValue, prefix, ownCookiePrefix);
        }
        catch (PleasanterSsoSettingException exception)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }

        var names = new[] { verification.CookieName }.Concat(verification.AdditionalCookieNames)
            .Where(name => !string.Equals(name, UnforwardedCookieName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        verification = verification with
        {
            CookieName = names.Length > 0 ? names[0] : PleasanterSsoOptions.DefaultCookieName,
            AdditionalCookieNames = names.Length > 1 ? names[1..] : [],
            // 200 でも JSON ではない応答と、TenantId の無い応答を拒否する（従来と同じ厳格さ）
            StrictVerification = true,
        };

        return new PleasanterLoginSettings
        {
            Enabled = enabled,
            InternalBaseUrl = hasBaseUrl ? verification.BaseUrl : null,
            LoginUrl = loginUrl,
            ButtonLabel = Value(ButtonLabelKeySuffix),
            RevalidateInterval = TimeSpan.FromMinutes(revalidateMinutes),
            AllowedDeptIds = allowedDepts,
            AllowedGroupIds = allowedGroups,
            Verification = hasBaseUrl ? verification : null,
        };
    }

    private static InvalidOperationException Required(string enabledKey, string key) =>
        new($"{enabledKey}=true requires {key}.");

    private static void ValidateBrowserUrl(string value, string key)
    {
        if (value.StartsWith('/'))
        {
            if (value.StartsWith("//", StringComparison.Ordinal)
                || value.StartsWith("/\\", StringComparison.Ordinal)
                || value.Any(char.IsControl))
            {
                throw BrowserUrlInvalid(key);
            }

            return;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw BrowserUrlInvalid(key);
        }
    }

    private static InvalidOperationException BrowserUrlInvalid(string key) =>
        new($"{key} must be a same-host path starting with / or an absolute http(s) URL.");

    private static ImmutableArray<int> ParseAllowedIds(string raw, string key)
    {
        if (raw.Length == 0)
        {
            return [];
        }

        var parts = raw.Split([',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (raw.Length > 1024 || parts.Length is 0 or > 64)
        {
            throw new InvalidOperationException($"{key} must list at most 64 positive IDs in at most 1024 characters.");
        }

        var ids = ImmutableArray.CreateBuilder<int>();
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                throw new InvalidOperationException($"{key} must be positive IDs separated by commas or line breaks.");
            }

            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids.ToImmutable();
    }

    private static bool ParseBoolean(string value, string key)
    {
        if (value.Length == 0)
        {
            return false;
        }

        return bool.TryParse(value, out var parsed)
            ? parsed
            : throw new InvalidOperationException($"{key} must be true or false.");
    }

    private static int ParseInteger(string value, string key, int defaultValue, int minimum, int maximum)
    {
        if (value.Length == 0)
        {
            return defaultValue;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < minimum || parsed > maximum)
        {
            throw new InvalidOperationException($"{key} must be an integer from {minimum} to {maximum}.");
        }

        return parsed;
    }
}
