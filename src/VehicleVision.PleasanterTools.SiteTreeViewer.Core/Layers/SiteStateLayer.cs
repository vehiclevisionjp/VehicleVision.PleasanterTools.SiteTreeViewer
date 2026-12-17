using System.Globalization;
using System.Text.Json;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>サイトの設定の JSON から取り出した、状態に関わる設定。<paramref name="Error"/> があれば、設定を読めなかった。</summary>
public sealed record SiteStateSettings(bool AllowLockTable, bool HistoryOnGrid, string? Error);

/// <summary>
/// サイトの状態（テーブルのロック・サイトの設定のキャッシュ・一覧への履歴の表示・ロックの許可）。
/// 状態の列（<c>Sites.LockedTime</c>・<c>LockedUser</c>・<c>EnableSsCache</c>・<c>Ver</c>）と、設定の JSON（<c>AllowLockTable</c>・<c>HistoryOnGrid</c>）を読む。
/// 定義は <c>_documents/サイトの状態.md</c>。
/// </summary>
public sealed class SiteStateLayer : ILayer
{
    public const string LayerId = "sitestate";

    /// <summary>Pleasanter の <c>General.json</c> の既定（<c>MinTime</c>・<c>MaxTime</c>）。ロックの時刻がこの範囲にあるときだけロック中とする。</summary>
    private static readonly DateTime MinTime = new(1900, 1, 1);

    private static readonly DateTime MaxTime = new(2100, 1, 1);

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "サイトの状態",
        "tune",
        "ロック中・キャッシュ有効・履歴を一覧に表示・ロックを許可しているサイトに印を付ける（読み取りだけ）",
        120,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var states = await context.SiteStatesAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await context.SiteStateSettingsAsync(cancellationToken).ConfigureAwait(false);
        var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, states, candidates, users);
    }

    /// <summary>ロック中か。利用者が実在の利用者（0・null でない）で、ロックの時刻が範囲にある（Pleasanter の <c>SiteSettings.LockedTable()</c> と同じ。匿名の利用者は、ロックできないので、考えない）。</summary>
    public static bool IsLocked(DateTime? lockedTime, int? lockedUser) =>
        lockedTime is { } time && time >= MinTime && time <= MaxTime
        && lockedUser is > 0;

    /// <summary>設定の JSON から、状態に関わる設定を取り出す。壊れた JSON は、例外にせず <see cref="SiteStateSettings.Error"/> で返す。</summary>
    public static SiteStateSettings Parse(string? siteSettings)
    {
        if (string.IsNullOrWhiteSpace(siteSettings))
        {
            return new SiteStateSettings(false, false, null);
        }

        try
        {
            using var document = JsonDocument.Parse(siteSettings);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new SiteStateSettings(false, false, "設定が JSON のオブジェクトではない");
            }

            return new SiteStateSettings(Flag(root, "AllowLockTable"), Flag(root, "HistoryOnGrid"), null);
        }
        catch (JsonException ex)
        {
            return new SiteStateSettings(false, false, $"JSON を解釈できない（{ex.GetType().Name}）");
        }
    }

    private static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteStateRow> states,
        IReadOnlyList<SiteSettingsRaw> candidates,
        IReadOnlyList<UserInfo> users)
    {
        var inTree = sites.Select(s => s.SiteId).ToHashSet();
        var settings = new Dictionary<long, SiteStateSettings>();
        var unreadable = 0;
        foreach (var candidate in candidates.Where(c => inTree.Contains(c.SiteId)))
        {
            var parsed = Parse(candidate.SiteSettings);
            if (parsed.Error is not null)
            {
                unreadable++;
                continue;
            }

            settings[candidate.SiteId] = parsed;
        }

        var names = users.GroupBy(u => u.UserId).ToDictionary(g => g.Key, g => g.First());
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var locked = 0;
        var cached = 0;
        var history = 0;
        var allowed = 0;

        foreach (var state in states.Where(s => inTree.Contains(s.SiteId)))
        {
            settings.TryGetValue(state.SiteId, out var setting);
            var isLocked = IsLocked(state.LockedTime, state.LockedUser);
            var parts = new List<string>();
            var items = new List<DetailItem>();
            if (isLocked)
            {
                locked++;
                parts.Add("ロック中");
                items.Add(new DetailItem("ロック", LockText(state, names), "lock"));
            }
            else if (setting?.AllowLockTable == true)
            {
                allowed++;
                parts.Add("ロック許可");
                items.Add(new DetailItem("ロック", "許可している（いまはロックされていない）", "lock_open"));
            }

            if (state.EnableSsCache)
            {
                cached++;
                parts.Add("キャッシュ");
                items.Add(new DetailItem("サイトの設定のキャッシュ", "有効", "cached"));
            }

            if (setting?.HistoryOnGrid == true)
            {
                history++;
                parts.Add("履歴を一覧に表示");
                items.Add(new DetailItem("履歴", "一覧に履歴を表示する設定", "history"));
            }

            if (parts.Count == 0)
            {
                continue;
            }

            items.Add(new DetailItem("版", $"{state.Ver}（サイトの設定を保存した回数に応じて増える）", "tag"));
            nodes[state.SiteId] = new NodeMark
            {
                SubLabel = string.Join("・", parts),
                Badge = isLocked ? new BadgeMark("ロック中", "lock") : new BadgeMark($"状態 {parts.Count}", "tune"),
            };
            details[state.SiteId] = [new DetailSection("サイトの状態", items)];
        }

        var notes = new List<string>();
        if (nodes.Count == 0)
        {
            notes.Add("ロック・キャッシュ・履歴の表示・ロックの許可のあるサイトは見つからない");
        }
        else
        {
            notes.Add($"ロック中 {locked}・キャッシュ有効 {cached}・履歴を一覧に表示 {history}・ロック許可（未ロック） {allowed}");
        }

        if (unreadable > 0)
        {
            notes.Add($"設定を読めないサイトが {unreadable} 件ある（ロックの許可・履歴の表示は判定できない）");
        }

        notes.Add("キャッシュは、サイトの設定。パラメーターの AllowSsCache（契約・パラメーター）が無効なら、有効でも働かない（読まない）。公開のページ・API の呼び出しには効かない");
        notes.Add("履歴の中身（Sites_history・レコードの履歴）は読まない。承継されない、サイトごとの状態。ゴミ箱のサイトは対象外");
        return new LayerResult(LayerId, nodes, details, [], notes);
    }

    private static string LockText(SiteStateRow state, Dictionary<int, UserInfo> names)
    {
        var who = state.LockedUser is { } id && names.TryGetValue(id, out var user)
            ? (user.Name.Length > 0 ? user.Name : user.LoginId)
            : $"利用者 #{state.LockedUser}（見つからない）";
        var time = state.LockedTime?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;
        return $"{who}・{time}";
    }
}
