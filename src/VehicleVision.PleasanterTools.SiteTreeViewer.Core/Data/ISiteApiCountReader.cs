namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>サイトの API 呼び出し数（<c>Sites.ApiCount</c>・<c>Sites.ApiCountDate</c>）の読み取り。読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。</summary>
public interface ISiteApiCountReader
{
    Task<IReadOnlyList<SiteApiCount>> GetSiteApiCountsAsync(CancellationToken cancellationToken);
}
