namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>項目（列）の権限の設定（<c>Sites.SiteSettings</c> の <c>*ColumnAccessControls</c>）を持つサイトの読み取り。読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。</summary>
public interface IColumnAccessReader
{
    Task<IReadOnlyList<SiteSettingsRaw>> GetColumnAccessCandidatesAsync(CancellationToken cancellationToken);
}
