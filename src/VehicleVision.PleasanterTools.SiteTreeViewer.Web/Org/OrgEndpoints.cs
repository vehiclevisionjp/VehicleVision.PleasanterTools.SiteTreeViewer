using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Org;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Org;

/// <summary>
/// 組織・グループ・利用者のツリー（Issue #96）の API。<b>読み取りだけ</b>（SELECT のみ）。
/// 利用者は名前・ログイン ID・所属・無効の別だけを読む（パスワード・API キーなどの秘密の列は読まない）。
/// 認証が有効なら、<c>/api</c> の関門と、テナントの許可（<see cref="Tenants.TenantScope"/>）の内側。
/// ノードの中身は、開いたときに 1 段ずつ読み込む。
/// </summary>
internal static class OrgEndpoints
{
    public static RouteGroupBuilder MapOrg(this RouteGroupBuilder api)
    {
        api.MapGet("/org/depts", async (IPleasanterReader reader, IOrgTreeReader org, CancellationToken ct) =>
            Results.Ok((await LoadAsync(reader, org, null, false, ct).ConfigureAwait(false)).Depts()));

        api.MapGet("/org/dept-users", async (string id, IPleasanterReader reader, IOrgTreeReader org, CancellationToken ct) =>
            await ReadAsync(id, reader, org, null, false, ct, (tree, n) => tree.UsersOfDept(n)).ConfigureAwait(false));

        api.MapGet("/org/groups", async (IPleasanterReader reader, IOrgTreeReader org, IPleasanterAccessReader access, CancellationToken ct) =>
            Results.Ok((await LoadAsync(reader, org, access, false, ct).ConfigureAwait(false)).Groups()));

        api.MapGet("/org/group", async (string id, IPleasanterReader reader, IOrgTreeReader org, IPleasanterAccessReader access, CancellationToken ct) =>
            await ReadAsync(id, reader, org, access, false, ct, (tree, n) => tree.ExpandGroup(n)).ConfigureAwait(false));

        api.MapGet("/org/detail", async (string type, string id, IPleasanterReader reader, IOrgTreeReader org, IPleasanterAccessReader access, CancellationToken ct) =>
            await ReadAsync(id, reader, org, access, true, ct, (tree, n) => tree.Detail(type, n)).ConfigureAwait(false));

        return api;
    }

    private static async Task<IResult> ReadAsync<T>(
        string id,
        IPleasanterReader reader,
        IOrgTreeReader org,
        IPleasanterAccessReader? access,
        bool permissions,
        CancellationToken ct,
        Func<OrgTree, int, T> read)
    {
        if (!int.TryParse(id, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            return Results.BadRequest(new { error = "The id is required." });
        }

        var tree = await LoadAsync(reader, org, access, permissions, ct).ConfigureAwait(false);
        try
        {
            return Results.Ok(read(tree, number));
        }
        catch (ArgumentException ex)
        {
            var message = ex.Message.Split('\n')[0];
            return message.Contains("not found", StringComparison.Ordinal)
                ? Results.NotFound(new { error = message })
                : Results.BadRequest(new { error = message });
        }
    }

    private static async Task<OrgTree> LoadAsync(IPleasanterReader reader, IOrgTreeReader org, IPleasanterAccessReader? access, bool permissions, CancellationToken ct) =>
        new(new OrgData(
            await reader.GetDeptsAsync(ct).ConfigureAwait(false),
            await reader.GetGroupsAsync(ct).ConfigureAwait(false),
            await reader.GetUsersAsync(ct).ConfigureAwait(false),
            await org.GetGroupMemberRowsAsync(ct).ConfigureAwait(false),
            access is null ? [] : await access.GetGroupChildrenAsync(ct).ConfigureAwait(false),
            permissions ? await reader.GetSitePermissionsAsync(ct).ConfigureAwait(false) : []));
}
