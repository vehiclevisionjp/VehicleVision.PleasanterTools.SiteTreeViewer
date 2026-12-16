using System.Security.Cryptography;
using System.Text;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>プレビューの 1 行。変更前後の値（<b>API キーなどの秘密を入れない</b>。監査ログにもそのまま記録する）。</summary>
/// <param name="Target">変更の対象の説明（利用者向け。例: サイト名）。</param>
/// <param name="SiteId">対象のサイト ID。サイトでなければ <c>null</c>。</param>
/// <param name="Field">変更する項目の名前（例: 親、承継元、権限）。</param>
/// <param name="Before">変更前の値。</param>
/// <param name="After">変更後の値。</param>
public sealed record WriteChange(string Target, long? SiteId, string Field, string? Before, string? After);

/// <summary>
/// 実行前のプレビュー（影響の一覧）。実行の確認は、この内容の <see cref="Digest"/> を返すことで行う
/// （プレビューの後に DB の状態が変われば、再計算した <see cref="Digest"/> が合わず、実行されない）。
/// </summary>
/// <param name="Operation">操作の種類（<see cref="IWriteOperation.Key"/>）。</param>
/// <param name="Summary">操作の要約（利用者向け。書き言葉）。</param>
/// <param name="SiteIds">対象のサイト ID（監査ログ・影響の範囲）。</param>
/// <param name="Changes">変更の一覧（変更前後）。</param>
/// <param name="Notices">実行前に必ず読ませる注意（例: 移動しても権限は変わらない、置き換えで消える権限の行）。</param>
/// <param name="Blockers">実行を止める理由（利用者向け）。1 つでもあれば、実行できない。</param>
/// <param name="RequestJson">操作の要求（正規化した JSON 文字列。確認の対象に含める）。</param>
public sealed record WritePlan(
    string Operation,
    string Summary,
    IReadOnlyList<long> SiteIds,
    IReadOnlyList<WriteChange> Changes,
    IReadOnlyList<string> Notices,
    IReadOnlyList<string> Blockers,
    string RequestJson)
{
    /// <summary>実行できるか（止める理由が無く、変更が 1 つ以上ある）。</summary>
    public bool Executable => Blockers.Count == 0 && Changes.Count > 0;

    /// <summary>内容の指紋（SHA-256 の 16 進。64 文字）。操作・要求・対象・変更前後を含む。</summary>
    public string Digest()
    {
        var builder = new StringBuilder();
        builder.Append(Operation).Append('\n').Append(RequestJson).Append('\n');
        foreach (var id in SiteIds)
        {
            builder.Append(id).Append(',');
        }

        builder.Append('\n');
        foreach (var change in Changes)
        {
            builder.Append(change.SiteId).Append('\u001f').Append(change.Field).Append('\u001f')
                .Append(change.Before).Append('\u001f').Append(change.After).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
