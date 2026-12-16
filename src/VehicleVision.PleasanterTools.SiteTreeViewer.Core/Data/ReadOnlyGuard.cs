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
            || text.Contains('*', StringComparison.Ordinal) // 列の全選択は、秘密の列（API キーなど）を巻き込むので使わない
            || Forbidden().IsMatch(text)
            || (ApiKeyWord().IsMatch(text) && !OperatorApiKeyShape().IsMatch(text)))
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

    /// <summary>
    /// <b>読み取り専用の原則の唯一の例外</b>（Issue #33）。<c>Users.ApiKey</c> を読んでよいのは、
    /// 「その 1 列だけを、<c>LoginId</c> で 1 行に絞って選ぶ」この形（任意でテナントの条件）だけ。
    /// 結合・複数の列・ほかの条件は、<c>ApiKey</c> という語を含む限り通さない。
    /// </summary>
    [GeneratedRegex(
        "^SELECT (?:\"ApiKey\"|\\[ApiKey\\]|`ApiKey`) FROM (?:\"[^\"]+\"|\\[[^\\]]+\\]|`[^`]+`)\\.(?:\"Users\"|\\[Users\\]|`Users`)"
        + " WHERE (?:\"LoginId\"|\\[LoginId\\]|`LoginId`) = @loginId(?: AND (?:\"TenantId\"|\\[TenantId\\]|`TenantId`) = [0-9]+)?\\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex OperatorApiKeyShape();

    [GeneratedRegex(@"\bApiKey\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyWord();

    [GeneratedRegex(
        @"\b(INSERT|UPDATE|DELETE|MERGE|DROP|ALTER|TRUNCATE|CREATE|EXEC|EXECUTE|GRANT|REVOKE|INTO)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();
}
