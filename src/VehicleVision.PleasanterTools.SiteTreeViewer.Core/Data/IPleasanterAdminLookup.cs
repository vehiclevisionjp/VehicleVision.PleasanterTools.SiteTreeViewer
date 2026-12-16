namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// Pleasanter の利用者が「テナント管理者」かを DB から引く（認証の第 2 段階、Issue #3）。
/// 判定の根拠は <c>Users.TenantManager</c>（Pleasanter 本体の <c>Permissions.CanManageTenant</c> と同じ列）。
/// 設定したテナント（<see cref="PleasanterOptions.TenantId"/>）の利用者だけを返す。<b>読み取りだけ</b>で、パスワードの列は選ばない。
/// </summary>
public interface IPleasanterAdminLookup
{
    /// <summary>利用者 ID から引く。存在しない・別のテナントなら <c>null</c>。</summary>
    Task<UserAdminInfo?> FindUserAdminAsync(int userId, CancellationToken cancellationToken);
}
