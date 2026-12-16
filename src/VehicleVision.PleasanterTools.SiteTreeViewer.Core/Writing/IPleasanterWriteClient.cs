using VehicleVision.PleasanterTools.DotNetClient.Models;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>
/// Pleasanter の Web API を呼ぶ、書き込みの薄い窓口（DotNetClient 経由）。移動・承継・権限の各操作は、これだけを使う。
/// 例外を投げず、結果を <see cref="WriteResult"/>（利用者向けの文言つき）で返す。
/// </summary>
public interface IPleasanterWriteClient
{
    /// <summary>サイトを移動する（親だけを変える。承継元・権限は変わらない）。<c>parentId</c> が 0 ならトップ。</summary>
    Task<WriteResult> MoveSiteAsync(WriteCredential credential, long siteId, long parentId, CancellationToken cancellationToken);

    /// <summary>サイトを更新する（<paramref name="patch"/> で値を入れた項目だけが変わる。承継元は <c>InheritPermission</c>、権限は <c>Permissions</c>）。</summary>
    Task<WriteResult> UpdateSiteAsync(WriteCredential credential, long siteId, SiteApiModel patch, CancellationToken cancellationToken);

    /// <summary>
    /// 資格情報で認証できるかを、副作用のない読み取りで確かめる（<c>users/get</c>）。確認用。
    /// </summary>
    Task<WriteResult> CheckAsync(WriteCredential credential, CancellationToken cancellationToken);
}
