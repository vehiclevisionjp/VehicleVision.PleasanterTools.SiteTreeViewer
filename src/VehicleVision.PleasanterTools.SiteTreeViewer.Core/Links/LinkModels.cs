namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;

/// <summary>ER ビューに描くテーブルサイト。</summary>
public sealed record ErEntity(long SiteId, string Title, string ReferenceType);

/// <summary>
/// ルックアップ 1 件。リンク先の列 <paramref name="From"/> の値（<paramref name="Type"/> が <c>DisplayName</c> なら表示名）を、
/// リンク元の列 <paramref name="To"/> へ入れる。<paramref name="Overwrite"/> が偽なら、入力済みの値を上書きしない。
/// </summary>
public sealed record ErLookup(string From, string To, string Type, bool Overwrite);

/// <summary>
/// ER ビューの矢印（リンク列）。<paramref name="Origin"/> は <c>Links</c>（設定の <c>Links</c>）か <c>ChoicesText</c>（列の選択肢の <c>[[サイトID]]</c>）。
/// リンク元の記録は、リンク先の 1 件の記録を指す（多重度は、リンク元が N・リンク先が 1）。
/// </summary>
public sealed record ErRelation(
    long SourceSiteId,
    string ColumnName,
    long TargetSiteId,
    string Origin,
    IReadOnlyList<ErLookup> Lookups)
{
    public int LookupCount => Lookups.Count;
}

/// <summary>
/// リンク切れ。<paramref name="Reason"/> は、リンク先が<b>ゴミ箱にある</b>（<c>Deleted</c>。<c>Sites_deleted</c> にある）か、
/// <b>見つからない</b>（<c>Missing</c>。物理的に削除済み、または存在しない）か。ゴミ箱にあるときだけ、
/// リンク先の削除前のタイトル・削除した時刻・削除した利用者が入る（取れた範囲）。
/// </summary>
public sealed record BrokenLink(
    long SourceSiteId,
    string SourceTitle,
    string ColumnName,
    long TargetSiteId,
    string Reason,
    string? TargetTitle = null,
    string? DeletedAt = null,
    string? DeletedBy = null);

/// <summary>設定の JSON を読めなかったサイト。</summary>
public sealed record UnreadableSettings(long SiteId, string Title, string Reason);

/// <summary>リンクの取り出し結果。ER の描画に必要なデータ（エンティティ・関係）と、点検の結果。</summary>
public sealed record LinkReport(
    IReadOnlyList<ErEntity> Entities,
    IReadOnlyList<ErRelation> Relations,
    IReadOnlyList<BrokenLink> Broken,
    IReadOnlyList<UnreadableSettings> Unreadable);
