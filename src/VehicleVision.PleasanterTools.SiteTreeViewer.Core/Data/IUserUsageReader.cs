using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Usage;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>利用者の使用状況（Issue #94）の読み取り。読み取りだけで、秘密の列は読まない。<see cref="PleasanterReader"/> が実装する。</summary>
public interface IUserUsageReader
{
    Task<IReadOnlyList<UserUsageRow>> GetUserUsagesAsync(CancellationToken cancellationToken);
}
