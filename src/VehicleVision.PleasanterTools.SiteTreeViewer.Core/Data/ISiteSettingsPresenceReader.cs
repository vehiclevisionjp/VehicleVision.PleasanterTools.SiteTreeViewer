namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// エディタ・一覧・通知などの設定の有無の取り出し対象（設定にそれらのキーを含むサイト）の読み取り。
/// 読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。
/// </summary>
public interface ISiteSettingsPresenceReader
{
    Task<IReadOnlyList<SiteSettingsRaw>> GetSettingsPresenceCandidatesAsync(CancellationToken cancellationToken);
}
