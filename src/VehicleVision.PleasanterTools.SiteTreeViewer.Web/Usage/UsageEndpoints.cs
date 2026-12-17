using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Usage;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Usage;

/// <summary>
/// 利用者の使用状況（Issue #94）の API。<b>読み取りだけ</b>（SELECT のみ）。読む列は使用状況・所属・名前に限り、秘密の列は読まない。
/// 個人の行動の情報になるため、<b>認証が有効なときだけ</b>登録する（<c>Program.cs</c>）。<c>/api</c> の関門と、テナントの許可の内側。
/// </summary>
internal static class UsageEndpoints
{
    public const int DefaultRecentDays = 30;
    public const int DefaultLongDays = 90;

    public static RouteGroupBuilder MapUsage(this RouteGroupBuilder api)
    {
        api.MapGet("/usage/users", async (string? recent, string? @long, IPleasanterReader reader, IUserUsageReader usage, CancellationToken ct) =>
        {
            if (!TryDays(recent, DefaultRecentDays, out var recentDays) || !TryDays(@long, DefaultLongDays, out var longDays))
            {
                return Results.BadRequest(new { error = "The days must be an integer between 1 and " + UserUsageBuilder.MaxDays + "." });
            }

            var rows = await usage.GetUserUsagesAsync(ct).ConfigureAwait(false);
            var depts = await reader.GetDeptsAsync(ct).ConfigureAwait(false);
            return Results.Ok(UserUsageBuilder.Build(rows, depts, DateTime.Now, recentDays, longDays));
        });

        return api;
    }

    private static bool TryDays(string? text, int fallback, out int days)
    {
        if (string.IsNullOrEmpty(text))
        {
            days = fallback;
            return true;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out days) && days is >= 1 and <= UserUsageBuilder.MaxDays;
    }
}
