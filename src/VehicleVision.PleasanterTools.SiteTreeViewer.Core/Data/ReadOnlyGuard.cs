using System.Text.RegularExpressions;
using VehicleVision.PleasanterTools.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// 読み取り専用の保証のうち、アプリ側の検査と、DB 側の読み取り専用の開始・終了の SQL を持つ。
/// DB 側の保証の強さは方言で違う（PostgreSQL・MySQL はトランザクションで拒否、SQL Server は読み取り専用のトランザクションがなく、DB ロールに頼る）。
/// </summary>
internal static partial class ReadOnlyGuard
{
    /// <summary>実行前の検査。SELECT で始まり、複数の文・書き込みや定義変更の語を含まないこと。</summary>
    public static void EnsureSelectOnly(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var text = sql.TrimStart();
        if (!text.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
            || text.Contains(';', StringComparison.Ordinal)
            || Forbidden().IsMatch(text))
        {
            // SQL 本文は、利用者の入力を含まない固定のテンプレートだが、念のため文言に含めない
            throw new InvalidOperationException("Only a single SELECT statement is allowed.");
        }
    }

    /// <summary>
    /// DB 側の読み取り専用のトランザクションを開く SQL。無ければ <c>null</c>（SQL Server）。
    /// PostgreSQL は、先に開いたトランザクションの中で実行する。MySQL は、トランザクションの外で、これ自体が開始になる。
    /// </summary>
    public static string? BeginReadOnly(DatabaseProvider provider) => provider switch
    {
        DatabaseProvider.PostgreSql => "SET TRANSACTION READ ONLY",
        DatabaseProvider.MySql => "START TRANSACTION READ ONLY",
        DatabaseProvider.SqlServer => null,
        _ => throw new NotSupportedException($"The database provider {provider} is not supported."),
    };

    [GeneratedRegex(
        @"\b(INSERT|UPDATE|DELETE|MERGE|DROP|ALTER|TRUNCATE|CREATE|EXEC|EXECUTE|GRANT|REVOKE|INTO)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();
}
