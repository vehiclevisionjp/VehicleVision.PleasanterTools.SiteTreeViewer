using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>ボリュームのレイヤー（Issue #95）の SQL。定義は <c>_documents/サイトのボリューム.md</c>。</summary>
internal sealed partial class PleasanterSql
{
    /// <summary>
    /// レコード数（<paramref name="limit"/> で打ち切る）と最終更新。サイトごとに <c>Items.Ix4</c>（SiteId, ReferenceType, UpdatedTime）の範囲を読む（#53 の D 方式）。
    /// MySQL の最終更新は、索引を逆順に 1 行だけ読む書き方（<c>ORDER BY SiteId DESC, ReferenceType DESC, UpdatedTime DESC LIMIT 1</c>）にする。
    /// </summary>
    public string RecordStats(int limit)
    {
        var cap = (limit + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (join, count, last) = _provider switch
        {
            DatabaseProvider.SqlServer => (
                "CROSS APPLY",
                "(SELECT COUNT(1) FROM (SELECT TOP (" + cap + ") 1 AS [one] FROM {Items} i WHERE i.[SiteId] = s.[SiteId] AND i.[ReferenceType] = s.[ReferenceType]) c)",
                "(SELECT MAX(i.[UpdatedTime]) FROM {Items} i WHERE i.[SiteId] = s.[SiteId] AND i.[ReferenceType] = s.[ReferenceType])"),
            DatabaseProvider.MySql => (
                "JOIN LATERAL",
                "(SELECT COUNT(1) FROM (SELECT 1 AS [one] FROM {Items} i WHERE i.[SiteId] = s.[SiteId] AND i.[ReferenceType] = s.[ReferenceType] LIMIT " + cap + ") c)",
                "(SELECT i.[UpdatedTime] FROM {Items} i WHERE i.[SiteId] = s.[SiteId] AND i.[ReferenceType] = s.[ReferenceType] "
                + "ORDER BY i.[SiteId] DESC, i.[ReferenceType] DESC, i.[UpdatedTime] DESC LIMIT 1)"),
            _ => (
                "CROSS JOIN LATERAL",
                "(SELECT COUNT(1) FROM (SELECT 1 AS [one] FROM {Items} i WHERE i.[SiteId] = s.[SiteId] AND i.[ReferenceType] = s.[ReferenceType] LIMIT " + cap + ") c)",
                "(SELECT MAX(i.[UpdatedTime]) FROM {Items} i WHERE i.[SiteId] = s.[SiteId] AND i.[ReferenceType] = s.[ReferenceType])"),
        };
        var on = _provider is DatabaseProvider.MySql ? " ON TRUE" : string.Empty;
        return Select(
            "SELECT s.[SiteId], x.[Cnt] AS [Count], x.[LastUpdated] FROM {Sites} s "
            + join + " (SELECT " + count + " AS [Cnt], " + last + " AS [LastUpdated]) x" + on
            + " WHERE s.[ReferenceType] IN ('Issues', 'Results', 'Wikis') {tenantAnd} ORDER BY s.[SiteId]",
            tenant: false,
            tenantAlias: "s");
    }

    /// <summary>
    /// 添付の集計。<c>Binaries</c> を <c>Items</c>（レコード）→ <c>Sites</c> に結合し、サイト・種類・拡張子・ContentType ごとに数と <c>Size</c> の合計だけを読む（<c>Bin</c>・<c>Thumbnail</c>・<c>Icon</c> は読まない）。
    /// 種類は <c>Attachments</c>（添付列）・<c>Images</c>（本文の画像）に絞る。ゴミ箱のレコードの添付は <c>Binaries_deleted</c> に移るので、対象外。
    /// </summary>
    public string RecordAttachments => WithBinaries(Select(
        "SELECT i.[SiteId], b.[BinaryType], b.[Extension], b.[ContentType], COUNT(1) AS [Count], SUM(b.[Size]) AS [TotalSize] "
        + "FROM {Binaries} b INNER JOIN {Items} i ON i.[ReferenceId] = b.[ReferenceId] AND i.[ReferenceType] <> 'Sites' "
        + "INNER JOIN {Sites} s ON s.[SiteId] = i.[SiteId] "
        + "WHERE b.[BinaryType] IN ('Attachments', 'Images') {tenantAnd} "
        + "GROUP BY i.[SiteId], b.[BinaryType], b.[Extension], b.[ContentType] ORDER BY i.[SiteId]",
        tenant: false,
        tenantAlias: "s"));

    /// <summary>サイトの画像（<c>SiteImage</c>。<c>ReferenceId</c> がサイト ID）。</summary>
    public string SiteImageAttachments => WithBinaries(Select(
        "SELECT s.[SiteId], b.[BinaryType], b.[Extension], b.[ContentType], COUNT(1) AS [Count], SUM(b.[Size]) AS [TotalSize] "
        + "FROM {Binaries} b INNER JOIN {Sites} s ON s.[SiteId] = b.[ReferenceId] "
        + "WHERE b.[BinaryType] = 'SiteImage' {tenantAnd} "
        + "GROUP BY s.[SiteId], b.[BinaryType], b.[Extension], b.[ContentType] ORDER BY s.[SiteId]",
        tenant: false,
        tenantAlias: "s"));

    private string WithBinaries(string sql) => sql.Replace("{Binaries}", Table("Binaries"), StringComparison.Ordinal);
}
