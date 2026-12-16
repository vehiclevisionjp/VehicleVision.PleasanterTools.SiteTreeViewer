using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash;

/// <summary>
/// ゴミ箱（<c>Sites_deleted</c>）にあるサイト 1 件。読むのは、判別と表示に要る列だけ（本文・設定の JSON は読まない）。
/// Pleasanter は、サイトを削除するとき、<c>Updator</c>（削除した利用者）と <c>UpdatedTime</c>（削除した時刻）を更新してから、行を <c>Sites_deleted</c> へ移す。
/// </summary>
/// <param name="DeletedBy">削除した利用者の ID（<c>Updator</c>）。</param>
/// <param name="DeletedTime">削除した時刻（<c>UpdatedTime</c>。Pleasanter サーバーの時刻のまま）。</param>
public sealed record DeletedSite(long SiteId, long ParentId, string Title, string ReferenceType, int DeletedBy, DateTime? DeletedTime);

/// <summary>
/// 画面・点検・書き出しで、サイトを指す先（親・承継元・リンク先）が、<b>ゴミ箱にある</b>のか、<b>見つからない</b>のかを区別する。
/// 見つからない = <c>Sites</c> にも <c>Sites_deleted</c> にもない（ゴミ箱を空にした・物理的に削除済み・もとから存在しない・別のテナント）。
/// ゴミ箱にあるサイトは、Pleasanter のゴミ箱から戻せる。見つからないサイトは、アプリからは戻せない。
/// </summary>
public sealed class GoneSites
{
    /// <summary>ゴミ箱にある。</summary>
    public const string TrashCode = "trash";

    /// <summary>見つからない。</summary>
    public const string MissingCode = "missing";

    private readonly IReadOnlyDictionary<long, DeletedSite> _trash;
    private readonly IReadOnlyDictionary<int, string> _userNames;

    public GoneSites(IEnumerable<DeletedSite> trash, IReadOnlyDictionary<int, string>? userNames = null)
    {
        ArgumentNullException.ThrowIfNull(trash);
        _trash = trash.GroupBy(t => t.SiteId).ToDictionary(g => g.Key, g => g.First());
        _userNames = userNames ?? new Dictionary<int, string>();
    }

    /// <summary>ゴミ箱の情報を持たない（すべて「見つからない」）。</summary>
    public static GoneSites None { get; } = new([]);

    /// <summary>ゴミ箱にあるサイトの ID だけから作る（タイトル・時刻は分からない）。</summary>
    public static GoneSites FromIds(IEnumerable<long> trashIds)
    {
        ArgumentNullException.ThrowIfNull(trashIds);
        return new GoneSites(trashIds.Select(id => new DeletedSite(id, 0, string.Empty, string.Empty, 0, null)));
    }

    public bool InTrash(long siteId) => _trash.ContainsKey(siteId);

    public DeletedSite? Find(long siteId) => _trash.GetValueOrDefault(siteId);

    /// <summary>画面・API の状態の符号（<c>trash</c> / <c>missing</c>）。</summary>
    public string Code(long siteId) => InTrash(siteId) ? TrashCode : MissingCode;

    /// <summary>短い呼び方。</summary>
    public string Short(long siteId) => InTrash(siteId) ? "ゴミ箱にある" : "見つからない";

    /// <summary>ゴミ箱にあるなら、削除前のタイトル。無ければ <c>null</c>（空のタイトルも <c>null</c>）。</summary>
    public string? TitleOf(long siteId) => Find(siteId) is { Title.Length: > 0 } d ? d.Title : null;

    /// <summary>削除した時刻（<c>yyyy-MM-dd HH:mm</c>。Pleasanter サーバーの時刻のまま、時差の換算をしない）。</summary>
    public string? DeletedAt(long siteId) =>
        Find(siteId)?.DeletedTime?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>削除した利用者の名前。利用者を引けなければ <c>利用者 ID n</c>。ゴミ箱に無い・利用者が分からない（0）なら <c>null</c>。</summary>
    public string? DeletedBy(long siteId)
    {
        var site = Find(siteId);
        if (site is null || site.DeletedBy == 0)
        {
            return null;
        }

        return _userNames.TryGetValue(site.DeletedBy, out var name) && name.Length > 0
            ? name
            : $"利用者 ID {site.DeletedBy.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// 状態の説明（文の途中に置ける形）。ゴミ箱にある: 「ゴミ箱にある」。見つからない: 「見つからない（物理的に削除済み、または存在しない）」。
    /// </summary>
    public string Status(long siteId) =>
        InTrash(siteId) ? "ゴミ箱にある" : "見つからない（物理的に削除済み、または存在しない）";

    /// <summary>ゴミ箱にあるときの補足（タイトル・削除した時刻・削除した利用者・戻せること）。見つからないときは <c>null</c>。</summary>
    public string? Facts(long siteId)
    {
        if (!InTrash(siteId))
        {
            return null;
        }

        var parts = new List<string>();
        if (TitleOf(siteId) is { } title)
        {
            parts.Add($"タイトル「{title}」");
        }

        var at = DeletedAt(siteId);
        var by = DeletedBy(siteId);
        if (DeletedPhrase(at, by) is { } phrase)
        {
            parts.Add(phrase);
        }

        parts.Add("ゴミ箱から戻せる");
        return string.Join("、", parts);
    }

    /// <summary>「2026-12-16 14:15 に 鈴木 が削除」の形。時刻・利用者のどちらか分かるものだけを入れる。どちらも無ければ <c>null</c>。</summary>
    public static string? DeletedPhrase(string? deletedAt, string? deletedBy) => (deletedAt, deletedBy) switch
    {
        (null, null) => null,
        (not null, null) => $"{deletedAt} に削除",
        (null, not null) => $"{deletedBy} が削除",
        _ => $"{deletedAt} に {deletedBy} が削除",
    };

    /// <summary>「ゴミ箱にある（タイトル…）」「見つからない（ID n。…）」の 1 つの文言。</summary>
    public string Describe(long siteId)
    {
        var id = siteId.ToString(CultureInfo.InvariantCulture);
        return InTrash(siteId)
            ? $"ゴミ箱にある（ID {id}。{Facts(siteId)}）"
            : $"見つからない（ID {id}。物理的に削除済み、または存在しない）";
    }

    /// <summary>画面・API へ返す 1 件分。</summary>
    public GoneSiteView View(long siteId) => new(
        siteId,
        Code(siteId),
        Short(siteId),
        Describe(siteId),
        TitleOf(siteId),
        Find(siteId) is { ReferenceType.Length: > 0 } d ? d.ReferenceType : null,
        DeletedAt(siteId),
        DeletedBy(siteId));

    /// <summary>
    /// ツリー・承継から参照されているが、<c>Sites</c> に無い ID（親・承継元）。0（最上位・未設定）と自分自身は含めない。
    /// </summary>
    public static IReadOnlyList<long> LostIds(IReadOnlyList<SiteNode> sites, IReadOnlyList<SiteInheritance> inheritances)
    {
        ArgumentNullException.ThrowIfNull(sites);
        ArgumentNullException.ThrowIfNull(inheritances);
        var existing = sites.Select(s => s.SiteId).ToHashSet();
        return sites.Select(s => s.ParentId)
            .Concat(inheritances.Select(i => i.InheritPermission))
            .Where(id => id != 0 && !existing.Contains(id))
            .Distinct()
            .Order()
            .ToList();
    }

    /// <summary>
    /// 指した ID のうち、ゴミ箱にあるものを読んで作る。読むのは、見つからない ID だけ（行数・列を絞り、テナントの範囲は読み取りが守る）。
    /// 削除した利用者の名前は、ゴミ箱にあるサイトがあるときだけ、利用者を読んで引く（<paramref name="users"/> が既に読み済みなら、それを使う）。
    /// </summary>
    public static async Task<GoneSites> LoadAsync(
        IPleasanterReader reader,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken,
        IReadOnlyList<UserInfo>? users = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return None;
        }

        var trash = await reader.GetDeletedSitesAsync(ids, cancellationToken).ConfigureAwait(false);
        if (trash.Count == 0)
        {
            return None;
        }

        users ??= trash.Any(t => t.DeletedBy != 0)
            ? await reader.GetUsersAsync(cancellationToken).ConfigureAwait(false)
            : [];
        return new GoneSites(trash, users.ToDictionary(u => u.UserId, u => u.Name));
    }
}

/// <summary>
/// ツリーの API が返す、見つからない親 1 件（<c>GET /api/tree</c> の <c>gone</c>）。<paramref name="State"/> は <c>trash</c> / <c>missing</c>。
/// </summary>
public sealed record GoneSiteView(
    long SiteId,
    string State,
    string Label,
    string Description,
    string? Title,
    string? SiteType,
    string? DeletedAt,
    string? DeletedBy);
