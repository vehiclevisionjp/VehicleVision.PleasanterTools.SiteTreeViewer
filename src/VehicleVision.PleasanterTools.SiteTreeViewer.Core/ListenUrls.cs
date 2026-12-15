namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>
/// 待ち受ける URL（<c>--urls</c> / <c>ASPNETCORE_URLS</c>）が、ループバックだけかを判定する。
/// <b>ワイルドカード（<c>*</c>・<c>+</c>・<c>0.0.0.0</c>・<c>[::]</c>）と、localhost 以外のホスト名はループバックではない。</b>
/// </summary>
public static class ListenUrls
{
    /// <summary>設定値（<c>;</c> 区切り）を URL の一覧にする。</summary>
    public static IReadOnlyList<string> Split(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>すべての URL がループバックだけを指すか。空の一覧は <c>true</c>（既定の待ち受けはループバック）。</summary>
    public static bool IsLoopbackOnly(IEnumerable<string> urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return urls.All(IsLoopback);
    }

    /// <summary>すべての URL が https か。空の一覧は <c>false</c>。</summary>
    public static bool AllHttps(IEnumerable<string> urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        var list = urls.ToList();
        return list.Count > 0 && list.All(url => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsLoopback(string url)
    {
        // Kestrel は「http://*:5000」「http://+:5000」「http://0.0.0.0:5000」「http://[::]:5000」を全インターフェイスへ結ぶ。
        // Uri は「*」「+」を解釈できないので、先に取り除く（ループバックと取り違えない）
        if (url.Contains("://*", StringComparison.Ordinal) || url.Contains("://+", StringComparison.Ordinal))
        {
            return false;
        }

        // unix ソケット（http://unix:/path）はネットワークへ出ない
        if (url.Contains("://unix:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.IsLoopback
            && !uri.Host.Equals("0.0.0.0", StringComparison.Ordinal)
            && !uri.Host.Equals("[::]", StringComparison.Ordinal);
    }
}
