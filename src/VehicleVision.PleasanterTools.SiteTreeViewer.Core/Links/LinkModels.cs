namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;

/// <summary>ER ビューの箱になるテーブルサイト。</summary>
public sealed record ErEntity(long SiteId, string Title, string ReferenceType);

/// <summary>ER ビューの矢印（リンク列）。<paramref name="Origin"/> は <c>Links</c>（設定の <c>Links</c>）か <c>ChoicesText</c>（列の選択肢の <c>[[サイトID]]</c>）。</summary>
public sealed record ErRelation(
    long SourceSiteId,
    string ColumnName,
    long TargetSiteId,
    string Origin,
    int LookupCount);

/// <summary>リンク先が存在しない（<c>Missing</c>）か、削除済み（<c>Deleted</c>）。</summary>
public sealed record BrokenLink(
    long SourceSiteId,
    string SourceTitle,
    string ColumnName,
    long TargetSiteId,
    string Reason);

/// <summary>設定の JSON を読めなかったサイト。</summary>
public sealed record UnreadableSettings(long SiteId, string Title, string Reason);

/// <summary>リンクの取り出し結果。ER の描画に必要なデータ（エンティティ・関係）と、点検の結果。</summary>
public sealed record LinkReport(
    IReadOnlyList<ErEntity> Entities,
    IReadOnlyList<ErRelation> Relations,
    IReadOnlyList<BrokenLink> Broken,
    IReadOnlyList<UnreadableSettings> Unreadable);
