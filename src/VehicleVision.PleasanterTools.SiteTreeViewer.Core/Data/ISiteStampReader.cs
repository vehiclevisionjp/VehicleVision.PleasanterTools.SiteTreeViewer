namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>サイトの作成者・更新者と日時（<c>Sites.Creator</c>・<c>Updator</c>・<c>CreatedTime</c>・<c>UpdatedTime</c>）。利用者は ID のまま持つ。</summary>
public sealed record SiteStamp(long SiteId, int Creator, int Updator, DateTime? CreatedTime, DateTime? UpdatedTime);

/// <summary>サイトの作成者・更新者の読み取り。読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。</summary>
public interface ISiteStampReader
{
    Task<IReadOnlyList<SiteStamp>> GetSiteStampsAsync(CancellationToken cancellationToken);
}
