namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>サイトの公開の設定（<c>Sites.Publish</c>）の読み取り。読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。</summary>
public interface ISitePublishReader
{
    Task<IReadOnlyList<SitePublish>> GetSitePublishAsync(CancellationToken cancellationToken);
}
