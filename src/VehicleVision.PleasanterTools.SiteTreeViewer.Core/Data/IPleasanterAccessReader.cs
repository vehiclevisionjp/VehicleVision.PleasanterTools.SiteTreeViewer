namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// 利用者のアクセス・逆引き・複数テナント（Issue #9）が使う読み取り。<see cref="IPleasanterReader"/> に足さず分けてある
/// （ほかの機能の読み取りの追加と、重ならないようにするため）。読み取りだけで、書き込みはしない。
/// </summary>
public interface IPleasanterAccessReader
{
    /// <summary>グループの入れ子の定義（設定したテナントのグループ）。</summary>
    Task<IReadOnlyList<GroupChild>> GetGroupChildrenAsync(CancellationToken cancellationToken);

    /// <summary>テナントの一覧（名前だけ。テナントでは絞らない）。</summary>
    Task<IReadOnlyList<TenantInfo>> GetTenantsAsync(CancellationToken cancellationToken);
}
