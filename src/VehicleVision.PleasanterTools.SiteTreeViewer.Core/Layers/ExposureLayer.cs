namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>全ユーザー（<c>Permissions.UserId = -1</c>）へ付与されている権限の強さ。</summary>
public enum ExposureLevel
{
    /// <summary>権限の種別が 0（実際には何も付与していない行）。</summary>
    None = 0,

    /// <summary>読み取り（メール送信・エクスポートを含む。データを変えられない）。</summary>
    Read = 1,

    /// <summary>作成・更新・削除・インポートのいずれかを含む（データを変えられる）。</summary>
    Write = 2,

    /// <summary>サイト管理・権限管理のいずれかを含む（設定・権限を変えられる）。</summary>
    Manage = 3,
}

/// <summary>
/// 公開・全ユーザーへの付与（情報の公開範囲）。<c>Sites.Publish</c> が付いたサイトと、<c>Permissions.UserId = -1</c> の行を持つサイト
/// （承継しているサイトは、承継元の行）に、権限の強さで区別した印を重ねる。定義は <c>_documents/公開・全ユーザーのレイヤー.md</c>。
/// </summary>
public sealed class ExposureLayer : ILayer
{
    public const string LayerId = "exposure";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "公開・全ユーザー",
        "public",
        "ログインなしの公開と、全ユーザーへの権限の付与があるサイトに、権限の強さで区別した印を付ける",
        40,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var inheritances = await context.InheritancesAsync(cancellationToken).ConfigureAwait(false);
        var rows = await context.PermissionsAsync(cancellationToken).ConfigureAwait(false);
        var publish = await context.PublishAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, inheritances, rows, publish);
    }

    /// <summary>種別のビットから、強さを決める。管理（<c>ManageSite</c>・<c>ManagePermission</c>）が最も強く、次が書き込み（作成・更新・削除・インポート）。</summary>
    public static ExposureLevel Classify(long permissionType)
    {
        if ((permissionType & (PermissionBits.ManageSite | PermissionBits.ManagePermission)) != 0)
        {
            return ExposureLevel.Manage;
        }

        if ((permissionType & (PermissionBits.Create | PermissionBits.Update | PermissionBits.Delete | PermissionBits.Import)) != 0)
        {
            return ExposureLevel.Write;
        }

        return (permissionType & ~(PermissionBits.ManageTenant | PermissionBits.ManageService)) != 0 ? ExposureLevel.Read : ExposureLevel.None;
    }

    private static string LevelText(ExposureLevel level) => level switch
    {
        ExposureLevel.Manage => "管理",
        ExposureLevel.Write => "更新以上",
        _ => "読み取り",
    };

    private static string LevelPhrase(ExposureLevel level) => level switch
    {
        ExposureLevel.Manage => "全ユーザーに管理権限",
        ExposureLevel.Write => "全ユーザーに更新以上",
        _ => "全ユーザーに読み取り",
    };

    private static string LevelIcon(ExposureLevel level) => level switch
    {
        ExposureLevel.Manage => "admin_panel_settings",
        ExposureLevel.Write => "edit",
        _ => "groups",
    };

    private static bool IsPublishable(string referenceType) =>
        referenceType is "Issues" or "Results" or "Wikis" or "Dashboards";

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteInheritance> inheritances,
        IReadOnlyList<PermissionRow> rows,
        IReadOnlyList<SitePublish> publish)
    {
        var byId = sites.ToDictionary(s => s.SiteId);
        var holderOf = inheritances.ToDictionary(i => i.SiteId, i => i.InheritPermission);
        var allUsersByHolder = rows
            .Where(r => r.UserId == -1 && Classify(r.PermissionType) != ExposureLevel.None)
            .GroupBy(r => r.ReferenceId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var published = publish.Where(p => p.Publish).Select(p => p.SiteId).ToHashSet();

        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var anyPublish = false;

        foreach (var site in sites)
        {
            var holder = holderOf.GetValueOrDefault(site.SiteId, site.SiteId);
            var own = holder == site.SiteId;
            var allUsers = allUsersByHolder.GetValueOrDefault(holder) ?? [];
            var isPublic = published.Contains(site.SiteId);
            if (!isPublic && allUsers.Count == 0)
            {
                continue;
            }

            anyPublish |= isPublic;
            var level = allUsers.Count == 0 ? ExposureLevel.None : Classify(allUsers.Aggregate(0L, (acc, r) => acc | r.PermissionType));
            var parts = new List<string>();
            var items = new List<DetailItem>();
            if (isPublic)
            {
                parts.Add("公開");
                items.Add(new DetailItem("公開（Sites.Publish）", "ログインなしで読み取れる（読み取りのみ）", "public"));
            }

            if (level != ExposureLevel.None)
            {
                parts.Add($"全員: {LevelText(level)}");
                foreach (var row in allUsers.OrderBy(r => r.PermissionType))
                {
                    var rowLevel = Classify(row.PermissionType);
                    items.Add(new DetailItem(
                        $"全ユーザー: {LevelText(rowLevel)}（{(own ? "このサイトの" : $"承継元 ID {holder} の")}権限の行）",
                        PermissionBits.Describe(row.PermissionType),
                        LevelIcon(rowLevel)));
                }
            }

            var sub = string.Join("・", parts) + (level != ExposureLevel.None && !own ? "（承継）" : string.Empty);
            var (state, icon, label) = (isPublic, level) switch
            {
                (_, ExposureLevel.Manage) => ("deny", LevelIcon(ExposureLevel.Manage), LevelPhrase(ExposureLevel.Manage)),
                (_, ExposureLevel.Write) => ("deny", LevelIcon(ExposureLevel.Write), LevelPhrase(ExposureLevel.Write)),
                (true, _) => ("warn", "public", "公開（ログインなしで読み取れる）"),
                _ => ("unknown", LevelIcon(ExposureLevel.Read), LevelPhrase(ExposureLevel.Read)),
            };
            nodes[site.SiteId] = new NodeMark
            {
                SubLabel = sub,
                Corner = new CornerMark(state, icon, isPublic && level != ExposureLevel.None ? $"{label}（公開も付いている）" : label),
            };

            var title = own || level == ExposureLevel.None
                ? "公開・全ユーザーへの付与"
                : byId.TryGetValue(holder, out var holderSite)
                    ? $"公開・全ユーザーへの付与（権限は {holderSite.Title} から承継）"
                    : $"公開・全ユーザーへの付与（承継元 ID {holder}）";
            var note = isPublic && !IsPublishable(site.ReferenceType)
                ? "このサイトの種類は、画面から公開を設定できない（値だけが付いている）"
                : null;
            details[site.SiteId] = [new DetailSection(title, items, note)];
        }

        var notes = new List<string>();
        if (nodes.Count == 0)
        {
            notes.Add("公開・全ユーザーへの付与は見つからない");
        }

        if (anyPublish)
        {
            notes.Add("公開は、テナントの契約で公開の機能が無効なら、値が付いていても働かない（契約の設定は読まない）");
        }

        return new LayerResult(LayerId, nodes, details, [], notes);
    }
}
