using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>認証の操作を監査ログ（<c>Core_AuditLogs</c>）へ残す。書けなくても本処理は止めない。cookie・トークンは渡さない。</summary>
internal sealed class AuditWriter(IAuditLogStore store, TimeProvider time, ILogger<AuditWriter> logger)
{
    public Task WriteAsync(HttpContext http, string action, bool succeeded, string? loginId = null, string? detail = null) =>
        WriteJsonAsync(http, action, succeeded, loginId, detail is null ? null : System.Text.Json.JsonSerializer.Serialize(new { detail }));

    /// <summary>構造のある詳細（JSON）つき。書き込みの監査（操作・対象・変更前後・結果）が使う。<b>秘密（API キー・クッキー）を入れない。</b></summary>
    public Task WriteDetailAsync(
        HttpContext http, string action, bool succeeded, string? loginId, object detail, int? statusCode = null, string? targetType = null, string? targetId = null) =>
        WriteJsonAsync(http, action, succeeded, loginId, System.Text.Json.JsonSerializer.Serialize(detail), statusCode, targetType, targetId);

    private async Task WriteJsonAsync(
        HttpContext http, string action, bool succeeded, string? loginId, string? detailJson, int? statusCode = null, string? targetType = null, string? targetId = null)
    {
        try
        {
            await store.WriteAsync(
                new AuditEntry(
                    time.GetUtcNow(),
                    action,
                    succeeded,
                    StatusCode: statusCode,
                    ActorLoginId: loginId,
                    TargetType: targetType,
                    TargetId: targetId,
                    DetailJson: detailJson,
                    IpAddress: http.Connection.RemoteIpAddress?.ToString()),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to write the audit log ({Action}).", action);
        }
    }
}
