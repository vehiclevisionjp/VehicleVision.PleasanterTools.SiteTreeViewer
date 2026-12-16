using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Writing;

/// <summary>
/// 書き込みの監査ログの詳細。記録するのは、実行者（アプリの管理者・認証の方式）・操作の種類・対象・変更前後・結果・
/// 操作用の利用者のログイン ID。<b>API キー・クッキーの値は記録しない</b>（資格情報は「出どころの名前」だけ）。
/// </summary>
internal static class WriteAuditDetail
{
    public static object Executed(SignedInAdmin admin, WriteCredential credential, string operation, int? tenantId, WritePlan plan, WriteResult result) =>
        new
        {
            operation,
            actor = new { loginId = admin.LoginId, via = admin.Via },
            credential = credential.Kind,
            operatorLoginId = credential.OperatorLoginId,
            tenantId,
            sites = plan.SiteIds,
            summary = plan.Summary,
            changes = plan.Changes,
            digest = plan.Digest(),
            result = new
            {
                succeeded = result.Succeeded,
                failure = result.Failure.ToString(),
                statusCode = result.StatusCode,
                serverMessage = result.ServerMessage,
            },
        };

    public static object Rejected(SignedInAdmin admin, string operation, string reason, WritePlan? plan) =>
        new
        {
            operation,
            actor = new { loginId = admin.LoginId, via = admin.Via },
            reason,
            sites = plan?.SiteIds,
            changes = plan?.Changes,
        };
}
