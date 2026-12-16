namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// 利用者のアクセス・逆引きが<b>扱っていない権限</b>（未確認の範囲）と、評価の前提。画面に常に出す（誤った「アクセス可」の印象を避けるため）。
/// 根拠は <c>_documents/利用者のアクセスと逆引き.md</c>。
/// </summary>
public static class AccessScope
{
    /// <summary>扱っていない権限（ここに出る可否は、これらを含まない）。</summary>
    public static IReadOnlyList<string> Unverified { get; } =
    [
        "特権ユーザー（Pleasanter の設定ファイルの PrivilegedUsers）は、全サイトを読める。設定ファイルにあり、DB から判らないので、ここでは考慮していない",
        "レコード単位の権限・列単位の権限（サイトの権限とは別物）は、扱っていない。レコードの権限で読めるレコードが、アクセス不可のサイトにあることがある",
        "ログインできない状態（ロックアウト・パスワードの期限切れなど）は見ていない。無効（Disabled）な利用者だけを、不可とする",
        "入れ子のグループは、Pleasanter が書き込みの時に展開した構成員（GroupMembers の ChildGroup）を読む。展開が古い場合も、Pleasanter と同じ結果になる",
        "テナント管理者・サービス管理者は、サイトの読み取りの特例にならない（Pleasanter の仕様）。管理画面の権限は、ここでは扱わない",
        "PostgreSQL だけ（SQL Server・MySQL は未対応）",
    ];

    /// <summary>評価の前提（画面の注記）。</summary>
    public static IReadOnlyList<string> Rules { get; } =
    [
        "利用者本人・所属組織・グループ（構成員として直接・所属組織・入れ子）・全ユーザーの行のビットを合わせて、読み取り（ビット 1）があれば「アクセス可」",
        "無効な組織・グループは効かない。利用者の所属組織が無効なら、組織の行・組織が構成員のグループは効かない。組織の階層は、Pleasanter に無い",
        "承継は連鎖しない。サイトの権限は、承継元のサイト（独自の権限のサイト）の行で決まる",
    ];
}
