using System.Text.Json;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>スクリプト・サーバースクリプトの 1 件が、実際に働くか。</summary>
public enum ScriptState
{
    /// <summary>働く。</summary>
    Active,

    /// <summary>個別に停止している（<c>Disabled</c>）。</summary>
    Disabled,

    /// <summary>サイト全体で停止している（<c>ScriptsAllDisabled</c>・<c>ServerScriptsAllDisabled</c>）。</summary>
    AllDisabled,

    /// <summary>本文が空で、何も実行しない。</summary>
    EmptyBody,

    /// <summary>動く場所（スクリプト）・契機（サーバースクリプト）が 1 つも選ばれていない。</summary>
    NoTrigger,
}

/// <summary>スクリプトまたはサーバースクリプトの 1 件。<b>本文は持たない</b>（出力しない）。</summary>
public sealed record ScriptEntry(int Id, string Title, ScriptState State, IReadOnlyList<string> Targets, bool Shared, bool Background);

/// <summary>1 サイトの設定から取り出した、スクリプトの有無。<paramref name="Error"/> があれば、設定を読めなかった。</summary>
public sealed record SiteScripts(IReadOnlyList<ScriptEntry> Scripts, IReadOnlyList<ScriptEntry> ServerScripts, string? Error);

/// <summary>
/// スクリプト・サーバースクリプトの有無。サイトの設定（<c>Sites.SiteSettings</c>）の <c>Scripts</c>・<c>ServerScripts</c> を読み、
/// 件数と、動く場所・契機・状態を重ねる。定義は <c>_documents/スクリプトの有無.md</c>。本文は画面にも出さない。
/// </summary>
public sealed class ScriptLayer : ILayer
{
    public const string LayerId = "scripts";

    private static readonly (string Key, string Label)[] ScriptTargets =
    [
        ("All", "すべての画面"), ("New", "新規"), ("Edit", "編集"), ("Index", "一覧"), ("Calendar", "カレンダー"), ("Crosstab", "クロス集計"),
        ("Gantt", "ガントチャート"), ("BurnDown", "バーンダウンチャート"), ("TimeSeries", "時系列グラフ"), ("Analy", "分析"), ("Kamban", "カンバン"), ("ImageLib", "画像ライブラリ"),
    ];

    private static readonly string[] ServerTriggers =
    [
        "WhenloadingSiteSettings", "WhenViewProcessing", "WhenloadingRecord", "BeforeFormula", "AfterFormula", "BeforeCreate", "AfterCreate",
        "BeforeUpdate", "AfterUpdate", "BeforeDelete", "BeforeBulkDelete", "AfterDelete", "AfterBulkDelete", "BeforeOpeningPage", "BeforeOpeningRow",
    ];

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "スクリプト",
        "code",
        "スクリプト・サーバースクリプトがあるサイトに、働く件数と停止中の件数の印を付ける（本文は読まない・出さない）",
        90,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await context.ScriptCandidatesAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, candidates);
    }

    /// <summary>設定の JSON から、スクリプトの有無を取り出す。壊れた JSON は、例外にせず <see cref="SiteScripts.Error"/> で返す。</summary>
    public static SiteScripts Parse(string? siteSettings)
    {
        if (string.IsNullOrWhiteSpace(siteSettings))
        {
            return new SiteScripts([], [], null);
        }

        try
        {
            using var document = JsonDocument.Parse(siteSettings);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new SiteScripts([], [], "設定が JSON のオブジェクトではない");
            }

            var scripts = ReadList(root, "Scripts", Flag(root, "ScriptsAllDisabled"), isServer: false);
            var server = ReadList(root, "ServerScripts", Flag(root, "ServerScriptsAllDisabled"), isServer: true);
            return new SiteScripts(scripts, server, null);
        }
        catch (JsonException ex)
        {
            return new SiteScripts([], [], $"JSON を解釈できない（{ex.GetType().Name}）");
        }
    }

    private static bool Flag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.True;

    private static List<ScriptEntry> ReadList(JsonElement root, string name, bool allDisabled, bool isServer)
    {
        var list = new List<ScriptEntry>();
        if (!root.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = item.TryGetProperty("Id", out var idValue) && idValue.ValueKind == JsonValueKind.Number && idValue.TryGetInt32(out var parsed) ? parsed : 0;
            var title = Text(item, "Title");
            if (title.Length == 0 && isServer)
            {
                title = Text(item, "Name");
            }

            var shared = Flag(item, "Shared");
            var background = Flag(item, "Background");
            var targets = isServer
                ? ServerTriggers.Where(t => Flag(item, t)).ToList()
                : ScriptTargets.Where(t => Flag(item, t.Key)).Select(t => t.Label).ToList();
            var hasPlace = targets.Count > 0 || (isServer && (shared || background));
            var state = allDisabled ? ScriptState.AllDisabled
                : Flag(item, "Disabled") ? ScriptState.Disabled
                : string.IsNullOrWhiteSpace(Text(item, "Body")) ? ScriptState.EmptyBody
                : !hasPlace ? ScriptState.NoTrigger
                : ScriptState.Active;
            list.Add(new ScriptEntry(id, title, state, targets, shared, background));
        }

        return list;
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static string StateText(ScriptState state) => state switch
    {
        ScriptState.Active => "有効",
        ScriptState.Disabled => "停止中",
        ScriptState.AllDisabled => "サイト全体で停止中",
        ScriptState.EmptyBody => "本文なし",
        _ => "動く場所なし",
    };

    private static string StateIcon(ScriptState state) => state == ScriptState.Active ? "check_circle" : "block";

    private static string Short(string name, IReadOnlyList<ScriptEntry> list)
    {
        var active = list.Count(e => e.State == ScriptState.Active);
        return active > 0 ? $"{name} {active}" : $"{name}停止";
    }

    internal static LayerResult Build(IReadOnlyList<SiteNode> sites, IReadOnlyList<SiteSettingsRaw> candidates)
    {
        var inTree = sites.Select(s => s.SiteId).ToHashSet();
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var unreadable = 0;

        foreach (var candidate in candidates.Where(c => inTree.Contains(c.SiteId)))
        {
            var parsed = Parse(candidate.SiteSettings);
            if (parsed.Error is not null)
            {
                unreadable++;
                nodes[candidate.SiteId] = new NodeMark { SubLabel = "設定を読めない", Badge = new BadgeMark("不明", "error") };
                details[candidate.SiteId] = [new DetailSection("スクリプト", [new DetailItem("設定を読めない", parsed.Error, "error")])];
                continue;
            }

            if (parsed.Scripts.Count == 0 && parsed.ServerScripts.Count == 0)
            {
                continue;
            }

            var parts = new List<string>();
            var sections = new List<DetailSection>();
            if (parsed.Scripts.Count > 0)
            {
                parts.Add(Short("スクリプト", parsed.Scripts));
                sections.Add(Section("スクリプト（Scripts）", parsed.Scripts, "javascript", isServer: false));
            }

            if (parsed.ServerScripts.Count > 0)
            {
                parts.Add(Short("サーバー", parsed.ServerScripts));
                sections.Add(Section("サーバースクリプト（ServerScripts）", parsed.ServerScripts, "terminal", isServer: true));
            }

            var all = parsed.Scripts.Concat(parsed.ServerScripts).ToList();
            var activeTotal = all.Count(e => e.State == ScriptState.Active);
            var idle = all.Count - activeTotal;
            nodes[candidate.SiteId] = new NodeMark
            {
                SubLabel = string.Join("・", parts) + (activeTotal > 0 && idle > 0 ? $"（停止 {idle}）" : string.Empty),
                Badge = new BadgeMark(activeTotal > 0 ? $"有効 {activeTotal}" : "停止中", activeTotal > 0 ? "code" : "code_off"),
            };
            details[candidate.SiteId] = sections;
        }

        var notes = new List<string>();
        if (nodes.Count == 0)
        {
            notes.Add("スクリプト・サーバースクリプトは見つからない");
        }

        if (unreadable > 0)
        {
            notes.Add($"設定を読めないサイトが {unreadable} 件ある");
        }

        notes.Add("サイトの設定の分だけを見る。拡張スクリプト（パラメーターのファイル）・テナントのバックグラウンドサーバースクリプトは、DB にないので見ない");
        notes.Add("契約でスクリプト・サーバースクリプトが無効なら、「有効」でも働かない（契約は読まない）。ゴミ箱のサイトは対象外");
        return new LayerResult(LayerId, nodes, details, [], notes);
    }

    private static DetailSection Section(string title, IReadOnlyList<ScriptEntry> list, string icon, bool isServer)
    {
        var items = list.Select(e =>
        {
            var name = (e.Title.Length > 0 ? e.Title : "（無題）");
            var where = e.Targets.Count > 0 ? string.Join("・", e.Targets) : "（選択なし）";
            var extra = new List<string>();
            if (isServer && e.Shared)
            {
                extra.Add("共有");
            }

            if (isServer && e.Background)
            {
                extra.Add("バックグラウンド");
            }

            var place = isServer ? $"契機: {where}" : $"動く場所: {where}";
            var value = $"{StateText(e.State)}・{place}" + (extra.Count > 0 ? $"・{string.Join("・", extra)}" : string.Empty);
            return new DetailItem($"{(e.Id > 0 ? $"#{e.Id} " : string.Empty)}{name}", value, e.State == ScriptState.Active ? icon : StateIcon(e.State));
        }).ToList();
        return new DetailSection(title, items, "本文は読まない・出さない");
    }
}
