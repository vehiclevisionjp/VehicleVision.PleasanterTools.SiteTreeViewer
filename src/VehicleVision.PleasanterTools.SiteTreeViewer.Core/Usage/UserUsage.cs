using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Usage;

/// <summary>
/// 利用者の使用状況の列（<c>Users</c>）。<b>秘密の列（<c>Password</c>・<c>ApiKey</c>・<c>SecretKey</c>・<c>SecondaryAuthenticationCode</c> など）は含めない</b>。
/// 時刻は、Pleasanter が保存した値のまま（時間帯の変換はしない）。未設定は、Pleasanter の既定値（1900 年より前）か <c>null</c>。
/// </summary>
public sealed record UserUsageRow(
    int UserId,
    string LoginId,
    string Name,
    int DeptId,
    bool Disabled,
    bool Lockout,
    int LockoutCounter,
    int NumberOfDenial,
    DateTime? LastLoginTime,
    int NumberOfLogins,
    DateTime? PasswordExpirationTime,
    bool EnableSecondaryAuthentication);

/// <summary>全体の指標。割合の分母は、無効でない（有効な）利用者。</summary>
public sealed record UsageMetrics(
    int Total,
    int Active,
    int Disabled,
    int RecentLogins,
    int LongLogins,
    int NeverLoggedIn,
    int Locked,
    int PasswordExpired,
    int SecondaryAuthentication);

/// <summary>表の 1 行。判定の印は、しきい値（日数）と現在時刻で決めた値。</summary>
public sealed record UsageUser(
    int UserId,
    string LoginId,
    string Name,
    int DeptId,
    string DeptName,
    bool Disabled,
    bool Locked,
    int LockoutCounter,
    int NumberOfDenial,
    DateTime? LastLoginTime,
    int NumberOfLogins,
    DateTime? PasswordExpirationTime,
    bool PasswordExpired,
    bool SecondaryAuthentication,
    bool NeverLoggedIn,
    bool RecentLogin,
    bool LongLogin);

/// <summary>組織別の集計（有効な利用者だけ）。</summary>
public sealed record UsageDept(int DeptId, string DeptName, int Active, int RecentLogins, int LongLogins, int NeverLoggedIn);

public sealed record UserUsageReport(
    DateTime GeneratedAt,
    int RecentDays,
    int LongDays,
    UsageMetrics Metrics,
    IReadOnlyList<UsageUser> Users,
    IReadOnlyList<UsageDept> Depts,
    IReadOnlyList<string> Notes);

/// <summary>
/// 利用者の使用状況の集計。定義は <c>_documents/利用者の使用状況.md</c>。
/// 「使っていない」とは断定せず、「ログインの記録がない」「N 日以上ログインの記録がない」として扱う。
/// </summary>
public static class UserUsageBuilder
{
    public const int MaxDays = 3650;

    private static readonly DateTime MinTime = new(1900, 1, 1);
    private static readonly DateTime MaxTime = new(2100, 1, 1);

    /// <summary>Pleasanter の <c>InRange</c>（<c>Parameters.General</c> の <c>MinTime</c>・<c>MaxTime</c> の既定値）と同じ。範囲外は未設定として扱う。</summary>
    public static bool IsSet(DateTime? time) => time is { } t && t >= MinTime && t <= MaxTime;

    public static UserUsageReport Build(
        IReadOnlyList<UserUsageRow> rows,
        IReadOnlyList<DeptInfo> depts,
        DateTime now,
        int recentDays,
        int longDays)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(depts);
        if (recentDays is < 1 or > MaxDays || longDays is < 1 or > MaxDays)
        {
            throw new ArgumentOutOfRangeException(nameof(recentDays), "The days must be between 1 and " + MaxDays + ".");
        }

        var recentFrom = now.AddDays(-recentDays);
        var longFrom = now.AddDays(-longDays);
        var deptNames = depts.ToDictionary(d => d.DeptId, d => d.DeptName);

        var users = rows
            .Select(r =>
            {
                var set = IsSet(r.LastLoginTime);
                var expirationSet = IsSet(r.PasswordExpirationTime);
                return new UsageUser(
                    r.UserId,
                    r.LoginId,
                    r.Name,
                    r.DeptId,
                    DeptName(deptNames, r.DeptId),
                    r.Disabled,
                    r.Lockout,
                    r.LockoutCounter,
                    r.NumberOfDenial,
                    set ? r.LastLoginTime : null,
                    r.NumberOfLogins,
                    expirationSet ? r.PasswordExpirationTime : null,
                    expirationSet && r.PasswordExpirationTime <= now,
                    r.EnableSecondaryAuthentication,
                    !set,
                    set && r.LastLoginTime >= recentFrom,
                    set && r.LastLoginTime >= longFrom);
            })
            .OrderBy(u => u.NeverLoggedIn ? 1 : 0)
            .ThenByDescending(u => u.LastLoginTime)
            .ThenBy(u => u.UserId)
            .ToList();

        var active = users.Where(u => !u.Disabled).ToList();
        var metrics = new UsageMetrics(
            users.Count,
            active.Count,
            users.Count - active.Count,
            active.Count(u => u.RecentLogin),
            active.Count(u => u.LongLogin),
            active.Count(u => u.NeverLoggedIn),
            active.Count(u => u.Locked),
            active.Count(u => u.PasswordExpired),
            active.Count(u => u.SecondaryAuthentication));

        var byDept = active
            .GroupBy(u => u.DeptId)
            .Select(g => new UsageDept(
                g.Key,
                g.First().DeptName,
                g.Count(),
                g.Count(u => u.RecentLogin),
                g.Count(u => u.LongLogin),
                g.Count(u => u.NeverLoggedIn)))
            .OrderBy(d => d.DeptId == 0 ? 1 : 0)
            .ThenBy(d => d.DeptName, StringComparer.Ordinal)
            .ToList();

        return new UserUsageReport(now, recentDays, longDays, metrics, users, byDept, UsageScope.Notes);
    }

    private static string DeptName(Dictionary<int, string> names, int deptId) =>
        names.TryGetValue(deptId, out var name) ? name : deptId == 0 ? "（組織なし）" : $"（組織 {deptId}）";
}

/// <summary>画面に常に出す、定義と、確認できていない範囲。</summary>
public static class UsageScope
{
    public static IReadOnlyList<string> Notes { get; } =
    [
        "最終ログインは、Users.LastLoginTime の値で、「ログインの記録がない」ことを示す。使っていないとは断定しない（API キーでのアクセス、ログイン済みの継続、SAML でのサインインでは更新されないため）",
        "最終ログインは、パスワード・LDAP・パスキー・二要素認証を終えたログインと、信頼するプロキシでのサインインで更新される。Pleasanter の実装では、無効な利用者の拒否と、ログイン時のパスワード変更の失敗でも更新される",
        "判定は、このツールのサーバーの現在時刻との差で行う。Pleasanter のサーバーと時間帯が違うと、時刻の差の分だけずれる（日単位の判定では、境界の日だけ）",
        "ロック・パスワード期限切れ・二要素認証は、利用者ごとの列の値。ロックは LockoutCount の設定が 0 より大きいときだけ起こる。二要素認証は、システム全体の設定（モード・テナント単位の設定）を読まないので、利用者ごとの有効の列だけを数える",
        "割合・人数の分母は、無効でない利用者。削除した利用者は、Users にないので含まない",
    ];
}
