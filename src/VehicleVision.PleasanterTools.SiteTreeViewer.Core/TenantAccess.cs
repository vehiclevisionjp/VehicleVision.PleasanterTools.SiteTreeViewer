namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>テナントの選び方の結果。</summary>
public enum TenantChoiceStatus
{
    /// <summary>決まった（<see cref="TenantChoice.TenantId"/> が <c>null</c> なら、テナントで絞らない。開発用だけ）。</summary>
    Ok,

    /// <summary>テナントの指定が数値でない。</summary>
    Invalid,

    /// <summary>見てよいテナントではない。</summary>
    Forbidden,
}

public readonly record struct TenantChoice(TenantChoiceStatus Status, int? TenantId);

/// <summary>
/// 複数テナントの切り替えで、<b>見てよいテナントの範囲</b>を決める（Issue #9）。安全側（見せない）に倒す。方針は <c>_documents/利用者のアクセスと逆引き.md</c>。
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>方式 1（Pleasanter のログイン）: 設定したテナント（<see cref="PleasanterOptions.TenantId"/>）だけ。入るときに、そのテナントのテナント管理者かを確かめている。<b>切り替えない</b>。</item>
/// <item>方式 2・3（アプリ専用の管理者・SAML）: Pleasanter のテナントに属さない。<see cref="PleasanterOptions.TenantIds"/>（なければ <see cref="PleasanterOptions.TenantId"/>）に明示されたテナントだけ。何も指定しなければ、起動しない。</item>
/// <item>認証なし（localhost だけ。開発用）: 指定があればそれだけ。なければ、すべて。</item>
/// </list>
/// </remarks>
public static class TenantAccess
{
    /// <summary>見てよいテナント。<c>null</c> は、制限なし（認証なしで、何も指定しない開発用だけ）。</summary>
    public static IReadOnlyList<int>? Allowed(PleasanterOptions options, bool authEnabled, bool viaPleasanter)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (authEnabled && viaPleasanter)
        {
            return options.TenantId is { } only ? [only] : [];
        }

        if (options.TenantIds is { Count: > 0 } list)
        {
            return list;
        }

        if (options.TenantId is { } one)
        {
            return [one];
        }

        return authEnabled ? [] : null;
    }

    /// <summary>起動の検査。認証が有効なのに、見てよいテナントが 1 つも決まっていなければ、エラーの文言（英語・運用者向け）を返す。</summary>
    public static string? StartupError(PleasanterOptions options, bool authEnabled)
    {
        ArgumentNullException.ThrowIfNull(options);
        return authEnabled && options.TenantId is null && options.TenantIds is not { Count: > 0 }
            ? $"Authentication is enabled, so the tenants that may be shown must be set explicitly. Set {PleasanterOptions.TenantSetting} (one tenant) or {PleasanterOptions.TenantsSetting} (several tenants, comma separated)."
            : null;
    }

    /// <summary>要求されたテナント（なければ既定）が、見てよいものかを確かめて決める。</summary>
    public static TenantChoice Resolve(PleasanterOptions options, IReadOnlyList<int>? allowed, string? requested)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.IsNullOrWhiteSpace(requested))
        {
            if (!int.TryParse(requested, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
            {
                return new TenantChoice(TenantChoiceStatus.Invalid, null);
            }

            return allowed is null || allowed.Contains(id)
                ? new TenantChoice(TenantChoiceStatus.Ok, id)
                : new TenantChoice(TenantChoiceStatus.Forbidden, null);
        }

        if (options.TenantId is { } preferred && (allowed is null || allowed.Contains(preferred)))
        {
            return new TenantChoice(TenantChoiceStatus.Ok, preferred);
        }

        if (allowed is null)
        {
            return new TenantChoice(TenantChoiceStatus.Ok, null);
        }

        return allowed.Count > 0
            ? new TenantChoice(TenantChoiceStatus.Ok, allowed[0])
            : new TenantChoice(TenantChoiceStatus.Forbidden, null);
    }
}
