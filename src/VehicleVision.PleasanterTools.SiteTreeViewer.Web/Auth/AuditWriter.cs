using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>認証の操作を監査ログ（<c>Core_AuditLogs</c>）へ残す。書けなくても本処理は止めない。cookie・トークンは渡さない。</summary>
internal sealed class AuditWriter(IAuditLogStore store, TimeProvider time, ILogger<AuditWriter> logger)
{
    public async Task WriteAsync(HttpContext http, string action, bool succeeded, string? loginId = null, string? detail = null)
    {
        try
        {
            await store.WriteAsync(
                new AuditEntry(
                    time.GetUtcNow(),
                    action,
                    succeeded,
                    ActorLoginId: loginId,
                    DetailJson: detail is null ? null : System.Text.Json.JsonSerializer.Serialize(new { detail }),
                    IpAddress: http.Connection.RemoteIpAddress?.ToString()),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to write the audit log ({Action}).", action);
        }
    }
}
