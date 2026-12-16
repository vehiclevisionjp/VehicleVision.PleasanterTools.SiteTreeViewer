namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

/// <summary>
/// 操作用の Pleasanter 利用者の API キーを読む（Issue #33）。
/// <b>読み取り専用の原則の唯一の例外</b>で、読むのは <c>Users.ApiKey</c> の 1 列・指定したログイン ID の 1 行だけ。
/// </summary>
public interface IOperatorKeyReader
{
    /// <summary>
    /// 操作用の利用者の API キーを返す。利用者が居ない・キーが未発行（空）なら <c>null</c>。
    /// 返した値は、メモリ上だけで扱い、ログ・画面・エラー・監査ログへ出さない（<see cref="Writing.OperatorApiKey"/> が文字列化を伏せる）。
    /// </summary>
    Task<Writing.OperatorApiKey?> FindApiKeyAsync(string loginId, CancellationToken cancellationToken);
}
