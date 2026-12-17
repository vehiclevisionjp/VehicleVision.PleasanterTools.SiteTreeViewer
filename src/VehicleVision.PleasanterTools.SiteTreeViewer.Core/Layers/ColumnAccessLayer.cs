namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 項目（列）の権限・アクセス制御の設定の有無。<c>SiteSettings</c> の <c>Read・Create・UpdateColumnAccessControls</c> に、
/// 既定と違う設定があるサイトに、件数のピルと詳細欄の内訳を重ねる。定義は <c>_documents/項目の権限のレイヤー.md</c>。
/// 項目の権限は、サイトごとの設定で、承継（<c>InheritPermission</c>）の対象ではない。
/// </summary>
public sealed class ColumnAccessLayer : ILayer
{
    public const string LayerId = "columnaccess";

    private static readonly string[] KindOrder = ["Read", "Create", "Update"];

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "項目の権限",
        "view_column",
        "項目（列）の読み取り・作成・更新に、権限・アクセス制御の設定があるサイトに印を付ける（権限の抜け道の点検）",
        70,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var reader = context.Reader as Data.IColumnAccessReader
            ?? throw new InvalidOperationException("The reader cannot read the column access settings.");
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await reader.GetColumnAccessCandidatesAsync(cancellationToken).ConfigureAwait(false);
        var depts = await context.DeptsAsync(cancellationToken).ConfigureAwait(false);
        var groups = await context.GroupsAsync(cancellationToken).ConfigureAwait(false);
        var users = await context.UsersAsync(cancellationToken).ConfigureAwait(false);
        return Build(sites, candidates, new PrincipalNames(depts, groups, users));
    }

    private static string KindText(string kind) => kind switch
    {
        "Read" => "読み取り",
        "Create" => "作成",
        _ => "更新",
    };

    private static string KindIcon(string kind) => kind switch
    {
        "Read" => "visibility",
        "Create" => "add_circle",
        _ => "edit",
    };

    /// <summary>権限の種別の文言。<see cref="PermissionBits"/> にない上位のビット（テナント管理・サービス管理）も書く。</summary>
    internal static string TypeText(long type)
    {
        var names = PermissionBits.Names(type).ToList();
        if ((type & PermissionBits.ManageTenant) != 0)
        {
            names.Add("テナント管理");
        }

        if ((type & PermissionBits.ManageService) != 0)
        {
            names.Add("サービス管理");
        }

        return string.Join("・", names);
    }

    /// <summary>1 件の設定を、「誰が許可されるか」の文言にする。</summary>
    internal static string Targets(ColumnAccessRule rule, PrincipalNames names)
    {
        if (rule.IsOpen)
        {
            return "制限なし（既定の制限を外している）";
        }

        var parts = new List<string>();
        foreach (var id in rule.Depts)
        {
            parts.Add($"組織: {names.Describe(new PermissionRow(0, id, 0, 0, 0)).Name}");
        }

        foreach (var id in rule.Groups)
        {
            parts.Add($"グループ: {names.Describe(new PermissionRow(0, 0, id, 0, 0)).Name}");
        }

        foreach (var id in rule.Users)
        {
            parts.Add(id == -1
                ? "全ユーザー（ログイン済みの全員。実質、制限にならない）"
                : $"ユーザー: {names.Describe(new PermissionRow(0, 0, 0, id, 0)).Name}");
        }

        foreach (var column in rule.RecordUsers)
        {
            parts.Add($"レコードの {column} に入っている利用者");
        }

        if (rule.Type != 0)
        {
            parts.Add($"サイトの権限に {TypeText(rule.Type)} をすべて含む利用者");
        }

        return string.Join("、", parts);
    }

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteSettingsRaw> candidates,
        PrincipalNames names)
    {
        var byId = sites.ToDictionary(s => s.SiteId);
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();
        var unreadable = 0;

        foreach (var candidate in candidates)
        {
            // ゴミ箱のサイトは Sites に無いので、ツリーに無い。対象にしない
            if (!byId.ContainsKey(candidate.SiteId))
            {
                continue;
            }

            var extracted = ColumnAccessExtractor.Extract(candidate.SiteSettings);
            if (extracted.Error is not null)
            {
                unreadable++;
                continue;
            }

            if (extracted.Rules.Count == 0)
            {
                continue;
            }

            var rules = extracted.Rules
                .OrderBy(r => Array.IndexOf(KindOrder, r.Kind))
                .ThenBy(r => r.ColumnName, StringComparer.Ordinal)
                .ToList();
            var columns = rules.Select(r => r.ColumnName).Distinct(StringComparer.Ordinal).Count();
            var counts = KindOrder
                .Select(k => (Kind: k, Count: rules.Count(r => r.Kind == k)))
                .Where(c => c.Count > 0)
                .Select(c => $"{KindText(c.Kind)} {c.Count}");

            nodes[candidate.SiteId] = new NodeMark
            {
                SubLabel = "項目の権限: " + string.Join("・", counts),
                Badge = new BadgeMark($"{columns}", "view_column"),
            };

            var items = rules
                .Select(r => new DetailItem(
                    $"{KindText(r.Kind)}: {(r.Label is null || r.Label == r.ColumnName ? r.ColumnName : $"{r.ColumnName}（{r.Label}）")}",
                    Targets(r, names),
                    KindIcon(r.Kind)))
                .ToList();
            details[candidate.SiteId] =
            [
                new DetailSection(
                    $"項目（列）の権限（{columns} 項目）",
                    items,
                    "列ごとに、ここに書いた条件のどれかに当てはまる利用者だけが、読み取り・作成・更新できる（サイトの権限とは別の制限）。条件がない列は、サイトの権限のとおり"),
            ];
        }

        var notes = new List<string>();
        if (nodes.Count == 0)
        {
            notes.Add("項目の権限の設定があるサイトは見つからない");
        }

        if (unreadable > 0)
        {
            notes.Add($"設定の JSON を読めないサイトが {unreadable} 件ある（それらは印を付けられない）");
        }

        return new LayerResult(LayerId, nodes, details, [], notes);
    }
}
