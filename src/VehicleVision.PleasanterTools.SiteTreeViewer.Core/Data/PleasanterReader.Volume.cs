namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>ボリューム（Issue #95）の読み取り。SQL は <c>PleasanterSql.Volume.cs</c>。</summary>
public sealed partial class PleasanterReader
{
    public int? VolumeTenantId => _options.TenantId;

    public Task<IReadOnlyList<SiteRecordStat>> GetRecordStatsAsync(int limit, CancellationToken cancellationToken) =>
        QueryAsync<SiteRecordStat>(_sql.RecordStats(limit), null, cancellationToken);

    public async Task<IReadOnlyList<SiteAttachmentRow>> GetAttachmentRowsAsync(CancellationToken cancellationToken)
    {
        var records = await QueryAsync<SiteAttachmentRow>(_sql.RecordAttachments, null, cancellationToken).ConfigureAwait(false);
        var images = await QueryAsync<SiteAttachmentRow>(_sql.SiteImageAttachments, null, cancellationToken).ConfigureAwait(false);
        return [.. records, .. images];
    }
}
