namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>
/// 認証を有効にして、localhost 以外の名前で公開するときの <c>Host</c> の許可リスト（DNS リバインディング・Host ヘッダの偽装の対策）。
/// ポートは見ない。大文字小文字は区別しない。
/// </summary>
public static class HostAllowList
{
    /// <summary>設定値（カンマ区切り）をホスト名の一覧にする。ポート・スキーム・パスを含む値は、設定の誤りとして断る。</summary>
    public static IReadOnlyList<string> Parse(string? value, string settingName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingName);
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var hosts = new List<string>();
        foreach (var part in value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Contains("://", StringComparison.Ordinal) || part.Contains('/', StringComparison.Ordinal)
                || part.Contains('*', StringComparison.Ordinal) || part.Any(char.IsWhiteSpace)
                || (!part.StartsWith('[') && part.Contains(':', StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    $"{settingName} must be a comma-separated list of host names without scheme, port, path or wildcard. Invalid value: {part}");
            }

            hosts.Add(part.ToLowerInvariant());
        }

        return hosts;
    }

    /// <summary>要求の <c>Host</c> が許可リストにあるか。</summary>
    public static bool IsAllowed(string? hostHeader, IReadOnlyCollection<string> allowed)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        var host = HostOnly(hostHeader);
        return host is not null && allowed.Contains(host, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary><c>Host</c> ヘッダからポートを除く。空なら <c>null</c>。</summary>
    public static string? HostOnly(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader))
        {
            return null;
        }

        var host = hostHeader.Trim();
        if (host.StartsWith('['))
        {
            var end = host.IndexOf(']', StringComparison.Ordinal);
            return end < 0 ? host : host[..(end + 1)];
        }

        var colon = host.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? host : host[..colon];
    }
}
