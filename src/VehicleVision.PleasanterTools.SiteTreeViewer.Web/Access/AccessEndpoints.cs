using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Access;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Access;

/// <summary>
/// 逆引き（Issue #9）の API。<b>読み取りだけ</b>（SELECT のみ）。パスワードのハッシュ・API キーなどの列は読まない。
/// 認証が有効なら、<c>/api</c> の関門と、テナントの許可（<see cref="Tenants.TenantScope"/>）の内側。
/// </summary>
internal static class AccessEndpoints
{
    public static RouteGroupBuilder MapAccess(this RouteGroupBuilder api)
    {
        // 組織・グループの選択肢（利用者は /api/users）
        api.MapGet("/access/principals", async (IPleasanterReader reader, CancellationToken ct) =>
        {
            var users = await reader.GetUsersAsync(ct).ConfigureAwait(false);
            var depts = await reader.GetDeptsAsync(ct).ConfigureAwait(false);
            var groups = await reader.GetGroupsAsync(ct).ConfigureAwait(false);
            return Results.Ok(new
            {
                depts = depts.Select(d => new { d.DeptId, d.DeptName, d.Disabled, Members = users.Count(u => u.DeptId == d.DeptId) }),
                groups = groups.Select(g => new { g.GroupId, g.GroupName, g.Disabled }),
            });
        });

        // 評価の前提と、未確認の範囲（画面に常に出す）
        api.MapGet("/access/scope", () => Results.Ok(new { rules = AccessScope.Rules, unverified = AccessScope.Unverified }));

        api.MapGet("/access/reverse", async (string type, string id, IPleasanterReader reader, IPleasanterAccessReader access, CancellationToken ct) =>
        {
            if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var targetId))
            {
                return Results.BadRequest(new { error = "The id is required." });
            }

            var sites = await reader.GetSitesAsync(ct).ConfigureAwait(false);
            var inheritances = await reader.GetInheritancesAsync(ct).ConfigureAwait(false);
            var users = await reader.GetUsersAsync(ct).ConfigureAwait(false);
            var data = new AccessData(
                sites,
                inheritances,
                await reader.GetSitePermissionsAsync(ct).ConfigureAwait(false),
                await reader.GetDeptsAsync(ct).ConfigureAwait(false),
                await reader.GetGroupsAsync(ct).ConfigureAwait(false),
                users,
                await reader.GetGroupMembersAsync(ct).ConfigureAwait(false),
                type == "group" ? await access.GetGroupChildrenAsync(ct).ConfigureAwait(false) : [],
                await GoneSites.LoadAsync(reader, GoneSites.LostIds(sites, inheritances), ct, users).ConfigureAwait(false));
            try
            {
                return type switch
                {
                    "user" => Results.Ok(AccessReverse.ForUser(data, targetId)),
                    "dept" => Results.Ok(AccessReverse.ForDept(data, targetId)),
                    "group" => Results.Ok(AccessReverse.ForGroup(data, targetId)),
                    _ => Results.BadRequest(new { error = "The type must be user, dept or group." }),
                };
            }
            catch (ArgumentException ex)
            {
                return Results.NotFound(new { error = ex.Message.Split('\n')[0] });
            }
        });

        return api;
    }
}
