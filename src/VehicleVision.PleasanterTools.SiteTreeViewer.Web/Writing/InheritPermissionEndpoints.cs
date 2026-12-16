using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Writing;

/// <summary>
/// 権限の承継の切断・復活（Issue #35）の画面が使う、承継の現状の読み取り（<c>GET /api/write/inherit-permission/current</c>）。
/// 書き込みが有効なときだけ登録する。管理者の役割だけ。読み取りだけで、書き込みはしない。
/// </summary>
internal static class InheritPermissionEndpoints
{
    public static RouteGroupBuilder MapInheritPermission(this RouteGroupBuilder api)
    {
        api.MapGet("/write/inherit-permission/current", async (long siteId, HttpContext http, IPleasanterReader reader, CancellationToken ct) =>
        {
            var admin = AuthItems.Get(http);
            if (admin is null)
            {
                return Results.Json(new { error = "Authentication required." }, statusCode: StatusCodes.Status401Unauthorized);
            }

            if (!string.Equals(admin.Role, AdminRoleNames.Administrator, StringComparison.Ordinal))
            {
                return Results.Json(new { error = "書き込みは管理者の役割だけに許されている。" }, statusCode: StatusCodes.Status403Forbidden);
            }

            http.Response.Headers.CacheControl = "no-store";
            var view = await InheritPermissionOperation.ViewAsync(reader, siteId, ct).ConfigureAwait(false);
            return view is null ? Results.NotFound(new { error = "対象のサイトが見つからない。" }) : Results.Ok(view);
        });
        return api;
    }
}
