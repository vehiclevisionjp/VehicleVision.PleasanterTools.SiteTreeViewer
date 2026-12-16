namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>書き込みの失敗の分類。画面の文言・監査ログの結果に使う。</summary>
public enum WriteFailure
{
    /// <summary>成功。</summary>
    None,

    /// <summary>資格情報が無効（401）。操作用の利用者・API キー・クッキーの確認が要る。</summary>
    Unauthorized,

    /// <summary>権限が無い（403）。</summary>
    Forbidden,

    /// <summary>対象が見つからない（404）。</summary>
    NotFound,

    /// <summary>要求が不正（400）。<c>TokenCheck</c> が有効な環境で、<c>Pleasanter_SessionGuid</c> のクッキーを付けたクッキー認証でも起きる（本アプリは付けない）。</summary>
    InvalidRequest,

    /// <summary>Pleasanter が操作を拒否した、または内部エラー（500）。</summary>
    Rejected,

    /// <summary>API の利用上限（429）または一時的な障害。時間をおけば成功しうる。</summary>
    Transient,

    /// <summary>届かなかった・分類できない。</summary>
    Unknown,
}

/// <summary>
/// 書き込みの結果。<see cref="Message"/> は<b>利用者向けの文言</b>（日本語・書き言葉。API キー・クッキー・サーバーの生の文言を含まない）。
/// </summary>
/// <param name="Failure">分類。<see cref="WriteFailure.None"/> なら成功。</param>
/// <param name="StatusCode">Pleasanter の応答の HTTP ステータス。応答が無ければ <c>null</c>。</param>
/// <param name="Message">利用者向けの文言。</param>
/// <param name="ServerMessage">Pleasanter の応答の <c>Message</c>（監査ログ用。短く切り、キーを含まないことを確かめた値）。</param>
public sealed record WriteResult(WriteFailure Failure, int? StatusCode, string Message, string? ServerMessage = null)
{
    public bool Succeeded => Failure == WriteFailure.None;

    public static WriteResult Success { get; } = new(WriteFailure.None, 200, "変更を反映した。");
}

/// <summary>利用者向けの文言（書き言葉）。</summary>
public static class WriteMessages
{
    /// <summary>資格情報を決められなかった理由の文言。</summary>
    public static string ForUnavailable(WriteUnavailableReason reason) => reason switch
    {
        WriteUnavailableReason.Disabled => "書き込みの機能は無効である。",
        WriteUnavailableReason.NoOperator => "操作用の Pleasanter 利用者が設定されていないため、書き込みはできない。",
        WriteUnavailableReason.NoApiKey => "操作用の利用者の API キーを取得できないため、書き込みはできない。Pleasanter で API キーを発行し、読み取り専用ロールに Users.ApiKey の SELECT を許可すること。",
        WriteUnavailableReason.NoCookie => "Pleasanter のログインの情報が要求に含まれていないため、書き込みはできない。Pleasanter に入り直すこと。",
        WriteUnavailableReason.ReadFailed => "操作用の利用者の API キーを読めなかったため、書き込みはできない。DB の接続と、読み取り専用ロールの権限を確認すること。",
        _ => "書き込みを実行できない。",
    };

    /// <summary>Pleasanter の応答を、利用者向けの文言へ読み替える。サーバーの生の文言は、画面へ出さない。</summary>
    public static string ForFailure(WriteFailure failure, int? statusCode, string? serverMessage) => failure switch
    {
        WriteFailure.None => "変更を反映した。",
        WriteFailure.Unauthorized => "Pleasanter に認証されなかった。操作用の利用者・API キー・API キーの使用元 IP の制限、またはログインの状態を確認すること。",
        WriteFailure.Forbidden => "Pleasanter の権限が足りないため、拒否された。操作する利用者に、対象のサイトの管理（権限の管理を含む場合は権限の管理）の権限が要る。",
        WriteFailure.NotFound => "対象のサイトまたは移動先が見つからない。削除された可能性がある。",
        WriteFailure.InvalidRequest => "Pleasanter が要求を受け付けなかった。要求の内容が不正か、Pleasanter の Token の検査（Security.json の TokenCheck）に合わなかったことが考えられる。操作用の利用者の API キー（方式 2・SAML のログイン）で書くか、TokenCheck の設定を確認すること。",
        WriteFailure.Rejected => IsNoneMessage(serverMessage)
            ? "Pleasanter が操作を拒否した（原因の説明は返されなかった）。権限の指定に管理側の権限が無い、移動先が子孫である、などが考えられる。"
            : "Pleasanter が操作を拒否した。移動先が自分の子孫である、などが考えられる。",
        WriteFailure.Transient => "Pleasanter が混み合っているか、一時的に使えない。時間をおいて再度試すこと。",
        _ => "Pleasanter に届かなかった、または結果を判別できなかった。接続の設定と Pleasanter の状態を確認すること。",
    };

    /// <summary>500 の <c>Message</c> が、空、または <c>None</c> か。</summary>
    internal static bool IsNoneMessage(string? message) =>
        string.IsNullOrWhiteSpace(message) || string.Equals(message.Trim(), "None", StringComparison.OrdinalIgnoreCase);
}
