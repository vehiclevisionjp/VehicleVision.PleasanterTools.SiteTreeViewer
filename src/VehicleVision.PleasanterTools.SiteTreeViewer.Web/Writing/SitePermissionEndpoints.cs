using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;
using VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Writing;

/// <summary>
/// サイトの権限の編集（Issue #36）の画面が使う、現在の権限の行の読み取り（<c>GET /api/write/site-permissions/current</c>）。
/// 書き込みが有効なときだけ登録する。管理者の役割だけ。読み取りだけで、書き込みはしない。
/// </summary>
internal static class SitePermissionEndpoints
{
    public static RouteGroupBuilder MapSitePermissions(this RouteGroupBuilder api)
    {
        api.MapGet("/write/site-permissions/current", async (long siteId, HttpContext http, IPleasanterReader reader, CancellationToken ct) =>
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
            var sites = await reader.GetSitesAsync(ct).ConfigureAwait(false);
            var site = sites.FirstOrDefault(s => s.SiteId == siteId);
            if (site is null)
            {
                return Results.NotFound(new { error = "対象のサイトが見つからない。" });
            }

            var inheritances = await reader.GetInheritancesAsync(ct).ConfigureAwait(false);
            var holder = inheritances.FirstOrDefault(i => i.SiteId == siteId)?.InheritPermission ?? siteId;
            var rows = (await reader.GetSitePermissionsAsync(ct).ConfigureAwait(false)).Where(r => r.ReferenceId == siteId).ToList();
            var grants = SitePermissionPlanner.FromRows(rows, out var unreadable);
            return Results.Ok(new
            {
                siteId,
                title = site.Title,
                inherits = holder != siteId,
                holderId = holder,
                unreadable,
                rows = grants.Select(g => new
                {
                    type = g.Principal.WireName.ToLowerInvariant(),
                    id = g.Principal.Id,
                    bits = g.Bits,
                    summary = PermissionBits.Describe(g.Bits),
                }),
            });
        });
        return api;
    }
}
