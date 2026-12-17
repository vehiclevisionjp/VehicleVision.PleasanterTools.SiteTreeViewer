namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// スクリプト・サーバースクリプトの取り出し対象（設定に <c>Scripts</c> か <c>ServerScripts</c> を含むサイト）の読み取り。
/// 読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。
/// </summary>
public interface ISiteScriptReader
{
    Task<IReadOnlyList<SiteSettingsRaw>> GetScriptCandidatesAsync(CancellationToken cancellationToken);
}
