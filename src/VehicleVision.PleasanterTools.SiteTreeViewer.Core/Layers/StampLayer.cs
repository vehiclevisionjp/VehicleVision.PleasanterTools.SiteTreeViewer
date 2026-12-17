using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>作成者・更新者の利用者 ID が、DB の利用者の表（<c>Users</c>）で、どう見つかったか。</summary>
public enum StampUserState
{
    /// <summary>見つかり、有効。</summary>
    Active,

    /// <summary>見つかったが、無効（<c>Disabled</c>）。</summary>
    Disabled,

    /// <summary>設定したテナントの利用者に見つからない（削除済み・別のテナント・ID が 0 など）。</summary>
    NotFound,
}

/// <summary>
/// サイトの作成者・更新者。<c>Sites.Creator</c>・<c>Updator</c>（利用者 ID）と <c>CreatedTime</c>・<c>UpdatedTime</c> を、<c>Users</c> の名前に引き当てる。
/// 定義は <c>_documents/サイトの作成者・更新者.md</c>。
/// </summary>
public sealed class StampLayer : ILayer
{
    public const string LayerId = "stamp";

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "作成者・更新者",
        "history",
        "サイトの作成者・更新者と日時を示し、無効・見つからない利用者のサイトに印を付ける",
        95,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var stamps = await context.SiteStampsAsync(cancellationToken).ConfigureAwait(false);
        var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, stamps, users);
    }

    /// <summary>利用者 ID を、利用者の表に引き当てる。</summary>
    public static StampUserState Classify(int userId, IReadOnlyDictionary<int, UserInfo> users)
    {
        ArgumentNullException.ThrowIfNull(users);
        return !users.TryGetValue(userId, out var user) ? StampUserState.NotFound
            : user.Disabled ? StampUserState.Disabled
            : StampUserState.Active;
    }

    private static string Describe(int userId, IReadOnlyDictionary<int, UserInfo> users) =>
        users.TryGetValue(userId, out var user)
            ? (string.IsNullOrWhiteSpace(user.Name) ? user.LoginId : user.Name)
            : $"ID {userId}";

    private static string StateText(StampUserState state) => state switch
    {
        StampUserState.Disabled => "無効",
        StampUserState.NotFound => "見つからない",
        _ => "有効",
    };

    private static string StateIcon(StampUserState state) => state == StampUserState.Active ? "person" : "person_off";

    private static string Time(DateTime? value) => value is { } t ? t.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) : "（なし）";

    internal static LayerResult Build(IReadOnlyList<SiteNode> sites, IReadOnlyList<SiteStamp> stamps, IReadOnlyList<UserInfo> userList)
    {
        var inTree = sites.Select(s => s.SiteId).ToHashSet();
        var users = userList.GroupBy(u => u.UserId).ToDictionary(g => g.Key, g => g.First());
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var flagged = 0;

        foreach (var stamp in stamps.Where(s => inTree.Contains(s.SiteId)))
        {
            var creator = Classify(stamp.Creator, users);
            var updator = Classify(stamp.Updator, users);
            var items = new List<DetailItem>
            {
                new("作成者", $"{Describe(stamp.Creator, users)}（{StateText(creator)}）", StateIcon(creator)),
                new("作成日時", Time(stamp.CreatedTime), "event"),
                new("更新者", $"{Describe(stamp.Updator, users)}（{StateText(updator)}）", StateIcon(updator)),
                new("更新日時", Time(stamp.UpdatedTime), "update"),
            };
            details[stamp.SiteId] = [new DetailSection("作成者・更新者", items, "日時は DB の値のまま表示する（Pleasanter は UTC で保存する）")];

            var worst = creator == StampUserState.NotFound || updator == StampUserState.NotFound ? StampUserState.NotFound
                : creator == StampUserState.Disabled || updator == StampUserState.Disabled ? StampUserState.Disabled
                : StampUserState.Active;
            var mark = new NodeMark { SubLabel = $"更新: {Describe(stamp.Updator, users)}" };
            if (worst != StampUserState.Active)
            {
                flagged++;
                mark = mark with { Badge = new BadgeMark(worst == StampUserState.NotFound ? "利用者が見つからない" : "無効な利用者", "person_off") };
            }

            nodes[stamp.SiteId] = mark;
        }

        var notes = new List<string>
        {
            flagged > 0 ? $"作成者・更新者が、無効または見つからない利用者のサイトが {flagged} 件ある" : "作成者・更新者が、無効または見つからない利用者のサイトはない",
            "サブ行は更新者。作成者・日時は、詳細欄に出す。更新者・更新日時は、サイトの設定を保存したときに変わる。サイト内のレコードの更新では変わらない",
            "利用者は、設定したテナントの利用者の表で引き当てる。削除済み・別のテナントの利用者は「見つからない」。ゴミ箱のサイトは対象外",
        };
        return new LayerResult(LayerId, nodes, details, [], notes);
    }
}
