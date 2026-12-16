using System.Globalization;
using System.Text.Json;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing.Operations;

/// <summary>
/// サイトの移動（Issue #34）。Pleasanter の <c>movesite</c> は <c>Sites.ParentId</c> だけを変え、権限・承継は変えない。
/// プレビューで、移動の前後のツリー上の位置と、「権限・承継は変わらない」ことを示す。
/// 要求: <c>{"siteId":移動するサイト,"parentId":移動先（トップは 0）}</c>。
/// </summary>
public sealed class MoveSiteOperation : IWriteOperation
{
    public const string OperationKey = "move-site";

    private const string TopName = "サイトトップ";

    public string Key => OperationKey;

    public string DisplayName => "サイトの移動";

    public async Task<WritePlan> PlanAsync(WritePlanContext context, JsonElement request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (siteId, parentId) = ParseRequest(request);
        var requestJson = string.Create(CultureInfo.InvariantCulture, $"{{\"siteId\":{siteId},\"parentId\":{parentId}}}");

        var sites = await context.Reader.GetSitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await context.Reader.GetInheritancesAsync(cancellationToken).ConfigureAwait(false);
        var byId = sites.GroupBy(s => s.SiteId).ToDictionary(g => g.Key, g => g.First());
        var blockers = new List<string>();

        if (!byId.TryGetValue(siteId, out var site))
        {
            return Rejected($"移動するサイト（ID {siteId}）が見つからない。削除されたか、見てよいテナントの外にある。");
        }

        SiteNode? destination = null;
        if (parentId != 0 && !byId.TryGetValue(parentId, out destination))
        {
            return Rejected($"移動先のサイト（ID {parentId}）が見つからない。削除されたか、見てよいテナントの外にある。");
        }

        var children = sites.Where(s => s.ParentId != s.SiteId).ToLookup(s => s.ParentId);
        var subtree = Subtree(siteId, children);
        var circular = parentId != 0 && subtree.Contains(parentId);
        if (circular)
        {
            blockers.Add(parentId == siteId
                ? "移動先に、移動するサイト自身は選べない。"
                : $"移動先「{destination!.Title}」（ID {parentId}）は、移動するサイトの子孫のため、選べない（循環になる）。");
        }

        if (destination is not null && !string.Equals(destination.ReferenceType, "Sites", StringComparison.Ordinal))
        {
            blockers.Add($"移動先「{destination.Title}」（ID {parentId}）はフォルダ（種類が Sites のサイト）ではないため、選べない。");
        }

        if (site.ParentId == parentId)
        {
            blockers.Add("移動先が、現在の親と同じため、変更がない。");
        }

        var changes = new List<WriteChange>();
        var target = $"{site.Title}（ID {siteId}）";
        changes.Add(new WriteChange(target, siteId, "親", Describe(site.ParentId, byId), Describe(parentId, byId)));
        if (!circular)
        {
            changes.Add(new WriteChange(
                target, siteId, "ツリー上の位置", PathOf(siteId, site.ParentId, byId), PathOf(siteId, parentId, byId)));
        }

        var notices = BuildNotices(site, parentId, destination, subtree, byId, inheritances);
        var summary = $"サイト「{site.Title}」（ID {siteId}）を、{(parentId == 0 ? TopName : $"「{destination!.Title}」（ID {parentId}）")}の下へ移動する。";
        return new WritePlan(OperationKey, summary, [siteId], changes, notices, blockers, requestJson);
    }

    public async Task<WriteResult> ExecuteAsync(WriteExecuteContext context, WritePlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(plan);
        using var doc = JsonDocument.Parse(plan.RequestJson);
        var (siteId, parentId) = ParseRequest(doc.RootElement);
        var result = await context.Client.MoveSiteAsync(context.Credential, siteId, parentId, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded)
        {
            return result;
        }

        // 失敗の文言に、サイトトップ直下からの移動の制限（サーバー設定）を加えるため、移動元がトップかを調べる（実行の直前に、計画を作り直した直後なので、現在の状態）
        var fromTop = result.Failure == WriteFailure.Forbidden
            && (await context.Reader.GetSitesAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.SiteId == siteId)?.ParentId == 0;
        return result with { Message = Reword(result, parentId, fromTop) };
    }

    /// <summary>移動に合わせて、利用者向けの文言を補う（土台の文言では足りない 403・500）。</summary>
    /// <param name="result">Pleasanter の結果。</param>
    /// <param name="parentId">移動先（トップは 0）。</param>
    /// <param name="fromTop">移動するサイトが、サイトトップの直下か。</param>
    internal static string Reword(WriteResult result, long parentId, bool fromTop = false) => result.Failure switch
    {
        WriteFailure.Forbidden =>
            "Pleasanter の権限が足りないため、移動を拒否された。移動には、移動元の親（トップの直下なら不要）・移動するサイト・移動先（トップなら不要）の、"
            + "3 か所すべてで、操作する利用者にサイトの管理の権限が要る。"
            + (parentId == 0 ? "トップへの移動は、Pleasanter の利用者設定・サーバー設定（DisableTopSiteCreation）で制限されていることもある。" : string.Empty)
            + (fromTop ? "サイトトップの直下のサイトの移動は、Pleasanter のサーバー設定（DisableMovingFromTopSite）が有効だと、特権ユーザー以外は拒否される。" : string.Empty),
        WriteFailure.Rejected =>
            "Pleasanter が移動を拒否した。移動先が移動するサイトの子孫である、移動先がフォルダ以外である、などが考えられる。画面を読み込み直して、やり直すこと。",
        _ => result.Message,
    };

    private static (long SiteId, long ParentId) ParseRequest(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object
            || !request.TryGetProperty("siteId", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var siteId)
            || !request.TryGetProperty("parentId", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt64(out var parentId))
        {
            throw new ArgumentException("移動するサイト（siteId）と移動先（parentId。トップは 0）を、数値で指定すること。");
        }

        if (siteId <= 0)
        {
            throw new ArgumentException("移動するサイトの ID は、1 以上の数値で指定すること。");
        }

        if (parentId < 0)
        {
            throw new ArgumentException("移動先の ID は、0（トップ）以上の数値で指定すること。");
        }

        return (siteId, parentId);
    }

    private static WritePlan Rejected(string blocker) =>
        new(OperationKey, "サイトを移動できない。", [], [], [], [blocker], "{}");

    private static HashSet<long> Subtree(long root, ILookup<long, SiteNode> children)
    {
        var seen = new HashSet<long> { root };
        var stack = new Stack<long>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            foreach (var child in children[stack.Pop()])
            {
                if (seen.Add(child.SiteId))
                {
                    stack.Push(child.SiteId);
                }
            }
        }

        return seen;
    }

    private static string Describe(long id, IReadOnlyDictionary<long, SiteNode> byId) =>
        id == 0 ? $"{TopName}（ID 0）"
        : byId.TryGetValue(id, out var node) ? $"「{node.Title}」（ID {id}）"
        : $"見つからない（ID {id}）";

    /// <summary>ツリー上の位置（サイトトップ / 祖先 / … / 自分）。<paramref name="siteId"/> を <paramref name="parentId"/> の下に置いたとして。</summary>
    private static string PathOf(long siteId, long parentId, IReadOnlyDictionary<long, SiteNode> byId)
    {
        var names = new List<string>();
        var seen = new HashSet<long> { siteId };
        var current = parentId;
        while (current != 0 && byId.TryGetValue(current, out var node) && seen.Add(current))
        {
            names.Add(node.Title);
            current = node.ParentId;
        }

        names.Reverse();
        names.Insert(0, TopName);
        names.Add(byId[siteId].Title);
        return string.Join(" / ", names);
    }

    private static List<string> BuildNotices(
        SiteNode site,
        long parentId,
        SiteNode? destination,
        HashSet<long> subtree,
        IReadOnlyDictionary<long, SiteNode> byId,
        IReadOnlyList<SiteInheritance> inheritances)
    {
        var notices = new List<string>
        {
            "移動しても、権限・承継は変わらない。変わるのは、ツリー上の位置（親）だけである。移動先の権限を引き継ぐことはなく、利用者ごとの読み取りの可否も、移動の前後で変わらない。",
        };
        var inherit = inheritances.GroupBy(i => i.SiteId).ToDictionary(g => g.Key, g => g.First().InheritPermission);

        if (inherit.TryGetValue(site.SiteId, out var source))
        {
            if (source == site.SiteId)
            {
                notices.Add("このサイトは、個別の権限を持つ（承継していない）。移動しても、権限の行は変わらない。");
            }
            else
            {
                var name = byId.TryGetValue(source, out var s) ? $"「{s.Title}」（ID {source}）" : $"ID {source}";
                var extra = source == site.ParentId ? "（移動前の親である）" : subtree.Contains(source) ? string.Empty : "（移動するサイトの外のサイトである）";
                notices.Add(
                    $"このサイトは、{name}{extra}の権限を承継している。移動後も、承継元は{name}のままで、"
                    + $"{(parentId == 0 ? TopName : $"新しい親「{destination!.Title}」")}の権限にはならない。"
                    + "新しい親の権限に合わせるには、移動とは別に、承継元を変更すること。");
            }
        }

        var descendants = subtree.Where(id => id != site.SiteId).ToList();
        if (descendants.Count > 0)
        {
            var outside = descendants.Count(id => inherit.TryGetValue(id, out var src) && src != id && !subtree.Contains(src));
            var own = descendants.Count(id => inherit.TryGetValue(id, out var src) && src == id);
            notices.Add(
                $"配下のサイト {descendants.Count} 件も、そのまま一緒に移動する。"
                + $"うち {outside} 件は、移動するサイトの外のサイトの権限を承継している（移動後も同じサイトである）。個別の権限は {own} 件である。");
        }

        notices.Add(
            "Pleasanter は、移動元の親（トップの直下なら不要）・移動するサイト・移動先（トップなら不要）の 3 か所で、操作する利用者のサイトの管理の権限を確かめる。"
            + (parentId == 0 ? "トップへの移動は、Pleasanter の設定で制限されていることもある。" : string.Empty));
        return notices;
    }
}
