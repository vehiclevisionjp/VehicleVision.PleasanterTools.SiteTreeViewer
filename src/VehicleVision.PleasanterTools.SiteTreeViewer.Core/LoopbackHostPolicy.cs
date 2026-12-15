namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>
/// localhost にだけ待ち受けている時、ブラウザの <c>Host</c> が localhost 系でない要求（DNS リバインディングなど）を断るための判定。
/// 権限の構造を見せるアプリなので、認証が入るまでは、外の名前で到達できないようにする。
/// </summary>
public static class LoopbackHostPolicy
{
    public static bool IsAllowed(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader))
        {
            return false;
        }

        var host = hostHeader.Trim();
        if (host.StartsWith('['))
        {
            var end = host.IndexOf(']', StringComparison.Ordinal);
            host = end < 0 ? host : host[..(end + 1)];
        }
        else
        {
            var colon = host.IndexOf(':', StringComparison.Ordinal);
            host = colon < 0 ? host : host[..colon];
        }

        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host == "127.0.0.1"
            || host == "[::1]";
    }
}
