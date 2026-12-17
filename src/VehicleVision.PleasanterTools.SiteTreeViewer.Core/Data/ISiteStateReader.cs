namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// サイトの行そのものにある状態の列（<c>Ver</c>・<c>LockedTime</c>・<c>LockedUser</c>・<c>EnableSsCache</c>）。設定の JSON は含まない。
/// </summary>
public sealed record SiteStateRow(long SiteId, int Ver, DateTime? LockedTime, int? LockedUser, bool EnableSsCache);

/// <summary>
/// サイトの状態（ロック・キャッシュ・版）と、状態に関わる設定（<c>AllowLockTable</c>・<c>HistoryOnGrid</c>）を持つ設定の取り出し対象の読み取り。
/// 読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。
/// </summary>
public interface ISiteStateReader
{
    Task<IReadOnlyList<SiteStateRow>> GetSiteStatesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<SiteSettingsRaw>> GetSiteStateSettingsCandidatesAsync(CancellationToken cancellationToken);
}
