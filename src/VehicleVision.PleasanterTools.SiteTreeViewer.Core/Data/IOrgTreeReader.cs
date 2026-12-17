using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Org;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>組織・グループのツリー（Issue #96）が使う読み取り。読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。</summary>
public interface IOrgTreeReader
{
    /// <summary>グループの構成員の行（<c>Admin</c>・<c>ChildGroup</c> つき。設定したテナントのグループ）。</summary>
    Task<IReadOnlyList<GroupMemberRow>> GetGroupMemberRowsAsync(CancellationToken cancellationToken);
}
