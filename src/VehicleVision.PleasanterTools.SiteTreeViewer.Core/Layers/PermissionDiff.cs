using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>差分の 1 行の種類。</summary>
internal enum RowDiffKind
{
    /// <summary>左（比べる側）にだけ、その相手の権限がある。</summary>
    LeftOnly,

    /// <summary>右（比べられる側）にだけ、その相手の権限がある。</summary>
    RightOnly,

    /// <summary>両方にあるが、権限のビットが違う。</summary>
    BitsDiffer,
}

/// <summary>相手ごとの差分 1 行。</summary>
internal sealed record RowDiff(PermissionPrincipal Principal, RowDiffKind Kind, long LeftBits, long RightBits)
{
    /// <summary>左にだけあるビット。</summary>
    public long LeftOnlyBits => LeftBits & ~RightBits;

    /// <summary>右にだけあるビット。</summary>
    public long RightOnlyBits => RightBits & ~LeftBits;
}

/// <summary>2 つの権限の行の集まりの比較結果。</summary>
/// <param name="Differences">違いのある相手（全ユーザー・組織・グループ・利用者の順、ID 順）。</param>
/// <param name="SameCount">同じ権限の相手の数。</param>
/// <param name="LeftUnreadable">左の、相手を解釈できない行（比較に含めない）。</param>
/// <param name="RightUnreadable">右の、相手を解釈できない行（比較に含めない）。</param>
internal sealed record PermissionComparison(IReadOnlyList<RowDiff> Differences, int SameCount, int LeftUnreadable, int RightUnreadable)
{
    public bool IsSame => Differences.Count == 0;

    public int LeftOnlyCount => Differences.Count(d => d.Kind == RowDiffKind.LeftOnly);

    public int RightOnlyCount => Differences.Count(d => d.Kind == RowDiffKind.RightOnly);

    public int BitsDifferCount => Differences.Count(d => d.Kind == RowDiffKind.BitsDiffer);
}

/// <summary>差分の説明 1 行（画面の詳細欄の項目にも、承継の操作のプレビューの注意にも使う）。</summary>
internal sealed record DiffLine(string Label, string Value, string Icon);

/// <summary>1 つの権限の行の集まりを読める利用者（<see cref="Readers"/>）と、可否を決められない利用者（<see cref="Undecidable"/>）。利用者の ID の集合。</summary>
internal sealed record ReaderSet(HashSet<int> Readers, HashSet<int> Undecidable);

/// <summary>2 つの権限の行の集まりのあいだで、読み取りの可否が変わる利用者。決められない利用者は、読める・読めないを断定せず、数だけ返す。</summary>
internal sealed record ReaderChange(IReadOnlyList<UserInfo> Lost, IReadOnlyList<UserInfo> Gained, int Undecidable);

/// <summary>
/// 権限の差分（Issue #50）の、純粋な計算。2 つのサイトの権限の違いを示すレイヤー（<see cref="PermissionDiffLayer"/>）と、
/// 書き込みの承継の切断・復活のプレビュー（<c>InheritPermissionOperation</c>）が、同じ計算を共有する。DB は読まない。
/// 定義は <c>_documents/権限の差分.md</c>。
/// </summary>
/// <remarks>
/// <b>比較の単位</b>は、相手（利用者・グループ・組織。利用者 -1 は全ユーザー）ごとの、権限のビットの和。Pleasanter は、同じサイトの行を OR して権限にするため、
/// 同じ相手の行が複数あれば和にする。ビットが 0 の行は、何も付与しないので、行が無いのと同じに扱う。
/// 承継しているサイトは、承継元の行を実効の権限として比べる（呼び出し側が、実効の行を渡す）。
/// </remarks>
internal static class PermissionDiff
{
    /// <summary>説明に並べる行の上限。</summary>
    public const int LineLimit = 30;

    /// <summary>
    /// 比べる。左・右とも、相手ごとの和（0 のビットは行なしと同じ）にして突き合わせる。相手を解釈できない行は、比較に含めず、数だけ返す。
    /// </summary>
    public static PermissionComparison Compare(IEnumerable<PermissionRow> left, IEnumerable<PermissionRow> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var l = Effective(left, out var leftUnreadable);
        var r = Effective(right, out var rightUnreadable);
        var diffs = new List<RowDiff>();
        var same = 0;
        foreach (var principal in l.Keys.Concat(r.Keys).Distinct())
        {
            var hasL = l.TryGetValue(principal, out var lb);
            var hasR = r.TryGetValue(principal, out var rb);
            if (hasL && hasR)
            {
                if (lb == rb)
                {
                    same++;
                }
                else
                {
                    diffs.Add(new RowDiff(principal, RowDiffKind.BitsDiffer, lb, rb));
                }
            }
            else if (hasL)
            {
                diffs.Add(new RowDiff(principal, RowDiffKind.LeftOnly, lb, 0));
            }
            else
            {
                diffs.Add(new RowDiff(principal, RowDiffKind.RightOnly, 0, rb));
            }
        }

        diffs.Sort((a, b) => Order(a.Principal).CompareTo(Order(b.Principal)) is var c and not 0 ? c : a.Principal.Id.CompareTo(b.Principal.Id));
        return new PermissionComparison(diffs, same, leftUnreadable, rightUnreadable);
    }

    /// <summary>相手ごとの、権限のビットの和（0 は除く）。</summary>
    private static Dictionary<PermissionPrincipal, long> Effective(IEnumerable<PermissionRow> rows, out int unreadable)
    {
        var result = new Dictionary<PermissionPrincipal, long>();
        foreach (var grant in SitePermissionPlanner.FromRows(rows, out unreadable))
        {
            if (grant.Bits != 0)
            {
                result[grant.Principal] = grant.Bits;
            }
        }

        return result;
    }

    /// <summary>全ユーザー・組織・グループ・利用者の順。</summary>
    private static int Order(PermissionPrincipal p) => p.Kind switch
    {
        PermissionPrincipalKind.User when p.Id == -1 => 0,
        PermissionPrincipalKind.Dept => 1,
        PermissionPrincipalKind.Group => 2,
        _ => 3,
    };

    /// <summary>
    /// 比較の結果を、説明の行にする。先頭は概要（件数）、続いて違いのある相手ごとの行（<see cref="LineLimit"/> まで。超えたら「ほか n 件」）。
    /// </summary>
    /// <param name="comparison">比較の結果。</param>
    /// <param name="names">相手の名前の解決。</param>
    /// <param name="leftName">左の呼び方（例: このサイト）。</param>
    /// <param name="rightName">右の呼び方（例: 基準のサイト）。</param>
    public static List<DiffLine> Lines(PermissionComparison comparison, PrincipalNames names, string leftName, string rightName)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        ArgumentNullException.ThrowIfNull(names);
        var lines = new List<DiffLine>();
        if (comparison.IsSame)
        {
            lines.Add(new DiffLine("違い", $"なし（権限の行が同じ。相手 {comparison.SameCount.ToString(CultureInfo.InvariantCulture)} 件）", "check_circle"));
        }
        else
        {
            lines.Add(new DiffLine(
                "違い",
                $"{leftName}だけ {comparison.LeftOnlyCount} 件・{rightName}だけ {comparison.RightOnlyCount} 件・権限の強さが違う {comparison.BitsDifferCount} 件（同じ {comparison.SameCount} 件）",
                "difference"));
        }

        var rows = comparison.Differences
            .Select(d => (Diff: d, Row: SitePermissionPlanner.ToRow(0, new PermissionGrant(d.Principal, d.Kind == RowDiffKind.RightOnly ? d.RightBits : d.LeftBits))))
            .Select(x => (x.Diff, Described: names.Describe(x.Row)))
            .OrderBy(x => Order(x.Diff.Principal))
            .ThenBy(x => x.Described.Name, StringComparer.Ordinal)
            .ThenBy(x => x.Diff.Principal.Id)
            .ToList();
        foreach (var (diff, described) in rows.Take(LineLimit))
        {
            lines.Add(new DiffLine($"{described.Kind}: {described.Name}", RowText(diff, leftName, rightName), RowIcon(diff.Kind)));
        }

        if (rows.Count > LineLimit)
        {
            lines.Add(new DiffLine("　", $"ほか {rows.Count - LineLimit} 件", "more_horiz"));
        }

        if (comparison.LeftUnreadable > 0 || comparison.RightUnreadable > 0)
        {
            lines.Add(new DiffLine(
                "相手を解釈できない行",
                $"{leftName} {comparison.LeftUnreadable} 件・{rightName} {comparison.RightUnreadable} 件（相手の指定がないため、比較に含めない）",
                "help"));
        }

        return lines;
    }

    private static string RowIcon(RowDiffKind kind) => kind switch
    {
        RowDiffKind.LeftOnly => "arrow_back",
        RowDiffKind.RightOnly => "arrow_forward",
        _ => "swap_horiz",
    };

    private static string RowText(RowDiff diff, string leftName, string rightName) => diff.Kind switch
    {
        RowDiffKind.LeftOnly => $"{leftName}だけ: {BitsText(diff.LeftBits)}",
        RowDiffKind.RightOnly => $"{rightName}だけ: {BitsText(diff.RightBits)}",
        _ => $"権限の強さが違う: {leftName} {BitsText(diff.LeftBits)} ／ {rightName} {BitsText(diff.RightBits)}"
            + $"（{leftName}だけ: {Names(diff.LeftOnlyBits)}、{rightName}だけ: {Names(diff.RightOnlyBits)}）",
    };

    private static string Names(long bits) => bits == 0 ? "なし" : string.Join("・", PermissionBits.Names(bits));

    private static string BitsText(long bits) => $"{PermissionBits.Describe(bits)} [{bits.ToString(CultureInfo.InvariantCulture)}]";

    /// <summary>
    /// 利用者の評価器をそろえて、権限の行の集まりごとに、読める利用者を求める（利用者のアクセスと同じ規則。<see cref="AccessEvaluator"/>）。
    /// 無効な利用者は対象にしない。
    /// </summary>
    internal sealed class ReaderEvaluation
    {
        private readonly List<(UserInfo User, AccessEvaluator Evaluator)> _evaluators;

        public ReaderEvaluation(
            IEnumerable<UserInfo> users,
            IReadOnlyList<DeptInfo> depts,
            IReadOnlyList<GroupInfo> groups,
            IReadOnlyList<GroupMember> members)
        {
            ArgumentNullException.ThrowIfNull(users);
            _evaluators = [.. users.Where(u => !u.Disabled).Select(u => (u, new AccessEvaluator(u, depts, groups, members)))];
        }

        /// <summary>対象の（有効な）利用者の数。</summary>
        public int UserCount => _evaluators.Count;

        /// <summary>行の集まりを、読める利用者と、決められない利用者に分ける。</summary>
        public ReaderSet ReadersOf(IEnumerable<PermissionRow> rows)
        {
            ArgumentNullException.ThrowIfNull(rows);
            var list = rows as IReadOnlyList<PermissionRow> ?? [.. rows];
            var readers = new HashSet<int>();
            var undecidable = new HashSet<int>();
            foreach (var (user, evaluator) in _evaluators)
            {
                var result = evaluator.Evaluate(list);
                if (result.CanRead)
                {
                    readers.Add(user.UserId);
                }
                else if (result.Undecidable)
                {
                    undecidable.Add(user.UserId);
                }
            }

            return new ReaderSet(readers, undecidable);
        }

        /// <summary>
        /// 変更の前後で、読み取りの可否が変わる利用者。どちらかの側で決められない利用者は、断定せず、数だけに入れる（承継の操作のプレビューと同じ）。
        /// 利用者の並びは、評価器をそろえたときの並び（呼び出し側の利用者の並び）のまま。
        /// </summary>
        public ReaderChange Change(ReaderSet before, ReaderSet after)
        {
            ArgumentNullException.ThrowIfNull(before);
            ArgumentNullException.ThrowIfNull(after);
            var lost = new List<UserInfo>();
            var gained = new List<UserInfo>();
            var undecidable = 0;
            foreach (var (user, _) in _evaluators)
            {
                var id = user.UserId;
                if (before.Undecidable.Contains(id) || after.Undecidable.Contains(id))
                {
                    undecidable++;
                    continue;
                }

                var was = before.Readers.Contains(id);
                var will = after.Readers.Contains(id);
                if (was && !will)
                {
                    lost.Add(user);
                }
                else if (!was && will)
                {
                    gained.Add(user);
                }
            }

            return new ReaderChange(lost, gained, undecidable);
        }
    }

    /// <summary>変更の前後の行で、読み取りの可否が変わる利用者（1 回きりの計算。レイヤーは <see cref="ReaderEvaluation"/> を使い回す）。</summary>
    public static ReaderChange ReaderChanges(
        IReadOnlyList<PermissionRow> before,
        IReadOnlyList<PermissionRow> after,
        IReadOnlyList<UserInfo> users,
        IReadOnlyList<DeptInfo> depts,
        IReadOnlyList<GroupInfo> groups,
        IReadOnlyList<GroupMember> members)
    {
        var evaluation = new ReaderEvaluation(users, depts, groups, members);
        return evaluation.Change(evaluation.ReadersOf(before), evaluation.ReadersOf(after));
    }
}
