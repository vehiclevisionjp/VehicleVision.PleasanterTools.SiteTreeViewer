using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>書き込みの資格情報の出どころ。監査ログへ、この名前を記録する（値は記録しない）。</summary>
public static class WriteCredentialKinds
{
    /// <summary>設定した操作用の利用者の API キー（DB の <c>Users.ApiKey</c>）。方式 1 以外のログインで使う。</summary>
    public const string OperatorApiKey = "operator-api-key";

    /// <summary>方式 1 でログインした本人の、Pleasanter の認証クッキー（本人の権限で書く）。</summary>
    public const string PleasanterCookie = "pleasanter-cookie";
}

/// <summary>
/// 1 回の書き込みに使う資格情報。<b>API キーまたはクッキーの値を持つので、文字列化・記録をしない</b>
/// （<see cref="ToString"/> は伏せる。レコードの自動生成の出力にも値は出ない）。
/// </summary>
public sealed class WriteCredential
{
    private WriteCredential(string kind, OperatorApiKey? apiKey, string? cookie, string? operatorLoginId)
    {
        Kind = kind;
        ApiKey = apiKey;
        Cookie = cookie;
        OperatorLoginId = operatorLoginId;
    }

    /// <summary><see cref="WriteCredentialKinds"/> のどれか。</summary>
    public string Kind { get; }

    /// <summary>操作用の利用者の API キー（<see cref="WriteCredentialKinds.OperatorApiKey"/> のとき）。</summary>
    public OperatorApiKey? ApiKey { get; }

    /// <summary>認証クッキーを含む <c>Cookie</c> ヘッダの値（<see cref="WriteCredentialKinds.PleasanterCookie"/> のとき）。</summary>
    internal string? Cookie { get; }

    /// <summary>操作用の利用者のログイン ID（<see cref="WriteCredentialKinds.OperatorApiKey"/> のとき。監査ログに記録する）。</summary>
    public string? OperatorLoginId { get; }

    public static WriteCredential ForOperator(OperatorApiKey key, string operatorLoginId) =>
        new(WriteCredentialKinds.OperatorApiKey, key, null, operatorLoginId);

    public static WriteCredential ForCookie(string cookieHeader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cookieHeader);
        return new(WriteCredentialKinds.PleasanterCookie, null, cookieHeader, null);
    }

    public override string ToString() => $"[write-credential {Kind}]";
}

/// <summary>資格情報を決められなかった理由。画面へは <see cref="WriteMessages.ForUnavailable"/> の文言を出す。</summary>
public enum WriteUnavailableReason
{
    /// <summary>決まった（使える）。</summary>
    None,

    /// <summary>書き込みが無効。</summary>
    Disabled,

    /// <summary>方式 1 以外で入っていて、操作用の利用者が未設定。</summary>
    NoOperator,

    /// <summary>操作用の利用者の API キーが DB に無い（利用者が居ない・キーが未発行）。</summary>
    NoApiKey,

    /// <summary>方式 1 だが、Pleasanter の認証クッキーが要求に無い。</summary>
    NoCookie,

    /// <summary>キーを読めなかった（DB に届かない・読み取り専用ロールに <c>Users.ApiKey</c> の SELECT が無い、など）。</summary>
    ReadFailed,
}

/// <summary>資格情報の決定の結果。</summary>
public sealed record WriteCredentialResult(WriteCredential? Credential, WriteUnavailableReason Reason)
{
    public bool Available => Credential is not null;
}

/// <summary>
/// 書き込みに使う資格情報を決める。
/// 方式 1（Pleasanter のログイン）は、本人のクッキー（本人の権限で書く）。それ以外は、操作用の利用者の API キーを DB から読む。
/// キーが無ければ、書き込めない（既定の読み取り専用のまま）。
/// </summary>
public static class WriteCredentialResolver
{
    /// <param name="options">書き込みの設定。</param>
    /// <param name="viaPleasanter">方式 1 でログインしているか。</param>
    /// <param name="cookieHeader">要求の <c>Cookie</c> ヘッダ（方式 1 のとき。保存しない）。</param>
    /// <param name="keys">キーの読み取り（テナントを絞ったもの）。</param>
    public static async Task<WriteCredentialResult> ResolveAsync(
        WriteOptions options,
        bool viaPleasanter,
        string? cookieHeader,
        IOperatorKeyReader keys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(keys);
        if (!options.Enabled)
        {
            return new(null, WriteUnavailableReason.Disabled);
        }

        if (viaPleasanter)
        {
            // 認証クッキー（.AspNetCore.Cookies）が無ければ、書けない（DotNetClient が、認証クッキー以外を取り除く）
            return string.IsNullOrWhiteSpace(cookieHeader) || !System.Text.RegularExpressions.Regex.IsMatch(cookieHeader, @"(^|;\s*)\.AspNetCore\.Cookies(C\d+)?=", System.Text.RegularExpressions.RegexOptions.CultureInvariant)
                ? new(null, WriteUnavailableReason.NoCookie)
                : new(WriteCredential.ForCookie(cookieHeader), WriteUnavailableReason.None);
        }

        if (options.OperatorLoginId is not { } login)
        {
            return new(null, WriteUnavailableReason.NoOperator);
        }

        OperatorApiKey? key;
        try
        {
            key = await keys.FindApiKeyAsync(login, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 例外の中身（DB のドライバの文言）は渡さない
            return new(null, WriteUnavailableReason.ReadFailed);
        }

        return key is null
            ? new(null, WriteUnavailableReason.NoApiKey)
            : new(WriteCredential.ForOperator(key, login), WriteUnavailableReason.None);
    }
}
