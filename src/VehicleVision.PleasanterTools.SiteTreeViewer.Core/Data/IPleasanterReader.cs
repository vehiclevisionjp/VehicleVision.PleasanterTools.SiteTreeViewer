namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>Pleasanter の DB を読む。読み取りだけで、書き込みはしない。</summary>
public interface IPleasanterReader
{
    Task<IReadOnlyList<SiteNode>> GetSitesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<SiteInheritance>> GetInheritancesAsync(CancellationToken cancellationToken);

    /// <summary>サイトの権限の行（<c>Sites</c> に結合し、レコード単位の権限を除く）。</summary>
    Task<IReadOnlyList<PermissionRow>> GetSitePermissionsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<DeptInfo>> GetDeptsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<GroupInfo>> GetGroupsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<UserInfo>> GetUsersAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<GroupMember>> GetGroupMembersAsync(CancellationToken cancellationToken);

    /// <summary>リンクの取り出し対象（テーブルのサイトのうち、設定に <c>Links</c> か <c>[[</c> を含むもの）。</summary>
    Task<IReadOnlyList<SiteSettingsRaw>> GetLinkCandidatesAsync(CancellationToken cancellationToken);

    /// <summary>削除済み（<c>Sites_deleted</c>）にあるサイト ID。</summary>
    Task<IReadOnlySet<long>> GetDeletedSiteIdsAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken);

    /// <summary>
    /// ゴミ箱（<c>Sites_deleted</c>）にあるサイトの、判別と表示に要る列（タイトル・親・削除した利用者と時刻）。指した ID だけを引く。
    /// 既定の実装は ID だけから作る（タイトル・時刻は空）。DB の実装は、列を引く。
    /// </summary>
    async Task<IReadOnlyList<Trash.DeletedSite>> GetDeletedSitesAsync(IReadOnlyCollection<long> siteIds, CancellationToken cancellationToken)
    {
        var ids = await GetDeletedSiteIdsAsync(siteIds, cancellationToken).ConfigureAwait(false);
        return [.. ids.Order().Select(id => new Trash.DeletedSite(id, 0, string.Empty, string.Empty, 0, null))];
    }
}
