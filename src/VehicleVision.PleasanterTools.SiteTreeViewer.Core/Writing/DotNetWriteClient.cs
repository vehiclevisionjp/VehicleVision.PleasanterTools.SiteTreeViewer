using VehicleVision.PleasanterTools.DotNetClient;
using VehicleVision.PleasanterTools.DotNetClient.Models;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>
/// <see cref="IPleasanterWriteClient"/> の実装。DotNetClient（<see cref="PleasanterApiClient"/>）で呼ぶ。
/// 資格情報は、呼び出しごとの設定として渡すだけで、保存・記録しない。エラーは <see cref="WriteMessages"/> の文言へ読み替える。
/// </summary>
public sealed class DotNetWriteClient : IPleasanterWriteClient
{
    private const int MaxServerMessage = 200;

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly bool _allowInsecureHttp;

    /// <param name="http">共有の <see cref="HttpClient"/>（<see cref="PleasanterHttp.CreateClient"/> で作ったもの。クッキーを覚えず、転送を追わない）。</param>
    /// <param name="baseUrl">Pleasanter の URL。</param>
    /// <param name="allowInsecureHttp">ループバック以外の http を許すか（検証用）。</param>
    public DotNetWriteClient(HttpClient http, string baseUrl, bool allowInsecureHttp)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        _http = http;
        _baseUrl = baseUrl.TrimEnd('/');
        _allowInsecureHttp = allowInsecureHttp;
    }

    public Task<WriteResult> MoveSiteAsync(WriteCredential credential, long siteId, long parentId, CancellationToken cancellationToken) =>
        CallAsync(credential, client => client.Items.MoveSiteAsync(siteId, new SiteApiModel { ParentId = parentId }, cancellationToken), cancellationToken);

    public Task<WriteResult> UpdateSiteAsync(WriteCredential credential, long siteId, SiteApiModel patch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(patch);
        return CallAsync(credential, client => client.Items.UpdateSiteAsync(siteId, patch, cancellationToken), cancellationToken);
    }

    public Task<WriteResult> CheckAsync(WriteCredential credential, CancellationToken cancellationToken) =>
        CallAsync(credential, client => client.Users.GetAsync(null, cancellationToken), cancellationToken);

    private async Task<WriteResult> CallAsync(WriteCredential credential, Func<PleasanterApiClient, Task<PleasanterResponse>> call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        try
        {
            var client = new PleasanterApiClient(_http, ToOptions(credential));
            var response = await call(client).ConfigureAwait(false);
            return Map(response, credential);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ArgumentException or InvalidOperationException or PleasanterVersionNotSupportedException)
        {
            // 例外の文言（URL・資格情報が入りうる）は、利用者にも記録にも出さない。型名だけ
            return new WriteResult(WriteFailure.Unknown, null, WriteMessages.ForFailure(WriteFailure.Unknown, null, null), ex.GetType().Name);
        }
    }

    private DotNetClient.PleasanterOptions ToOptions(WriteCredential credential) =>
        credential.ApiKey is { } key
            ? new DotNetClient.PleasanterOptions { BaseUrl = _baseUrl, AllowInsecureHttp = _allowInsecureHttp, ApiKey = key.Reveal() }
            : new DotNetClient.PleasanterOptions { BaseUrl = _baseUrl, AllowInsecureHttp = _allowInsecureHttp, AuthenticationCookie = credential.Cookie };

    /// <summary>応答を分類する。<c>StatusCode</c>（HTTP）を優先し、本文の <c>StatusCode</c>（アプリの値）で補う。</summary>
    internal static WriteResult Map(PleasanterResponse response, WriteCredential credential)
    {
        if (response.IsSuccess)
        {
            return WriteResult.Success;
        }

        var status = response.StatusCode ?? response.ApplicationStatusCode;
        var failure = Classify(response.ErrorKind, status);
        var server = Sanitize(response.Message, credential);
        return new WriteResult(failure, status, WriteMessages.ForFailure(failure, status, server), server);
    }

    internal static WriteFailure Classify(PleasanterErrorKind kind, int? status) => status switch
    {
        401 => WriteFailure.Unauthorized,
        403 => WriteFailure.Forbidden,
        404 => WriteFailure.NotFound,
        400 => WriteFailure.InvalidRequest,
        429 => WriteFailure.Transient,
        500 => WriteFailure.Rejected,
        _ => kind switch
        {
            PleasanterErrorKind.Unauthorized => WriteFailure.Unauthorized,
            PleasanterErrorKind.Transient => WriteFailure.Transient,
            _ => WriteFailure.Unknown,
        },
    };

    /// <summary>サーバーの文言を、記録できる形にする。長さを切り、万一キー・クッキーの値が含まれていれば伏せる。</summary>
    internal static string? Sanitize(string? message, WriteCredential credential)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        var text = message.Length > MaxServerMessage ? message[..MaxServerMessage] : message;
        foreach (var secret in new[] { credential.ApiKey?.Reveal(), credential.Cookie })
        {
            if (!string.IsNullOrEmpty(secret))
            {
                text = text.Replace(secret, "[removed]", StringComparison.Ordinal);
            }
        }

        return text;
    }
}
