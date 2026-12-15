namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>ログ・監査へ出す文字列を安全にする（制御文字を落とし、長さを切る）。cookie・トークン・パスワードは、そもそも渡さない。</summary>
internal static class LogText
{
    private const int MaxLength = 64;

    public static string Safe(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "(none)";
        }

        var cleaned = string.Concat(value.Where(c => !char.IsControl(c)));
        if (cleaned.Length == 0)
        {
            return "(control-only)";
        }

        return cleaned.Length <= MaxLength ? cleaned : cleaned[..MaxLength] + "...(truncated)";
    }
}
