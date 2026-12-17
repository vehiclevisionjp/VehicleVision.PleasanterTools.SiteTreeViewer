namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// 集計（<c>Summaries</c>）・コピー（<c>Lookups</c>）の取り出し対象（設定にどちらかのキーを含むサイト）の読み取り。
/// 読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。
/// </summary>
public interface ISiteAggregateReader
{
    Task<IReadOnlyList<SiteSettingsRaw>> GetAggregateCandidatesAsync(CancellationToken cancellationToken);
}
