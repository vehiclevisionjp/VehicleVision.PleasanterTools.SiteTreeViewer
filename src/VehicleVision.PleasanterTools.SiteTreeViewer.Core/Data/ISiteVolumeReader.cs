namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>Dapper が列を詰める（コンストラクターの型は DB で変わるため、<c>init</c> のプロパティ）。テーブルのサイトのレコード数（上限つき）と最終更新。<paramref name="Count"/> は <paramref name="Limit"/> を超えない（超えたら <paramref name="Limit"/> 以上）。</summary>
public sealed record SiteRecordStat
{
    public long SiteId { get; init; }

    public long Count { get; init; }

    public DateTime? LastUpdated { get; init; }
}

/// <summary>添付の集計の 1 行（サイト・種類・拡張子・ContentType ごと）。<c>Bin</c> の実体は読まず、<c>Size</c> の合計だけを持つ。</summary>
public sealed record SiteAttachmentRow
{
    public long SiteId { get; init; }

    public string? BinaryType { get; init; }

    public string? Extension { get; init; }

    public string? ContentType { get; init; }

    public long Count { get; init; }

    public long TotalSize { get; init; }
}

/// <summary>サイトのボリューム（レコード数・最終更新・添付）の読み取り。読み取りだけで、書き込みはしない。<see cref="PleasanterReader"/> が実装する。</summary>
public interface ISiteVolumeReader
{
    /// <summary>この読み取りが対象にするテナント（キャッシュの区別に使う）。</summary>
    int? VolumeTenantId { get; }

    /// <summary>テーブルのサイト（Issues・Results・Wikis）ごとのレコード数の上限つきの値と、最終更新。表示の都度、実時間で読む。</summary>
    Task<IReadOnlyList<SiteRecordStat>> GetRecordStatsAsync(int limit, CancellationToken cancellationToken);

    /// <summary>添付（<c>Attachments</c>・<c>Images</c>・<c>SiteImage</c>）の集計。重いので、呼び出し側でキャッシュする。</summary>
    Task<IReadOnlyList<SiteAttachmentRow>> GetAttachmentRowsAsync(CancellationToken cancellationToken);
}
